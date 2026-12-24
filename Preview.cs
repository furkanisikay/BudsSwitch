using System.Diagnostics;
using System.Globalization;

namespace BudsSwitch;

/// <summary>
/// Saves pictures of the cards, the panel and the tray icon ("--render"), for the README and for
/// checking the design without the earbuds. The cards are left out of screenshots on purpose, so
/// this is the only way to get a picture of one.
/// </summary>
internal static class Preview
{
    private const uint DARK_DESKTOP = 0xFF1D3557, LIGHT_DESKTOP = 0xFFCFE0F2;
    private const uint DARK_TASKBAR = 0xFF1C1C1C, LIGHT_TASKBAR = 0xFFEEF3F8;
    private const uint SAMPLE_ACCENT = 0xFF4C8DFF;
    private const int SHEET_COLUMNS = 3;
    private static readonly BudsStatus LONG_SAMPLE = new("Ayşe'nin Buds2 Pro kulaklığı ®", 63, 9, false);
    /// <summary>The long status message a real pair sent on 12-10, with the levels and places of the sample.</summary>
    public static readonly BudsStatus SAMPLE = new("Galaxy Buds2 Pro", 95, 24, true,
        BudsProperties.PLACE_IN_EAR, BudsProperties.PLACE_IN_EAR, NoiseControl.Ambient,
        new BudsSettings(Convert.FromHexString("0E045F18010011000003BF12020047014701000003660101001000020000110201000000" + new string('0', 24))));

    /// <summary>
    /// Usage: --render connected|nearby|switched|low|panel|off|tray [light|dark|contrast] [long] [one] [1x] [#RRGGBB] file.png [moment ...]
    /// A moment is the milliseconds since the card appeared; several moments give one picture with
    /// a frame for each. For the panel a moment is the row the pointer is on. "long" takes a long
    /// name and low levels, "one" only the left earbud, "1x" the size of a screen at 100 %, "#RRGGBB" an accent color.
    /// "case" puts the right earbud into the case, "readonly" takes the noise row away, "fitted" gives the fit test a result.
    /// "asking" and "noanswer" are the states of a request for the earbuds, "hot" has the pointer on the nearby card's button.
    /// "history [full] [empty] [copied] [hot]" draws the history window from this PC's log.
    /// "settings" draws the settings window, see <see cref="RenderSettings"/>.
    /// </summary>
    public static int Render(string[] args)
    {
        int fileIndex = Array.FindIndex(args, a => a.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        if (fileIndex < 0) return 1;
        if (args.Contains("tray"))
        {
            RenderTray(args[fileIndex]);
            return 0;
        }

        Look look = args.Contains("light") ? Look.Light : args.Contains("contrast") ? Look.Contrast : Look.Dark;
        uint accent = look == Look.Contrast ? Scene.SystemColor(Native.COLOR_HIGHLIGHT)
            : args.FirstOrDefault(a => a.StartsWith('#')) is string hex ? 0xFF000000 | Convert.ToUInt32(hex[1..], 16) : SAMPLE_ACCENT;
        if (args.Contains("history"))
        {
            // This PC's own log, as the window shows it; a moment is how far it is scrolled.
            float historyScale = args.Contains("1x") ? 1 : 2;
            bool full = args.Contains("full");
            string[] lines = args.Contains("empty") ? [] : Log.ReadLines();
            using var window = new Canvas((int)(HistoryWindow.WIDTH * historyScale), (int)(HistoryWindow.HEIGHT * historyScale), historyScale);
            var view = new HistoryView(full ? HistoryWindow.FullLog(lines) : HistoryWindow.Events(lines), full,
                fileIndex + 1 < args.Length ? float.Parse(args[fileIndex + 1], CultureInfo.InvariantCulture) : 0,
                Copied: args.Contains("copied"), Hot: args.Contains("hot") ? HistoryWindow.COPY : -1);
            HistoryWindow.Draw(window, HistoryWindow.WIDTH, HistoryWindow.HEIGHT, view, look, accent);
            window.SavePng(args[fileIndex]);
            return 0;
        }

        BudsStatus status = args.Contains("long") ? LONG_SAMPLE : SAMPLE;
        // "pods" and "airpods" give AirPods Pro and AirPods as an advertisement describes them: one in an ear, one charging in the open case.
        if (args.Contains("pods") || args.Contains("airpods"))
            status = AirPodsAdvert.Read(Convert.FromHexString((args.Contains("pods") ? "0719010E20" : "0719011320") + "3387A603000400000000000000000000000000000000"))!.Value
                .ToStatus(args.Contains("pods") ? "AirPods Pro" : "AirPods");
        // "channel" gives AirPods Pro 2 as their own channel describes them, where a system opens it: exact
        // levels, one in an ear, one charging in the case, the adaptive mode.
        if (args.Contains("channel"))
        {
            var said = new PodsState();
            foreach (string packet in (string[])["04000400040003" + "0401570201" + "0201400101" + "0801340201", "0400040006000002", "0400040009000D04000000"])
                said.Read(Convert.FromHexString(packet));
            status = said.ToStatus("AirPods Pro", 0x2014);
        }
        string[] moments = args[(fileIndex + 1)..];
        if (moments.Length == 0) moments = [""];
        float scale = args.Contains("1x") ? 1 : moments.Length == 1 ? 2 : 1.25f;
        bool panel = args.Contains("panel") || args.Contains("off");
        CardKind kind = args.Contains("connected") ? CardKind.Connected : args.Contains("low") ? CardKind.LowBattery
            : args.Contains("nearby") ? CardKind.Nearby : CardKind.Switched;
        if (kind == CardKind.LowBattery && !args.Contains("long")) status = status with { BatteryRight = 9 };
        if (args.Contains("one")) status = status with { BatteryRight = null };
        if (args.Contains("case")) status = status with { PlaceRight = BudsProperties.PLACE_IN_OPEN_CASE, Noise = NoiseControl.Off, Settings = status.Settings! with { CaseBattery = 80, ChargingRight = true, ChargingCase = true } };
        if (args.Contains("docked"))
            status = status with
            {
                PlaceLeft = BudsProperties.PLACE_IN_OPEN_CASE, PlaceRight = BudsProperties.PLACE_IN_OPEN_CASE, Noise = NoiseControl.Off,
                Settings = status.Settings! with { CaseBattery = 21, ChargingLeft = true, ChargingRight = true, ChargingCase = true },
            };
        if (args.Contains("english")) Texts.PreviewInEnglish();
        if (args.Contains("readonly")) status = status with { Settings = null };
        if (args.Contains("fitted")) status = status with { Settings = status.Settings! with { Fit = (BudsSettings.FIT_GOOD, BudsSettings.FIT_LOOSE) } };
        if (args.Contains("settings"))
        {
            RenderSettings(args, args.Contains("off") ? null : status, args[fileIndex], moments, look, accent);
            return 0;
        }
        TakeState take = args.Contains("asking") ? TakeState.Asking : args.Contains("noanswer") ? TakeState.NoAnswer
            : args.Contains("take") || kind == CardKind.Nearby ? TakeState.Ready : TakeState.Unavailable;
        // With AirPods the panel has the switch for asking them over; "auto" turns it on.
        PanelRow[] rows = Program.Rows(args.Contains("off") ? null : status, autostart: true, take: take, podsAuto: status.Model != 0 ? args.Contains("auto") : null);

        float unitWidth = panel ? Panel.WIDTH + 2 * Scene.MARGIN : Scene.WidthOf(kind);
        float unitHeight = panel ? Panel.HeightOf(rows) + 2 * Scene.MARGIN : Scene.HeightOf(kind);
        int columns = Math.Min(moments.Length, SHEET_COLUMNS), sheetRows = (moments.Length + columns - 1) / columns;
        int width = (int)(unitWidth * scale), height = (int)(unitHeight * scale);

        using var sheet = new Canvas(width * columns, height * sheetRows, 1);
        sheet.Clear(look == Look.Light ? LIGHT_DESKTOP : DARK_DESKTOP);
        using var frame = new Canvas(width, height, scale);
        // Nothing is known about earbuds that are only near: the nearby card has no levels.
        if (kind == CardKind.Nearby) status = new BudsStatus(status.Name, null, null, null) { Model = status.Model };
        var content = new CardContent(kind, Texts.CardTitle(kind, status), kind == CardKind.Nearby ? Texts.NearbyLine(take) : Texts.CardLine(kind, status),
            status.BatteryLeft, status.BatteryRight, look, accent, take, Hot: kind == CardKind.Nearby && args.Contains("hot"), Model: status.Model);
        var buds = Scene.BudPictures(scale, content);
        for (int i = 0; i < moments.Length; i++)
        {
            float moment = moments[i].Length > 0 ? float.Parse(moments[i], CultureInfo.InvariantCulture) : panel ? -1 : Scene.REST_TIME;
            frame.Clear();
            if (panel)
            {
                Panel.Draw(frame, args.Contains("off") ? null : status, rows, look, accent, (int)moment);
            }
            else
            {
                Scene.DrawStill(frame, content);
                Scene.DrawMoving(frame, content, moment, buds);
            }
            if (moments.Length > 1) frame.Text(moments[i], frame.Font(11, semibold: false), 6, 2, 80, 16, look == Look.Light ? 0xFF000000 : 0xFFFFFFFF);
            sheet.DrawCanvas(frame, i % columns * width, i / columns * height);
        }
        buds.Left.Dispose();
        buds.Right.Dispose();
        sheet.SavePng(args[fileIndex]);
        return 0;
    }

    /// <summary>
    /// The settings window; a moment is the milliseconds since the change that is shown. "page N" opens
    /// a page and "from N" comes to it from another. "sent N [value V]" has just sent the N-th of
    /// <see cref="BudsSetting.ALL"/>; with "taken" the earbuds have just answered it, with "unanswered"
    /// they never did. "noise N" is a mode they just reported, "asked N" one that waits. "finding",
    /// "fitting", "unread" and "awaited" are states of their own; "hot N" and "focus N" mark a control,
    /// and "timed" prints how long a frame takes to draw.
    /// </summary>
    private static void RenderSettings(string[] args, BudsStatus? status, string file, string[] moments, Look look, uint accent)
    {
        int Number(string name, int otherwise) => Array.IndexOf(args, name) is >= 0 and var at ? int.Parse(args[at + 1], CultureInfo.InvariantCulture) : otherwise;
        int page = Number("page", BudsSetting.PAGE_NOISE);
        BudsStatus? from = status, to = status;
        if (status is { Settings: { } known })
        {
            if (args.Contains("unread")) from = to = status with { Settings = null };
            if (args.Contains("awaited")) from = to = status with { Settings = new BudsSettings() };
            if (args.Contains("finding"))
                from = to = status with { PlaceLeft = BudsProperties.PLACE_OUT, PlaceRight = BudsProperties.PLACE_OUT, Noise = NoiseControl.Off, Settings = known with { Finding = true } };
            if (args.Contains("fitting")) from = to = status with { Settings = known with { Fitting = true } };
            if (Number("sent", -1) is >= 0 and var index)
            {
                BudsSetting setting = BudsSetting.ALL[index];
                BudsSettings asked = known;
                foreach (SettingMessage sent in setting.Set(known.Extended!, Number("value", setting.Get(known.Extended!) == 1 ? 0 : 1)))
                    asked = SettingsChannel.Sent(asked, sent.Message, sent.Payload);
                (from, to) = args.Contains("taken") ? (status with { Settings = asked }, status with { Settings = asked with { Confirmed = asked.Extended, Pending = [] } })
                    : args.Contains("unanswered") ? (status with { Settings = asked }, status with { Settings = SettingsChannel.Expired(asked) })
                    : (status, status with { Settings = asked });
            }
            if (Number("noise", -1) is >= 0 and var mode) to = status with { Noise = (NoiseControl)mode };
            if (Number("asked", -1) is >= 0 and var wanted)
                to = status with { Settings = SettingsChannel.Sent(known, BudsSetting.SET_NOISE, [SettingsChannel.NoiseValue((NoiseControl)wanted)]) };
        }

        float scale = args.Contains("1x") || moments.Length > 1 ? 1 : 2;
        int columns = Math.Min(moments.Length, 2), width = (int)(SettingsWindow.WIDTH * scale), height = (int)(SettingsWindow.HEIGHT * scale);
        using var sheet = new Canvas(width * columns, height * ((moments.Length + columns - 1) / columns), 1);
        using var frame = new Canvas(width, height, scale);
        for (int i = 0; i < moments.Length; i++)
        {
            float moment = moments[i].Length > 0 ? float.Parse(moments[i], CultureInfo.InvariantCulture) : Scene.REST_TIME;
            long start = Stopwatch.GetTimestamp();
            SettingsWindow.Draw(frame, new SettingsView(from, Number("from", page)), new SettingsView(to, page), moment, moment == Scene.REST_TIME ? 0 : moment,
                Number("hot", -1), Number("focus", -1), look, accent);
            if (args.Contains("timed")) Console.WriteLine($"frame at {moments[i]}: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
            if (moments.Length > 1) frame.Text(moments[i], frame.Font(11, semibold: false), 6, 2, 80, 16, look == Look.Light ? 0xFF000000 : 0xFFFFFFFF);
            sheet.DrawCanvas(frame, i % columns * width, i / columns * height);
        }
        sheet.SavePng(file);
    }

    /// <summary>Every tray icon state at the three common sizes, on a dark and a light taskbar.</summary>
    private static void RenderTray(string file)
    {
        int[] sizes = [16, 24, 32];
        (bool Connected, bool Here, bool Low, bool Charging)[] states =
            [(false, false, false, false), (true, false, false, false), (true, true, false, false), (true, true, true, false), (true, false, true, true)];
        const int CELL = 48;
        using var sheet = new Canvas(CELL * states.Length * sizes.Length, CELL * 2, 1);
        for (int row = 0; row < 2; row++)
        {
            sheet.FillRect(0, row * CELL, sheet.Width, CELL, row == 0 ? DARK_TASKBAR : LIGHT_TASKBAR);
            for (int i = 0; i < sizes.Length * states.Length; i++)
            {
                int size = sizes[i / states.Length];
                var (connected, here, low, charging) = states[i % states.Length];
                using var icon = new Canvas(size, size, 1);
                Scene.DrawTrayIcon(icon, size, connected, here, low, lightTaskbar: row == 1, charging);
                sheet.DrawCanvas(icon, i * CELL + (CELL - size) / 2, row * CELL + (CELL - size) / 2);
            }
        }
        sheet.SavePng(file);
    }
}
