using System.Diagnostics;
using System.Runtime.InteropServices;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>What a row of the panel does.</summary>
internal enum PanelAction { History, BluetoothSettings, Autostart, Language, Exit, Noise, OpenPage, Setting, Find, FitTest, Take, ConnectAudio }

/// <summary>One row of the panel.</summary>
/// <param name="Glyph">The row's icon, a character of Windows' icon font.</param>
/// <param name="On">The state of a row that is a switch; null for any other row.</param>
/// <param name="StartsGroup">True draws a line above the row.</param>
/// <param name="Choices">The values a row picks between, all shown side by side; null for any other row.</param>
/// <param name="Selected">The index of the current choice; on a row that is one value of a list, that value.</param>
/// <param name="OpensElsewhere">True marks a row that leaves this app, such as one that opens Windows Settings.</param>
/// <param name="Id">Which page of the earbuds' settings a row opens, or which setting it changes.</param>
/// <param name="Value">In the keyboard menu, what the row stands at, in a word or two after its label.</param>
/// <param name="Checked">In the keyboard menu, marks the current one among rows that are the values of a list; null for any other row.</param>
/// <param name="Enabled">False draws the row quietly and makes it do nothing.</param>
internal readonly record struct PanelRow(PanelAction Action, string Glyph, string Label, bool? On = null, bool StartsGroup = false,
    string[]? Choices = null, int Selected = 0, bool OpensElsewhere = false, int Id = 0, string? Value = null, bool? Checked = null, bool Enabled = true, bool Busy = false)
{
    /// <summary>Whether the panel stays open after a click, to show the row's new state.</summary>
    public bool KeepsPanelOpen => Action is not (PanelAction.History or PanelAction.BluetoothSettings or PanelAction.Exit or PanelAction.OpenPage);

    /// <summary>The noise row is its choices alone, centered; only the keyboard menu reads its label out.</summary>
    public bool ChoicesOnly => Action == PanelAction.Noise;
}

/// <summary>
/// The panel that opens from the tray icon: the earbuds and their battery on top, the app's few
/// settings and actions below. It is drawn only when it opens or when something on it changes,
/// and holds no drawing resources while closed.
/// </summary>
internal sealed unsafe class Panel
{
    public const string WINDOW_CLASS = "BudsSwitchPanel";

    public const float WIDTH = 320;
    private const float RADIUS = 10;
    private const float HEADER_HEIGHT = 214;
    // Where each earbud says where it is, under its level.
    private const float PLACE_Y = 162;
    private const float NOISE_LINE_HEIGHT = 24;
    private const float ROW_HEIGHT = 36;
    private const float GROUP_GAP = 9;
    public const float CHOICE_HEIGHT = 26;
    private const float CHOICE_RIGHT = Scene.MARGIN + WIDTH - 16;
    private const float CHOICE_FONT = 13;
    // "OpenInNewWindow" in Segoe Fluent Icons.
    private const string OPENS_ELSEWHERE_GLYPH = "";
    private const float PADDING = 6;
    private const float BUD_SIZE = 52;
    internal const float BUD_OFFSET = 50;
    internal const float BUD_OFFSET_AROUND_CASE = 92;
    private const float CASE_SIZE = 40;
    internal const float BUD_Y = 96;
    private const float SCREEN_GAP = 12;
    // "Back", "ChevronRight" and "CheckMark" in Segoe Fluent Icons.
    private const string BACK_GLYPH = "", OPENS_PAGE_GLYPH = "", CHECKED_GLYPH = "";
    private const float PLAIN_LABEL_X = 20;
    private const float DISABLED_OPACITY = 0.4f;
    private const float OPEN_MS = 167;
    private const float RISE = 10;
    // A click on the tray icon first closes the open panel (it loses focus) and then asks to
    // open it; within this time the second half is the same click and must not reopen it.
    private const long SAME_CLICK_MS = 400;

    private Canvas? _canvas, _plain;
    private PanelRow[] _rows = [];
    private BudsStatus? _status;
    private int _hovered = -1;
    private bool _trackingMouse, _byKeyboard;
    private long _closedAt = long.MinValue / 2;
    private int _x, _y;
    private POINT _anchor;
    private RECT _work;
    private float _scale = 1;

    public nint Handle { get; }

    public bool IsOpen { get; private set; }

    /// <summary>True right after the panel closed because the user clicked somewhere else.</summary>
    public bool JustClosed => Environment.TickCount64 - _closedAt < SAME_CLICK_MS;

    /// <summary>
    /// Raised when a row is clicked, with the value picked on a row of choices or of a list's values
    /// (0 on any other) and the row's <see cref="PanelRow.Id"/>. Rows that leave the app close the panel first.
    /// </summary>
    public event Action<PanelAction, int, int>? Chosen;

    public Panel()
    {
        Handle = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW, WINDOW_CLASS, Program.APP_NAME, WS_POPUP,
            0, 0, 0, 0, 0, 0, GetModuleHandleW(null), 0);
        if (Handle == 0) throw new InvalidOperationException($"could not create the panel window, error {Marshal.GetLastPInvokeError()}");
    }

    public static float HeightOf(PanelRow[] rows) =>
        HeaderHeight(rows) + PADDING * 2 + rows.Length * ROW_HEIGHT + rows.Count(row => row.StartsGroup) * GROUP_GAP;

    /// <summary>The noise row takes the place of the header's line that only names the mode.</summary>
    private static bool HasNoiseRow(PanelRow[] rows) => rows.Length > 0 && rows[0].ChoicesOnly;

    private static float HeaderHeight(PanelRow[] rows) => HasNoiseRow(rows) ? HEADER_HEIGHT - NOISE_LINE_HEIGHT : HEADER_HEIGHT;

    /// <summary>Opens the panel next to the place that was clicked, on that screen.</summary>
    /// <param name="status">Null means no earbuds are connected.</param>
    public void Open(BudsStatus? status, PanelRow[] rows, POINT anchor)
    {
        _status = status;
        _rows = rows;
        _scale = GetDpiForSystem() / 96f;
        _hovered = -1;
        _byKeyboard = false;
        var monitor = new MONITORINFO { Size = (uint)sizeof(MONITORINFO) };
        GetMonitorInfoW(MonitorFromPoint(anchor, MONITOR_DEFAULTTONEAREST), &monitor);
        _work = monitor.Work;
        _anchor = anchor;
        Draw();
        Place();
        IsOpen = true;
        UpdateAnimation();
        Enter(0, _y < _work.Top ? -1 : 1, OPEN_MS, 0, activate: true);
    }

    /// <summary>Shows new values on the open panel.</summary>
    public void Refresh(BudsStatus? status, PanelRow[] rows)
    {
        if (!IsOpen) return;
        _status = status;
        _rows = rows;
        UpdateAnimation();
        if (_hovered >= rows.Length) _hovered = -1;
        Draw();
        Place();
        Show(0, 0, 255, whole: true);
    }

    /// <summary>Against the taskbar: at the bottom, unless the click was in the upper half of the screen. A panel that changes height keeps that edge.</summary>
    private void Place()
    {
        // The shadow's margin may hang over the screen edge; the panel itself keeps its distance.
        int margin = (int)((Scene.MARGIN - SCREEN_GAP) * _scale);
        _x = Math.Clamp(_anchor.X - _canvas!.Width / 2, _work.Left - margin, _work.Right - _canvas.Width + margin);
        _y = _anchor.Y < (_work.Top + _work.Bottom) / 2 ? _work.Top - margin : _work.Bottom - _canvas.Height + margin;
    }

    /// <summary>Brings the drawn panel in from one side. It is drawn once; coming in only moves and fades the window.</summary>
    private void Enter(int fromX, int fromY, float ms, float startOpacity, bool activate)
    {
        int enabled = 1;
        SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0);
        long start = Stopwatch.GetTimestamp();
        for (float t = enabled != 0 ? 0 : 1; IsOpen; t = (float)Stopwatch.GetElapsedTime(start).TotalMilliseconds / ms)
        {
            float left = (1 - Scene.Decelerate(t)) * RISE * _scale;
            Show((int)MathF.Round(left * fromX), (int)MathF.Round(left * fromY), (byte)(255 * Math.Min(startOpacity + t * 2, 1)), whole: t == 0 || enabled == 0);
            if (activate && (t == 0 || enabled == 0))
            {
                ShowWindow(Handle, SW_SHOW);
                SetForegroundWindow(Handle);
            }
            if (t >= 1) break;
            if (DwmFlush() != 0) Thread.Sleep(8);
            if (!Program.PumpMessages()) break;
        }
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        KillTimer(Handle, 1);
        _closedAt = Environment.TickCount64;
        ShowWindow(Handle, SW_HIDE);
        _canvas?.Dispose();
        _plain?.Dispose();
        _canvas = _plain = null;
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    private void UpdateAnimation()
    {
        int animation = 0;
        SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &animation, 0);
        if (animation != 0 && _rows.Any(row => row.Busy)) SetTimer(Handle, 1, 180, 0);
        else KillTimer(Handle, 1);
    }

    /// <summary>Handles the panel window's messages.</summary>
    public nint WindowProc(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_TIMER when wParam == 1 && IsOpen:
                Draw();
                Show(0, 0, 255, whole: true);
                return 0;
            case WM_MOUSEMOVE:
                if (!_trackingMouse)
                {
                    var tracking = new TRACKMOUSEEVENT { Size = (uint)sizeof(TRACKMOUSEEVENT), Flags = TME_LEAVE, Window = Handle };
                    _trackingMouse = TrackMouseEvent(&tracking) != 0;
                }
                int under = RowAt((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));
                _byKeyboard = false;
                Hover(under >= 0 && !_rows[under].Enabled ? -1 : under);
                return 0;
            case WM_MOUSELEAVE:
                _trackingMouse = false;
                if (!_byKeyboard) Hover(-1);
                return 0;
            case WM_LBUTTONUP:
                Choose(RowAt((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)), (short)(lParam & 0xFFFF) / _scale);
                return 0;
            case WM_KEYDOWN when (int)wParam is VK_DOWN or VK_UP:
                int step = (int)wParam == VK_DOWN ? 1 : -1, next = _hovered;
                // Past the rows that do nothing right now; the first row of a panel always does something.
                do next = next < 0 ? (step > 0 ? 0 : _rows.Length - 1) : (next + step + _rows.Length) % _rows.Length;
                while (!_rows[next].Enabled);
                _byKeyboard = true;
                Hover(next);
                return 0;
            case WM_KEYDOWN when (int)wParam is VK_RETURN or VK_SPACE:
                Choose(_hovered);
                return 0;
            case WM_KEYDOWN when (int)wParam == VK_ESCAPE:
            case WM_ACTIVATE when (wParam & 0xFFFF) == WA_INACTIVE:
                Close();
                return 0;
            default:
                return DefWindowProcW(Handle, message, wParam, lParam);
        }
    }

    /// <summary>Draws a panel; also used for the pictures in the README.</summary>
    /// <param name="hovered">The row under the pointer, or -1.</param>
    public static void Draw(Canvas canvas, BudsStatus? status, PanelRow[] rows, Look look, uint accent, int hovered = -1)
    {
        Palette palette = Palette.For(look);
        Scene.DrawSurface(canvas, Scene.MARGIN, Scene.MARGIN, WIDTH, HeightOf(rows), RADIUS, palette);

        DrawEarbuds(canvas, status, HasNoiseRow(rows), palette, accent);
        DrawRows(canvas, rows, look, palette, accent, hovered);
    }

    /// <summary>The same picture as on the connect card: earbuds side by side, each level under its earbud.</summary>
    /// <param name="noiseBelow">The noise row follows, so the line that only names the mode is left out.</param>
    internal static void DrawEarbuds(Canvas canvas, BudsStatus? status, bool noiseBelow, Palette palette, uint accent)
    {
        const float x = Scene.MARGIN, y = Scene.MARGIN, center = Scene.MARGIN + WIDTH / 2;
        canvas.Text(status?.Name ?? Texts.NotConnected, canvas.Font(16, semibold: true), x + 20, y + 16, WIDTH - 40, 24, palette.Text, Canvas.ALIGN_CENTER);
        if (status is { Generic: true })
        {
            canvas.Text(Texts.Connected, canvas.Font(13, semibold: false), x + 20, y + 42, WIDTH - 40, 20, palette.Secondary, Canvas.ALIGN_CENTER);
            canvas.Text("", canvas.IconFont(48), center - 40, y + 67, 80, 64, Scene.Readable(accent, palette), Canvas.ALIGN_CENTER);
            if (status.Battery is int battery)
            {
                canvas.Text($"{Texts.Battery}  {battery}%", canvas.Font(14, semibold: true), x + 20, y + 137, WIDTH - 40, 22, palette.Text, Canvas.ALIGN_CENTER);
                Scene.DrawLevel(canvas, center - 56, y + 167, 112, battery, 1, palette);
            }
        }
        else if (status is null)
        {
            Scene.DrawBud(canvas, center - BUD_OFFSET, y + BUD_Y + 4, BUD_SIZE, mirrored: false, palette, ghost: true);
            Scene.DrawBud(canvas, center + BUD_OFFSET, y + BUD_Y + 4, BUD_SIZE, mirrored: true, palette, ghost: true);
            canvas.Text(Texts.HowToConnect, canvas.Font(13, semibold: false), x + 36, y + 134, WIDTH - 72, 40, palette.Secondary, Canvas.ALIGN_CENTER, wrap: true);
        }
        else
        {
            canvas.Text(Texts.StatusLine(status), canvas.Font(14, semibold: false), x + 20, y + 39, WIDTH - 40, 20, palette.Secondary, Canvas.ALIGN_CENTER);
            // Lit in the accent color while these earbuds play this PC's audio.
            if (status.OwnsAudio == true && palette.Stage > 0)
                canvas.FillEllipse(center - 110, y + BUD_Y - 54, 220, 108, 0.5f, 0.5f, Scene.Fade(accent, palette.Stage), accent & 0xFFFFFF, soft: true);
            // The case stands between the earbuds while they know its level; they move apart for it.
            float offset = status.Settings?.CaseBattery is null ? BUD_OFFSET : BUD_OFFSET_AROUND_CASE;
            nint caption = canvas.Font(12, semibold: false);
            if (status.Settings is { CaseBattery: int caseLevel } settings)
            {
                Scene.DrawCase(canvas, center, y + BUD_Y, CASE_SIZE, palette, settings.ChargingCase);
                if (settings.ChargingCase) Scene.DrawChargingBadge(canvas, center + CASE_SIZE * 0.42f, y + BUD_Y + CASE_SIZE * 0.34f, palette);
                Scene.DrawLevelText(canvas, center, y + 128, Texts.Case, caseLevel, palette, size: 13);
                Scene.DrawLevel(canvas, center - 24, y + 152, 48, caseLevel, 1, palette, settings.ChargingCase);
                if (settings.ChargingCase) canvas.Text(Texts.Charging, caption, center - 40, y + PLACE_Y, 80, 16, palette.Secondary, Canvas.ALIGN_CENTER);
            }
            for (int side = 0; side < 2; side++)
            {
                float budX = center + (side == 0 ? -offset : offset);
                int? level = side == 0 ? status.BatteryLeft : status.BatteryRight, place = side == 0 ? status.PlaceLeft : status.PlaceRight;
                bool away = Scene.IsAway(level, side == 0 ? status.BatteryRight : status.BatteryLeft) || BudsProperties.IsInCase(place);
                Scene.DrawBud(canvas, budX, y + BUD_Y, BUD_SIZE, mirrored: side == 1, palette, ghost: away);
                bool charging = status.Settings is { } known && (side == 0 ? known.ChargingLeft : known.ChargingRight);
                // On the earbud's outer, lower edge, where it does not cover the touch surface.
                if (charging) Scene.DrawChargingBadge(canvas, budX + (side == 0 ? -1 : 1) * BUD_SIZE * 0.3f, y + BUD_Y + BUD_SIZE * 0.3f, palette);
                Scene.DrawLevelText(canvas, budX, y + 128, side == 0 ? Texts.Left : Texts.Right, level, palette, size: 13);
                Scene.DrawLevel(canvas, budX - 24, y + 152, 48, level, 1, palette, charging);
                canvas.Text(Texts.Place(place, charging), caption, budX - 50, y + PLACE_Y, 100, 16, palette.Secondary, Canvas.ALIGN_CENTER);
            }
            if (!noiseBelow)
                canvas.Text(Texts.Noise(status.Noise), caption, x + 20, y + HEADER_HEIGHT - 28, WIDTH - 40, 18, palette.Secondary, Canvas.ALIGN_CENTER);
        }
    }

    private static void DrawRows(Canvas canvas, PanelRow[] rows, Look look, Palette palette, uint accent, int hovered)
    {
        const float x = Scene.MARGIN, right = Scene.MARGIN + WIDTH - 16;
        nint label = canvas.Font(14, semibold: false), icon = canvas.IconFont(16);
        float rowY = Scene.MARGIN + HeaderHeight(rows) + PADDING;
        for (int i = 0; i < rows.Length; i++)
        {
            PanelRow row = rows[i];
            if (row.StartsGroup)
            {
                canvas.FillRect(x + 16, rowY + GROUP_GAP / 2 - 0.5f, WIDTH - 32, 1, palette.Track);
                rowY += GROUP_GAP;
            }
            // High contrast has no fainter text; there the row that does nothing is the one the pointer does not mark.
            uint ink = row.Enabled || look == Look.Contrast ? palette.Text : Scene.Fade(palette.Text, DISABLED_OPACITY);
            uint quiet = row.Enabled || look == Look.Contrast ? palette.Secondary : Scene.Fade(palette.Secondary, DISABLED_OPACITY);
            // What stands at the row's end, from the edge inwards; the label gets the room that is left.
            float end = right;
            if (row.Busy)
            {
                end -= 30;
                int phase = (int)(Environment.TickCount64 / 180 % 3);
                for (int dot = 0; dot < 3; dot++)
                    canvas.FillCircle(end + dot * 8, rowY + ROW_HEIGHT / 2, dot == phase ? 3 : 2, dot == phase ? accent : palette.Secondary);
                end -= 5;
            }
            if (row.On is bool on)
            {
                DrawSwitch(canvas, end -= 40, rowY + ROW_HEIGHT / 2 - 10, on, palette, accent);
                end -= 8;
            }
            if (row.OpensElsewhere) canvas.Text(OPENS_ELSEWHERE_GLYPH, canvas.IconFont(12), end -= 20, rowY, 20, ROW_HEIGHT, palette.Secondary, Canvas.ALIGN_CENTER);
            if (row.Action == PanelAction.OpenPage) canvas.Text(OPENS_PAGE_GLYPH, canvas.IconFont(10), end -= 16, rowY, 16, ROW_HEIGHT, quiet, Canvas.ALIGN_CENTER);
            if (row.Choices is { } choices)
                DrawChoices(canvas, rowY + (ROW_HEIGHT - CHOICE_HEIGHT) / 2, choices, row.Selected, palette, accent, ChoiceRight(canvas, row));
            if (!row.ChoicesOnly)
            {
                float labelX = x + (row.Glyph.Length == 0 ? PLAIN_LABEL_X : 52);
                // The close mark fills its whole box in the icon font; drawn smaller it weighs as much as the others.
                if (row.Glyph.Length > 0)
                    canvas.Text(row.Glyph, row.Action == PanelAction.Exit ? canvas.IconFont(12) : icon, x + 16, rowY, 28, ROW_HEIGHT, ink, Canvas.ALIGN_CENTER);
                canvas.Text(row.Label, label, labelX, rowY, (row.Choices is null ? end : ChoicePlaces(canvas, row.Choices)[0].X - 8) - labelX, ROW_HEIGHT, ink);
            }
            if (i == hovered) DrawHover(canvas, rowY, look, palette);
            rowY += ROW_HEIGHT;
        }
    }

    /// <summary>The pointer's row is marked on top of a copy of the panel, so moving the pointer never redraws the panel.</summary>
    private static void DrawHover(Canvas canvas, float rowY, Look look, Palette palette)
    {
        float left = Scene.MARGIN + PADDING, width = WIDTH - 2 * PADDING;
        if (look == Look.Contrast) canvas.StrokeRoundRect(left + 1, rowY + 1, width - 2, ROW_HEIGHT - 2, 5, 2, palette.Hover);
        else canvas.FillRoundRect(left, rowY, width, ROW_HEIGHT, 5, palette.Hover);
    }

    /// <summary>A switch: where the knob sits tells its state, the color only repeats it.</summary>
    private static void DrawSwitch(Canvas canvas, float x, float y, bool on, Palette palette, uint accent)
    {
        const float LONG = 40, HIGH = 20;
        if (on)
        {
            uint fill = Scene.Readable(accent, palette);
            canvas.FillRoundRect(x, y, LONG, HIGH, HIGH / 2, fill);
            canvas.FillCircle(x + LONG - HIGH / 2, y + HIGH / 2, 6, Scene.Contrast(fill, 0xFFFFFFFF) >= 3 ? 0xFFFFFFFF : 0xFF000000);
        }
        else
        {
            canvas.StrokeRoundRect(x + 0.5f, y + 0.5f, LONG - 1, HIGH - 1, HIGH / 2, 1, palette.Secondary);
            canvas.FillCircle(x + HIGH / 2, y + HIGH / 2, 5, palette.Secondary);
        }
    }

    /// <summary>The values of a choice side by side: the filled one is the current one, the others are what a click gets.</summary>
    /// <param name="right">Where the last value ends, in window units.</param>
    public static void DrawChoices(Canvas canvas, float y, string[] choices, int selected, Palette palette, uint accent, float right = CHOICE_RIGHT)
    {
        (float X, float Width)[] places = ChoicePlaces(canvas, choices, right);
        nint font = canvas.Font(CHOICE_FONT, semibold: false);
        // Outlined like the switch that is off, not filled: the other values keep the panel's own background under their text.
        canvas.StrokeRoundRect(places[0].X + 0.5f, y + 0.5f, places[^1].X + places[^1].Width - places[0].X - 1, CHOICE_HEIGHT - 1, 6, 1, palette.Secondary);
        for (int i = 0; i < choices.Length; i++)
        {
            uint text = palette.Secondary;
            if (i == selected)
            {
                uint fill = Scene.Readable(accent, palette);
                canvas.FillRoundRect(places[i].X + 2, y + 2, places[i].Width - 4, CHOICE_HEIGHT - 4, 4, fill);
                text = Scene.Contrast(fill, 0xFFFFFFFF) >= 4.5f ? 0xFFFFFFFF : 0xFF000000;
            }
            canvas.Text(choices[i], font, places[i].X, y, places[i].Width, CHOICE_HEIGHT, text, Canvas.ALIGN_CENTER);
        }
    }

    /// <summary>Where each value of a choice sits, in window units; the last one ends at <paramref name="right"/>, by default the panel's right padding.</summary>
    public static (float X, float Width)[] ChoicePlaces(Canvas canvas, string[] choices, float right = CHOICE_RIGHT)
    {
        nint font = canvas.Font(CHOICE_FONT, semibold: false);
        var places = new (float, float)[choices.Length];
        float x = right;
        for (int i = choices.Length - 1; i >= 0; i--)
        {
            float width = MathF.Ceiling(canvas.Measure(choices[i], font)) + 20;
            places[i] = (x -= width, width);
        }
        return places;
    }

    /// <summary>Where a row's last value ends: at the panel's right padding, or so that choices standing alone are centered.</summary>
    private static float ChoiceRight(Canvas canvas, PanelRow row) => row.ChoicesOnly
        ? Scene.MARGIN + WIDTH / 2 + ChoicePlaces(canvas, row.Choices!).Sum(place => place.Width) / 2 : CHOICE_RIGHT;

    /// <summary>The value at a horizontal position, in window units; -1 when there is none there.</summary>
    public static int ChoiceAt((float X, float Width)[] places, float x) => Array.FindIndex(places, place => x >= place.X && x < place.X + place.Width);

    private void Draw()
    {
        int width = (int)MathF.Ceiling((WIDTH + 2 * Scene.MARGIN) * _scale), height = (int)MathF.Ceiling((HeightOf(_rows) + 2 * Scene.MARGIN) * _scale);
        if (_plain is null || _plain.Height != height || _plain.Width != width)
        {
            _plain?.Dispose();
            _canvas?.Dispose();
            _plain = new Canvas(width, height, _scale);
            _canvas = new Canvas(width, height, _scale);
        }
        Look look = Palette.CurrentLook();
        _plain.Clear();
        Draw(_plain, _status, _rows, look, Palette.Accent(look));
        _canvas!.CopyFrom(_plain);
        if (_hovered >= 0) DrawHover(_canvas, RowTop(_hovered), look, Palette.For(look));
    }

    /// <param name="slideX">How far from its place the panel is shown, in pixels; so for <paramref name="slideY"/>.</param>
    private void Show(int slideX, int slideY, byte opacity, bool whole)
    {
        var none = new RECT { Right = 1, Bottom = 1 };
        if (_canvas is not null && !_canvas.ShowOn(Handle, _x + slideX, _y + slideY, opacity, whole ? null : &none))
            Log.Write($"panel could not be shown, error {Marshal.GetLastPInvokeError()}");
    }

    /// <param name="pointerX">Where the row was clicked, in window units; NaN when it was chosen with the keyboard.</param>
    private void Choose(int row, float pointerX = float.NaN)
    {
        if (row < 0 || row >= _rows.Length || !_rows[row].Enabled) return;
        PanelRow chosen = _rows[row];
        int choice = 0;
        if (chosen.Choices is { } choices && _plain is not null)
        {
            // A click on a value picks it; a click beside them, like Enter, takes the next one.
            int hit = ChoiceAt(ChoicePlaces(_plain, choices, ChoiceRight(_plain, chosen)), pointerX);
            choice = hit >= 0 ? hit : (chosen.Selected + 1) % choices.Length;
            if (choice == chosen.Selected) return;
        }
        if (!chosen.KeepsPanelOpen) Close();
        Chosen?.Invoke(chosen.Action, choice, chosen.Id);
    }

    private void Hover(int row)
    {
        if (row == _hovered || !IsOpen || _canvas is null) return;
        _hovered = row;
        Look look = Palette.CurrentLook();
        _canvas.CopyFrom(_plain!);
        if (row >= 0) DrawHover(_canvas, RowTop(row), look, Palette.For(look));
        Show(0, 0, 255, whole: true);
    }

    private float RowTop(int index)
    {
        float top = Scene.MARGIN + HeaderHeight(_rows) + PADDING;
        for (int i = 0; i <= index; i++) top += (_rows[i].StartsGroup ? GROUP_GAP : 0) + (i < index ? ROW_HEIGHT : 0);
        return top;
    }

    /// <summary>The row at a point of the window, in pixels; -1 when there is none.</summary>
    private int RowAt(int x, int y)
    {
        float unitX = x / _scale, unitY = y / _scale;
        if (unitX < Scene.MARGIN + PADDING || unitX > Scene.MARGIN + WIDTH - PADDING) return -1;
        for (int i = 0; i < _rows.Length; i++)
        {
            float top = RowTop(i);
            if (unitY >= top && unitY < top + ROW_HEIGHT) return i;
        }
        return -1;
    }
}
