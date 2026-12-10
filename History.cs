using System.Runtime.InteropServices;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>What a row of the history tells.</summary>
internal enum HistoryKind
{
    /// <summary>A heading: the day the rows under it belong to.</summary>
    Day,
    Connected,
    Disconnected,
    /// <summary>The connection ended with both earbuds in their case.</summary>
    PutAway,
    /// <summary>The connection went away and came back within a minute.</summary>
    Dropped,
    AudioHere,
    AudioAway,
    LowBattery,
    /// <summary>Windows said the earbuds were connected, but they did not answer.</summary>
    NoAnswer,
    /// <summary>A line of the log as it was written.</summary>
    Line,
}

/// <summary>One row of the history window.</summary>
/// <param name="Time">The time of day as the log has it; empty for a heading.</param>
/// <param name="Detail">Said after the text in a quieter color.</param>
internal readonly record struct HistoryRow(HistoryKind Kind, string Time, string Text, string Detail = "");

/// <summary>What the history window shows at a moment.</summary>
/// <param name="FullLog">True shows every line of the log instead of the events read out of it.</param>
/// <param name="Scroll">How far the rows are scrolled, in 96-DPI units.</param>
/// <param name="Hot">What the pointer is on: a view's index, <see cref="HistoryWindow.COPY"/>, or -1.</param>
internal readonly record struct HistoryView(List<HistoryRow> Rows, bool FullLog, float Scroll = 0, bool Copied = false, int Hot = -1);

/// <summary>
/// The window that shows what happened to the earbuds: connections, drops and audio switches read
/// out of the log, or the log itself. It exists only while it is open.
/// </summary>
internal sealed unsafe class HistoryWindow
{
    public const string WINDOW_CLASS = "BudsSwitchHistory";
    public const float WIDTH = 520, HEIGHT = 640;
    public const int COPY = 2;

    private const float MIN_WIDTH = 400, MIN_HEIGHT = 320;
    private const float BAR_HEIGHT = 52, SUMMARY_HEIGHT = 80, EVENT_HEIGHT = 40, LINE_HEIGHT = 26, DAY_HEIGHT = 38, EDGE = 20;
    private const float TIME_WIDTH = 64;
    private const int SHORT_DROP_SECONDS = 60;
    // "Copy" in Segoe Fluent Icons.
    private const string COPY_GLYPH = "";
    private const uint MSG_LOG = WM_APP + 30;
    private const nuint RELOAD_TIMER = 40, COPIED_TIMER = 41;
    private const uint RELOAD_MS = 200, COPIED_MS = 1500;
    // The drawing surface grows in steps, so dragging the window's edge does not rebuild it at every pixel.
    private const int SURFACE_STEP = 256;

    private readonly float _scale = GetDpiForSystem() / 96f;
    private Canvas? _canvas;
    private List<HistoryRow> _rows = [];
    private bool _fullLog, _copied, _trackingMouse;
    private float _scroll;
    private int _hot = -1;

    public nint Handle { get; }

    /// <summary>Raised when the window has been closed and must not be used again.</summary>
    public event Action? Closed;

    public HistoryWindow()
    {
        RECT work;
        SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
        int width = (int)(WIDTH * _scale), height = Math.Min((int)(HEIGHT * _scale), work.Bottom - work.Top);
        Handle = CreateWindowExW(0, WINDOW_CLASS, Texts.HistoryTitle, WS_OVERLAPPEDWINDOW,
            (work.Left + work.Right - width) / 2, (work.Top + work.Bottom - height) / 2, width, height, 0, 0, GetModuleHandleW(null), 0);
        if (Handle == 0) throw new InvalidOperationException($"could not create the history window, error {Marshal.GetLastPInvokeError()}");
        MatchTitleBar();
        Reload();
        nint window = Handle;
        Log.Written = () => PostMessageW(window, MSG_LOG, 0, 0);
    }

    /// <summary>Brings the window to the front, also when it was minimized.</summary>
    public void Show()
    {
        ShowWindow(Handle, SW_SHOWNORMAL);
        SetForegroundWindow(Handle);
    }

    /// <summary>Shows the texts in the language that was just chosen.</summary>
    public void Refresh() => Reload();

    /// <summary>What happened to the earbuds, newest first, under a heading per day.</summary>
    /// <param name="lines">The log, oldest line first.</param>
    public static List<HistoryRow> Events(string[] lines)
    {
        var found = new List<(string Date, HistoryRow Row)>();
        bool? ownsAudio = null, connected = null;
        bool inCase = false;
        int downAt = -1;
        foreach (string line in lines)
        {
            if (!TrySplit(line, out string date, out string time, out string message)) continue;
            if (message.StartsWith("started, version", StringComparison.Ordinal))
            {
                // A new run of the app knows nothing of the one before: its first lines are not changes.
                ownsAudio = connected = null;
                inCase = false;
                downAt = -1;
            }
            else if (message.EndsWith(": channel open", StringComparison.Ordinal))
            {
                ownsAudio = null;
                // Windows does not report the link when the radio itself has just come back; the channel is the first sign.
                if (connected == false) Up(date, time);
                connected = true;
            }
            else if (message.StartsWith("radio closed: radio ", StringComparison.Ordinal))
            {
                // No radio, no link.
                if (connected == true) Down(date, time);
                connected = false;
            }
            // Type 1 is the connection itself. Type 2, the call-audio link, comes and goes while the earbuds stay connected.
            else if (message.StartsWith("link type 1 ", StringComparison.Ordinal))
            {
                ownsAudio = null;
                if (message.Contains(" down: ")) Down(date, time);
                else Up(date, time);
            }
            else if (message.StartsWith(Log.DIAGNOSTIC + "type 45", StringComparison.Ordinal) && message.Contains(" 0206="))
            {
                // On its first morning 0.5.0 wrote the places only in the frame dump; 4 is "in the case".
                inCase = message.Contains(" 0206=4 ") && message.Contains(" 0207=4 ");
            }
            else if (message.Contains(": left ") && message.Contains(", right "))
            {
                // "in case" or "in open case", for both.
                inCase = message.EndsWith("case", StringComparison.Ordinal) && message.Contains("case, right ");
            }
            else if (message.EndsWith(": audio owner: this PC", StringComparison.Ordinal))
            {
                if (ownsAudio == false) found.Add((date, new(HistoryKind.AudioHere, time, Texts.SwitchedToThisPc)));
                ownsAudio = true;
            }
            else if (message.EndsWith(": audio owner: other device", StringComparison.Ordinal))
            {
                if (ownsAudio == true) found.Add((date, new(HistoryKind.AudioAway, time, Texts.AudioMovedAway)));
                ownsAudio = false;
            }
            else if (message.IndexOf(": battery low (", StringComparison.Ordinal) is int low and >= 0)
            {
                found.Add((date, new(HistoryKind.LowBattery, time, Texts.BatteryLow, message[(low + 15)..].TrimEnd(')'))));
            }
            else if (message.Contains(": channel keeps failing"))
            {
                found.Add((date, new(HistoryKind.NoAnswer, time, Texts.NoAnswer)));
            }
        }
        return UnderDays(found);

        void Down(string date, string time)
        {
            // Earbuds put into their case are not a drop, however soon they come out again.
            downAt = inCase ? -1 : (int)TimeSpan.Parse(time).TotalSeconds;
            connected = false;
            found.Add((date, inCase ? new(HistoryKind.PutAway, time, Texts.EarbudsPutAway) : new(HistoryKind.Disconnected, time, Texts.EarbudsDisconnected)));
            inCase = false;
        }

        // A link that is back within a minute is told as one short drop.
        void Up(string date, string time)
        {
            int gap = (int)TimeSpan.Parse(time).TotalSeconds - downAt;
            if (downAt >= 0 && gap is >= 0 and <= SHORT_DROP_SECONDS && found[^1] is (string day, { Kind: HistoryKind.Disconnected } down) && day == date)
                found[^1] = (date, new(HistoryKind.Dropped, down.Time, Texts.Dropped(gap)));
            else
                found.Add((date, new(HistoryKind.Connected, time, Texts.EarbudsConnected)));
            downAt = -1;
            connected = true;
        }
    }

    /// <summary>Every line of the log but the diagnostic ones, newest first, under a heading per day.</summary>
    public static List<HistoryRow> FullLog(string[] lines)
    {
        var found = new List<(string Date, HistoryRow Row)>();
        foreach (string line in lines)
        {
            if (!TrySplit(line, out string date, out string time, out string message))
                // The further lines of an error keep the day of its first line.
                found.Add((found.Count > 0 ? found[^1].Date : "", new(HistoryKind.Line, "", line)));
            else if (!message.StartsWith(Log.DIAGNOSTIC, StringComparison.Ordinal))
                found.Add((date, new(HistoryKind.Line, time, message)));
        }
        return UnderDays(found);
    }

    /// <summary>Draws the window's content; also used for the pictures in the README.</summary>
    /// <param name="width">The width to fill, in 96-DPI units.</param>
    /// <param name="height">The height to fill, in 96-DPI units.</param>
    public static void Draw(Canvas canvas, float width, float height, in HistoryView view, Look look, uint accent)
    {
        Palette palette = Palette.For(look);
        canvas.Clear(palette.SurfaceBottom);
        if (view.Rows.Count == 0)
        {
            canvas.Text(Texts.HistoryEmpty, canvas.Font(16, semibold: true), EDGE, height / 2 - 24, width - 2 * EDGE, 24, palette.Text, Canvas.ALIGN_CENTER);
            canvas.Text(Texts.HistoryEmptyHint, canvas.Font(13, semibold: false), EDGE, height / 2 + 2, width - 2 * EDGE, 20, palette.Secondary, Canvas.ALIGN_CENTER);
        }
        else
        {
            float y = BAR_HEIGHT - view.Scroll;
            if (!view.FullLog)
            {
                DrawSummary(canvas, y, width, view.Rows, palette);
                y += SUMMARY_HEIGHT;
            }
            foreach (HistoryRow row in view.Rows)
            {
                float rowHeight = HeightOf(row.Kind);
                if (y + rowHeight > BAR_HEIGHT) DrawRow(canvas, y, width, row, palette, accent);
                y += rowHeight;
                if (y >= height) break;
            }

            float content = ContentHeight(view.Rows, view.FullLog), room = height - BAR_HEIGHT;
            if (content > room)
            {
                // Shows where in the list the window is; the wheel and the keys do the scrolling.
                float thumb = Math.Max(28, room * room / content);
                canvas.FillRoundRect(width - 7, BAR_HEIGHT + 3 + (room - 6 - thumb) * view.Scroll / (content - room), 4, thumb, 2, Scene.Fade(palette.Text, 0.4f));
            }
        }

        // The bar is drawn last: the rows scroll away under it.
        canvas.FillRect(0, 0, width, BAR_HEIGHT, palette.SurfaceBottom);
        canvas.FillRect(0, BAR_HEIGHT - 1, width, 1, palette.Track);
        float top = (BAR_HEIGHT - Panel.CHOICE_HEIGHT) / 2;
        (float X, float Width)[] views = ViewPlaces(canvas);
        (float copyX, float copyWidth) = CopyPlace(canvas, width, view.Copied);
        if (view.Hot == COPY) canvas.FillRoundRect(copyX, top, copyWidth, Panel.CHOICE_HEIGHT, 6, palette.Hover);
        else if (view.Hot >= 0 && view.Hot != (view.FullLog ? 1 : 0))
            canvas.FillRoundRect(views[view.Hot].X + 2, top + 2, views[view.Hot].Width - 4, Panel.CHOICE_HEIGHT - 4, 4, palette.Hover);
        Panel.DrawChoices(canvas, top, Texts.HistoryViews, view.FullLog ? 1 : 0, palette, accent, views[^1].X + views[^1].Width);
        canvas.StrokeRoundRect(copyX + 0.5f, top + 0.5f, copyWidth - 1, Panel.CHOICE_HEIGHT - 1, 6, 1, palette.Secondary);
        canvas.Text(COPY_GLYPH, canvas.IconFont(13), copyX + 8, top, 18, Panel.CHOICE_HEIGHT, palette.Text, Canvas.ALIGN_CENTER);
        canvas.Text(view.Copied ? Texts.Copied : Texts.Copy, canvas.Font(13, semibold: false), copyX + 30, top, copyWidth - 38, Panel.CHOICE_HEIGHT, palette.Text);
    }

    /// <summary>Handles the history window's messages.</summary>
    public nint WindowProc(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_PAINT:
                Paint();
                return 0;
            // Every pixel is painted anyway; erasing first would only flicker.
            case WM_ERASEBKGND:
                return 1;
            case WM_SIZE:
                InvalidateRect(Handle, null, 0);
                return 0;
            case WM_GETMINMAXINFO:
                ((MINMAXINFO*)lParam)->MinTrackSize = new POINT { X = (int)(MIN_WIDTH * _scale), Y = (int)(MIN_HEIGHT * _scale) };
                return 0;
            case WM_MOUSEWHEEL:
                ScrollBy(-(short)((wParam >> 16) & 0xFFFF) * 3 * EVENT_HEIGHT / WHEEL_DELTA);
                return 0;
            case WM_MOUSEMOVE:
                if (!_trackingMouse)
                {
                    var tracking = new TRACKMOUSEEVENT { Size = (uint)sizeof(TRACKMOUSEEVENT), Flags = TME_LEAVE, Window = Handle };
                    _trackingMouse = TrackMouseEvent(&tracking) != 0;
                }
                Heat(ControlAt((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)));
                return 0;
            case WM_MOUSELEAVE:
                _trackingMouse = false;
                Heat(-1);
                return 0;
            case WM_LBUTTONUP:
                int control = ControlAt((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));
                if (control == COPY) Copy();
                else if (control >= 0) ShowView(fullLog: control == 1);
                return 0;
            case WM_KEYDOWN:
                OnKey((int)wParam);
                return 0;
            case WM_TIMER when (nuint)wParam == RELOAD_TIMER:
                KillTimer(Handle, RELOAD_TIMER);
                Reload();
                return 0;
            case WM_TIMER when (nuint)wParam == COPIED_TIMER:
                KillTimer(Handle, COPIED_TIMER);
                _copied = false;
                InvalidateRect(Handle, null, 0);
                return 0;
            // Lines often come several at a time; the window reads the log once they have all arrived.
            case MSG_LOG:
                SetTimer(Handle, RELOAD_TIMER, RELOAD_MS, 0);
                return 0;
            // Windows may have changed between light and dark.
            case WM_SETTINGCHANGE:
                MatchTitleBar();
                InvalidateRect(Handle, null, 0);
                return 0;
            case WM_DESTROY:
                Log.Written = null;
                _canvas?.Dispose();
                _canvas = null;
                Closed?.Invoke();
                SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
                return 0;
            default:
                return DefWindowProcW(Handle, message, wParam, lParam);
        }
    }

    private static bool TrySplit(string line, out string date, out string time, out string message)
    {
        date = time = message = "";
        if (line.Length <= Log.TIME_LENGTH || line[2] != '-' || line[5] != ' ' || line[8] != ':' || line[14] != ' ') return false;
        (date, time, message) = (line[..5], line[6..14], line[Log.TIME_LENGTH..]);
        return true;
    }

    /// <summary>Turns rows in the log's order into the list the window shows: newest first, a heading where the day changes.</summary>
    private static List<HistoryRow> UnderDays(List<(string Date, HistoryRow Row)> found)
    {
        var rows = new List<HistoryRow>(found.Count + 8);
        string day = "\0";
        for (int i = found.Count - 1; i >= 0; i--)
        {
            if (found[i].Date != day) rows.Add(new(HistoryKind.Day, "", Texts.Day(day = found[i].Date)));
            rows.Add(found[i].Row);
        }
        return rows;
    }

    private static float HeightOf(HistoryKind kind) => kind switch { HistoryKind.Day => DAY_HEIGHT, HistoryKind.Line => LINE_HEIGHT, _ => EVENT_HEIGHT };

    private static float ContentHeight(List<HistoryRow> rows, bool fullLog)
    {
        float height = fullLog || rows.Count == 0 ? 8 : SUMMARY_HEIGHT + 8;
        foreach (HistoryRow row in rows) height += HeightOf(row.Kind);
        return height;
    }

    /// <summary>The answer to "did it drop today?", before the list.</summary>
    private static void DrawSummary(Canvas canvas, float y, float width, List<HistoryRow> rows, Palette palette)
    {
        int drops = 0, switches = 0;
        // The first heading is the newest day; rows count only when that day is today.
        for (int i = 1; rows[0].Text == Texts.Today && i < rows.Count && rows[i].Kind != HistoryKind.Day; i++)
        {
            if (rows[i].Kind == HistoryKind.Dropped) drops++;
            if (rows[i].Kind == HistoryKind.AudioHere) switches++;
        }
        canvas.Text(drops == 0 ? Texts.NoDropsToday : Texts.DropsToday(drops), canvas.Font(20, semibold: true), EDGE, y + 16, width - 2 * EDGE, 28, palette.Text);
        canvas.Text(switches > 0 ? Texts.SwitchesToday(switches) : Texts.NoSwitchesToday, canvas.Font(13, semibold: false), EDGE, y + 46, width - 2 * EDGE, 20, palette.Secondary);
    }

    private static void DrawRow(Canvas canvas, float y, float width, HistoryRow row, Palette palette, uint accent)
    {
        float right = width - EDGE;
        if (row.Kind == HistoryKind.Day)
        {
            canvas.Text(row.Text, canvas.Font(13, semibold: true), EDGE, y + 10, right - EDGE, DAY_HEIGHT - 10, palette.Secondary);
            return;
        }
        if (row.Kind == HistoryKind.Line)
        {
            canvas.Text(row.Time, canvas.Font(12, semibold: false), EDGE, y, TIME_WIDTH, LINE_HEIGHT, palette.Secondary);
            canvas.Text(row.Text, canvas.Font(13, semibold: false), EDGE + TIME_WIDTH, y, right - EDGE - TIME_WIDTH, LINE_HEIGHT, palette.Text);
            return;
        }

        // The mark and the words both tell what happened; the color only repeats it.
        (string glyph, uint tone) = row.Kind switch
        {
            HistoryKind.Connected => ("", palette.Good),
            HistoryKind.Disconnected or HistoryKind.PutAway => ("", palette.Secondary),
            HistoryKind.Dropped or HistoryKind.NoAnswer => ("", palette.Low),
            HistoryKind.AudioHere => ("", Scene.Readable(accent, palette)),
            HistoryKind.AudioAway => ("", palette.Secondary),
            _ => ("", palette.Critical),
        };
        nint font = canvas.Font(14, semibold: false);
        float textX = EDGE + 36, textRoom = right - TIME_WIDTH - 8 - textX;
        canvas.Text(glyph, canvas.IconFont(16), EDGE, y, 24, EVENT_HEIGHT, tone, Canvas.ALIGN_CENTER);
        canvas.Text(row.Text, font, textX, y, textRoom, EVENT_HEIGHT, palette.Text);
        float used = MathF.Ceiling(canvas.Measure(row.Text, font)) + 10;
        if (row.Detail.Length > 0 && used < textRoom)
            canvas.Text(row.Detail, canvas.Font(13, semibold: false), textX + used, y, textRoom - used, EVENT_HEIGHT, palette.Secondary);
        // Hours and minutes; the seconds are in the full log.
        canvas.Text(row.Time.Length > 5 ? row.Time[..5] : row.Time, canvas.Font(13, semibold: false), right - TIME_WIDTH, y, TIME_WIDTH, EVENT_HEIGHT, palette.Secondary, Canvas.ALIGN_FAR);
    }

    /// <summary>Where the two views' names sit in the bar.</summary>
    private static (float X, float Width)[] ViewPlaces(Canvas canvas)
    {
        // Laid out from the right like every choice; the names' own width puts their left edge on the margin.
        float width = -Panel.ChoicePlaces(canvas, Texts.HistoryViews, 0)[0].X;
        return Panel.ChoicePlaces(canvas, Texts.HistoryViews, EDGE + width);
    }

    private static (float X, float Width) CopyPlace(Canvas canvas, float width, bool copied)
    {
        float own = MathF.Ceiling(canvas.Measure(copied ? Texts.Copied : Texts.Copy, canvas.Font(13, semibold: false))) + 42;
        return (width - EDGE - own, own);
    }

    private void MatchTitleBar()
    {
        int dark = Palette.CurrentLook() == Look.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));
    }

    private void Reload()
    {
        string[] lines = Log.ReadLines();
        _rows = _fullLog ? FullLog(lines) : Events(lines);
        InvalidateRect(Handle, null, 0);
    }

    private void ShowView(bool fullLog)
    {
        if (fullLog == _fullLog) return;
        _fullLog = fullLog;
        _scroll = 0;
        Reload();
    }

    private void Paint()
    {
        PAINTSTRUCT paint;
        nint dc = BeginPaint(Handle, &paint);
        RECT client;
        GetClientRect(Handle, &client);
        if (client.Right > 0 && client.Bottom > 0)
        {
            if (_canvas is null || _canvas.Width < client.Right || _canvas.Height < client.Bottom)
            {
                _canvas?.Dispose();
                _canvas = new Canvas((client.Right / SURFACE_STEP + 1) * SURFACE_STEP, (client.Bottom / SURFACE_STEP + 1) * SURFACE_STEP, _scale);
            }
            float width = client.Right / _scale, height = client.Bottom / _scale;
            _scroll = Math.Clamp(_scroll, 0, Math.Max(0, ContentHeight(_rows, _fullLog) - (height - BAR_HEIGHT)));
            Look look = Palette.CurrentLook();
            Draw(_canvas, width, height, new HistoryView(_rows, _fullLog, _scroll, _copied, _hot), look, Palette.Accent(look));
            BitBlt(dc, 0, 0, client.Right, client.Bottom, _canvas.Dc, 0, 0, SRCCOPY);
        }
        EndPaint(Handle, &paint);
    }

    private void ScrollBy(float distance)
    {
        // Paint keeps the position inside the list.
        _scroll += distance;
        InvalidateRect(Handle, null, 0);
    }

    private void OnKey(int key)
    {
        RECT client;
        GetClientRect(Handle, &client);
        float page = client.Bottom / _scale - BAR_HEIGHT - EVENT_HEIGHT;
        switch (key)
        {
            case VK_ESCAPE:
                DestroyWindow(Handle);
                break;
            case VK_UP or VK_DOWN:
                ScrollBy(key == VK_DOWN ? EVENT_HEIGHT : -EVENT_HEIGHT);
                break;
            case VK_PRIOR or VK_NEXT:
                ScrollBy(key == VK_NEXT ? page : -page);
                break;
            case VK_HOME or VK_END:
                ScrollBy(key == VK_END ? float.MaxValue / 2 : -float.MaxValue / 2);
                break;
            case VK_LEFT or VK_RIGHT or VK_TAB:
                ShowView(fullLog: key == VK_TAB ? !_fullLog : key == VK_RIGHT);
                break;
            case 'C' when GetKeyState(VK_CONTROL) < 0:
                Copy();
                break;
        }
    }

    /// <summary>What is at a point of the window, in pixels: a view's index, <see cref="COPY"/>, or -1.</summary>
    private int ControlAt(int x, int y)
    {
        float unitX = x / _scale, unitY = y / _scale, top = (BAR_HEIGHT - Panel.CHOICE_HEIGHT) / 2;
        if (_canvas is null || unitY < top || unitY >= top + Panel.CHOICE_HEIGHT) return -1;
        RECT client;
        GetClientRect(Handle, &client);
        (float copyX, float copyWidth) = CopyPlace(_canvas, client.Right / _scale, _copied);
        if (unitX >= copyX && unitX < copyX + copyWidth) return COPY;
        return Array.FindIndex(ViewPlaces(_canvas), place => unitX >= place.X && unitX < place.X + place.Width);
    }

    private void Heat(int control)
    {
        if (control == _hot) return;
        _hot = control;
        InvalidateRect(Handle, null, 0);
    }

    /// <summary>Puts what the window shows on the clipboard as text, oldest line first, the way a log is read.</summary>
    private void Copy()
    {
        string text;
        if (_fullLog)
        {
            text = string.Join("\r\n", Log.ReadLines().Where(line => !line.AsSpan(Math.Min(line.Length, Log.TIME_LENGTH)).StartsWith(Log.DIAGNOSTIC)));
        }
        else
        {
            var lines = new List<string>();
            string day = "";
            foreach (HistoryRow row in _rows)
            {
                if (row.Kind == HistoryKind.Day) day = row.Text;
                else lines.Add($"{day} {row.Time}  {row.Text}{(row.Detail.Length > 0 ? $" ({row.Detail})" : "")}");
            }
            lines.Reverse();
            text = string.Join("\r\n", lines);
        }

        if (OpenClipboard(Handle) == 0) return;
        EmptyClipboard();
        nint memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)((text.Length + 1) * sizeof(char)));
        if (memory != 0)
        {
            var target = new Span<char>(GlobalLock(memory), text.Length + 1);
            text.CopyTo(target);
            target[^1] = '\0';
            GlobalUnlock(memory);
            // The clipboard owns the memory once it has taken it.
            if (SetClipboardData(CF_UNICODETEXT, memory) != 0) _copied = true;
            else GlobalFree(memory);
        }
        CloseClipboard();
        SetTimer(Handle, COPIED_TIMER, COPIED_MS, 0);
        InvalidateRect(Handle, null, 0);
    }
}
