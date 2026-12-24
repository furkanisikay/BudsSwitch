using System.Diagnostics;
using System.Runtime.InteropServices;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// The window that shows a card above the taskbar. It never takes keyboard focus, is left out of
/// screen sharing and recordings, and holds no drawing resources while nothing is on screen.
/// The card is drawn once; arriving and leaving only move and fade the window, and the few things
/// that move on the card are redrawn in their own small corner.
/// </summary>
internal sealed unsafe class Card
{
    public const string WINDOW_CLASS = "BudsSwitchCard";

    private const nuint HIDE_TIMER = 1;
    // Windows' "dismiss notifications after" setting decides; this is the least it may be.
    private const uint MIN_VISIBLE_MS = 5000;
    private const uint AFTER_HOVER_MS = 1500;
    private const float ARRIVE_MS = 250;
    private const float FADE_IN_MS = 83;
    private const float EXIT_MS = 167;
    private const float RISE = 12;
    private const float TASKBAR_GAP = 14;
    // A card that offers something stays this many times longer: the earbuds are still on their way to the ears.
    private const uint OFFER_STAY = 3;

    private enum Phase { Hidden, Showing, Leaving }
    private Canvas? _canvas, _stillPart;
    private (Canvas Left, Canvas Right) _buds;
    private CardContent _content;
    private Phase _phase;
    private long _shown, _entered, _leaveStart;
    private bool _motionless;
    private bool _animating;
    private bool _onScreen;
    private bool _atRest;
    private bool _wholeNext;
    private bool _hovering;
    private POINT _cursorAtShow;
    private int _restX, _restY;
    private float _scale = 1;

    public nint Handle { get; }

    /// <summary>Raised when the button of the nearby card is pressed.</summary>
    public event Action? Accepted;

    public Card()
    {
        Handle = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            WINDOW_CLASS, null, WS_POPUP, 0, 0, 0, 0, 0, 0, GetModuleHandleW(null), 0);
        if (Handle == 0) throw new InvalidOperationException($"could not create the card window, error {Marshal.GetLastPInvokeError()}");
        if (SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE) == 0)
            Log.Write($"card could not be excluded from screen capture, error {Marshal.GetLastPInvokeError()}");
    }

    /// <summary>Shows a card for something the earbuds did, unless a full-screen app or presentation is running.</summary>
    public void Notify(BudsEvent reason, BudsStatus status)
    {
        int state;
        if (SHQueryUserNotificationState(&state) == 0 && state != QUNS_ACCEPTS_NOTIFICATIONS && state != QUNS_APP)
        {
            Log.Write($"popup skipped, notification state {state}");
            return;
        }

        // Audio that moves here while a card about the same earbuds is up is news for that card,
        // not a second entrance: the earbuds can hand the audio back and forth within seconds.
        if (reason == BudsEvent.SwitchedToThisPc && _phase == Phase.Showing && _content.Kind != CardKind.LowBattery)
        {
            Log.Write("popup updated: SwitchedToThisPc");
            if (_content.Kind == CardKind.Connected) Redraw(_content with { Subtitle = Texts.SwitchedToThisPc });
            StartHideTimer();
            return;
        }

        Log.Write($"popup shown: {reason}");
        // Earbuds that arrive while the card that offered them is up take that card over where it stands.
        bool inPlace = reason == BudsEvent.Connected && _phase == Phase.Showing && _content.Kind == CardKind.Nearby;
        Show(reason switch
        {
            BudsEvent.Connected => CardKind.Connected,
            BudsEvent.LowBattery => CardKind.LowBattery,
            BudsEvent.Nearby => CardKind.Nearby,
            _ => CardKind.Switched,
        }, status, inPlace);
    }

    /// <summary>Tells the nearby card how the request its button made stands.</summary>
    public void TakeChanged(TakeState take)
    {
        if (_phase != Phase.Showing || _content.Kind != CardKind.Nearby || _content.Take == take) return;
        if (take == TakeState.Unavailable)
        {
            // Connected: the card that says so takes this one over. Should that card be held back, this one still leaves.
            StartHideTimer();
            return;
        }
        if (take == TakeState.Asking) KillTimer(Handle, HIDE_TIMER);
        Redraw(_content with { Take = take, Subtitle = Texts.NearbyLine(take) });
        if (take != TakeState.Asking) StartHideTimer();
    }

    /// <summary>Shows a card; one that is already on screen is replaced.</summary>
    /// <param name="inPlace">The card on screen stays where it is and only what it shows starts over.</param>
    public void Show(CardKind kind, BudsStatus status, bool inPlace = false)
    {
        ulong cyclesBefore, cyclesAfter;
        QueryThreadCycleTime(GetCurrentThread(), &cyclesBefore);
        _shown = Stopwatch.GetTimestamp();
        Look look = Palette.CurrentLook();
        _content = new CardContent(kind, Texts.CardTitle(kind, status), Texts.CardLine(kind, status), status.BatteryLeft, status.BatteryRight,
            look, Palette.Accent(look), Stem: Scene.HasStem(status.Name));
        _scale = GetDpiForSystem() / 96f;
        int width = (int)MathF.Ceiling(Scene.WidthOf(kind) * _scale), height = (int)MathF.Ceiling(Scene.HeightOf(kind) * _scale);
        Release();
        _canvas = new Canvas(width, height, _scale);
        _stillPart = new Canvas(width, height, _scale);
        if (Scene.IsTall(kind)) _buds = Scene.BudPictures(_scale, _content);
        Scene.DrawStill(_stillPart, _content);

        // Bottom center, where Windows shows its own volume and brightness flyouts.
        RECT work;
        SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
        _restX = work.Left + (work.Right - work.Left - width) / 2;
        _restY = work.Bottom - height + (int)((Scene.MARGIN - TASKBAR_GAP) * _scale);

        if (!inPlace)
        {
            POINT cursor;
            GetCursorPos(&cursor);
            _cursorAtShow = cursor;
            _hovering = _onScreen = false;
        }
        _atRest = false;
        _wholeNext = true;
        _motionless = !AnimationsEnabled();
        _phase = Phase.Showing;
        StartHideTimer();
        QueryThreadCycleTime(GetCurrentThread(), &cyclesAfter);
        Log.Write($"{Log.DIAGNOSTIC}card prepared in{Stopwatch.GetElapsedTime(_shown).TotalMilliseconds:0.0} ms, {(cyclesAfter - cyclesBefore) / 1e6:0.0} M cpu cycles");
        _shown = Stopwatch.GetTimestamp();
        if (!inPlace) _entered = _shown;
        Animate();
    }

    /// <summary>Lets the card leave; does nothing when none is on screen.</summary>
    public void Dismiss()
    {
        if (_phase != Phase.Showing) return;
        KillTimer(Handle, HIDE_TIMER);
        if (_motionless)
        {
            Hide();
            return;
        }
        _phase = Phase.Leaving;
        _leaveStart = Stopwatch.GetTimestamp();
        Animate();
    }

    /// <summary>Handles the card window's messages.</summary>
    public nint WindowProc(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_TIMER when (nuint)wParam == HIDE_TIMER:
                Dismiss();
                return 0;
            case WM_LBUTTONUP:
                if (!IsOnButton(lParam)) Dismiss();
                else if (_content.Take != TakeState.Asking) Accepted?.Invoke();
                return 0;
            case WM_MOUSEMOVE:
                PauseWhilePointedAt();
                SetHot(IsOnButton(lParam));
                return 0;
            case WM_MOUSELEAVE:
                _hovering = false;
                SetHot(false);
                // A request that is under way keeps its card until the earbuds answer or the wait runs out.
                if (_phase == Phase.Showing && _content.Take != TakeState.Asking) SetTimer(Handle, HIDE_TIMER, AFTER_HOVER_MS, 0);
                return 0;
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;
            default:
                return DefWindowProcW(Handle, message, wParam, lParam);
        }
    }

    /// <summary>The card stays for as long as the pointer is on it.</summary>
    private void PauseWhilePointedAt()
    {
        POINT cursor;
        GetCursorPos(&cursor);
        // Windows also reports a move when a window appears under a pointer that is lying still;
        // counting that would keep a card on screen until the user happens to touch the mouse.
        if (_hovering || _phase != Phase.Showing || (cursor.X == _cursorAtShow.X && cursor.Y == _cursorAtShow.Y)) return;
        var tracking = new TRACKMOUSEEVENT { Size = (uint)sizeof(TRACKMOUSEEVENT), Flags = TME_LEAVE, Window = Handle };
        // Without the promise of being told when the pointer leaves, the card must not wait for it.
        if (TrackMouseEvent(&tracking) == 0) return;
        _hovering = true;
        KillTimer(Handle, HIDE_TIMER);
    }

    /// <param name="position">A mouse message's lParam: the pointer in the window's pixels.</param>
    private bool IsOnButton(nint position)
    {
        if (_phase != Phase.Showing || _content.Kind != CardKind.Nearby) return false;
        float pointerX = (short)(position & 0xFFFF) / _scale, pointerY = (short)((position >> 16) & 0xFFFF) / _scale;
        var (x, y, width, height) = Scene.BUTTON_AREA;
        return pointerX >= x && pointerX < x + width && pointerY >= y && pointerY < y + height;
    }

    private void SetHot(bool hot)
    {
        if (_content.Hot == hot || _content.Kind != CardKind.Nearby) return;
        _content = _content with { Hot = hot };
        _atRest = false;
        Animate();
    }

    /// <summary>Replaces what the card on screen says, without a second entrance.</summary>
    private void Redraw(in CardContent content)
    {
        _content = content;
        _stillPart!.Clear();
        Scene.DrawStill(_stillPart, _content);
        _atRest = false;
        _wholeNext = true;
        Animate();
    }

    private void StartHideTimer()
    {
        if (_hovering) return;
        uint seconds = 0;
        SystemParametersInfoW(SPI_GETMESSAGEDURATION, 0, &seconds, 0);
        SetTimer(Handle, HIDE_TIMER, Math.Max(MIN_VISIBLE_MS, seconds * 1000) * (_content.Kind == CardKind.Nearby ? OFFER_STAY : 1), 0);
    }

    private void Hide()
    {
        _phase = Phase.Hidden;
        _onScreen = _hovering = false;
        ShowWindow(Handle, SW_HIDE);
        Release();
        // Hands the memory that drawing touched back to Windows; nothing is needed until the next card.
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    private void Release()
    {
        _canvas?.Dispose();
        _stillPart?.Dispose();
        _buds.Left?.Dispose();
        _buds.Right?.Dispose();
        _canvas = _stillPart = null;
        _buds = default;
    }

    /// <summary>
    /// Runs in step with the screen until the card rests or is gone. Other messages keep being
    /// handled in between; a card or a change requested meanwhile simply changes what this loop shows.
    /// </summary>
    private void Animate()
    {
        if (_animating) return;
        _animating = true;
        int frames = 0, drawn = 0, worstFrame = 0;
        long start = Stopwatch.GetTimestamp(), last = start;
        double worstGap = 0;
        ulong cyclesBefore;
        QueryThreadCycleTime(GetCurrentThread(), &cyclesBefore);
        try
        {
            while (_phase != Phase.Hidden)
            {
                float time = _motionless ? Scene.REST_TIME : (float)Stopwatch.GetElapsedTime(_shown).TotalMilliseconds;
                float arrive = _motionless ? Scene.REST_TIME : (float)Stopwatch.GetElapsedTime(_entered).TotalMilliseconds;
                float leave = _phase == Phase.Leaving ? (float)Stopwatch.GetElapsedTime(_leaveStart).TotalMilliseconds / EXIT_MS : 0;
                if (leave >= 1)
                {
                    Hide();
                    break;
                }
                if (ShowFrame(time, arrive, leave)) drawn++;
                frames++;
                double gap = Stopwatch.GetElapsedTime(last).TotalMilliseconds;
                if (gap > worstGap) (worstGap, worstFrame) = (gap, frames);
                last = Stopwatch.GetTimestamp();
                if (_phase == Phase.Showing && _atRest && arrive >= ARRIVE_MS) break;

                // Wait for the next screen refresh; without composition fall back to a short sleep.
                if (DwmFlush() != 0) Thread.Sleep(8);
                if (!Program.PumpMessages()) break;
            }
        }
        finally
        {
            _animating = false;
        }
        // Smoothness and cost cannot be seen in a screenshot; these numbers are the record of them.
        ulong cyclesAfter;
        QueryThreadCycleTime(GetCurrentThread(), &cyclesAfter);
        Log.Write($"{Log.DIAGNOSTIC}card: {frames} frames ({drawn} drawn) in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, "
            + $"{(cyclesAfter - cyclesBefore) / 1e6:0.0} M cpu cycles, longest gap {worstGap:0} ms before frame {worstFrame}");
    }

    /// <summary>Puts the window where it belongs at a moment and redraws what moved on the card.</summary>
    /// <param name="time">Milliseconds since what the card shows appeared.</param>
    /// <param name="arrive">Milliseconds since the window itself appeared.</param>
    /// <returns>True when something was drawn, false when the window was only moved or faded.</returns>
    private bool ShowFrame(float time, float arrive, float leave)
    {
        if (_canvas is null) return false;
        CardKind kind = _content.Kind;
        bool draw = !_atRest;
        // Windows takes the new place and opacity from the same call that takes pixels; one pixel is the least it can be given.
        var dirty = new RECT { Right = 1, Bottom = 1 };
        if (draw)
        {
            _canvas.CopyFrom(_stillPart!);
            Scene.DrawMoving(_canvas, _content, time, _buds);
            _atRest = _motionless || time >= Scene.MovingMs(_content);
            var (x, y, width, height) = Scene.MovingArea(kind);
            dirty = new RECT
            {
                Left = (int)(x * _scale), Top = (int)(y * _scale),
                Right = (int)MathF.Ceiling((x + width) * _scale), Bottom = (int)MathF.Ceiling((y + height) * _scale),
            };
        }
        // The first frame, and one after the text changed, carry the whole card; the others only the moving corner.
        bool whole = draw && _wholeNext;
        if (whole) _wholeNext = false;

        float arrived = Scene.Decelerate(arrive / ARRIVE_MS), gone = Scene.Accelerate(leave);
        float slide = (1 - arrived) * RISE + gone * RISE / 2;
        byte opacity = (byte)(255 * Math.Min(arrive / FADE_IN_MS, 1) * (1 - gone));
        if (!_canvas.ShowOn(Handle, _restX, _restY + (int)MathF.Round(slide * _scale), opacity, whole ? null : &dirty))
            Log.Write($"card could not be shown, error {Marshal.GetLastPInvokeError()}");
        if (_onScreen) return draw;
        _onScreen = true;
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        return draw;
    }

    private static bool AnimationsEnabled()
    {
        int enabled = 1;
        SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0);
        return enabled != 0;
    }
}
