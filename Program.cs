using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// Entry point and the app's one window, which is never shown: it owns the tray icon and receives
/// Bluetooth notifications. Other modes: "--selftest" checks the frame parser and the drawing math,
/// "--demo connected|switched|low|panel|off [light|dark|contrast] [excluded] [still] [update|dismiss|again [ms]]"
/// shows a card or the panel with sample values, optionally with something happening to a card
/// after a while, "--demo history" opens the history window on this PC's log, "--render" saves a
/// picture of one (see <see cref="Preview.Render"/>) and "--listen [seconds]" is <see cref="BudsWatcher.Listen"/>.
/// </summary>
internal static unsafe class Program
{
    public const string APP_NAME = "BudsSwitch";

    private const string WINDOW_CLASS = "BudsSwitchApp";
    private const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string SETTINGS_KEY = @"Software\BudsSwitch";
    private const string ASKED_AUTOSTART_VALUE = "AskedAutostart";
    private const string BLUETOOTH_SETTINGS = "ms-settings:bluetooth";
    // Shared with the earlier BudsWatch script: only one program may hold the earbuds' channel.
    private const string MUTEX_NAME = @"Local\BudsWatch";
    private const uint MSG_TRAY = WM_APP + 20, MSG_FIRST_RUN = WM_APP + 21, MSG_SEND_SETTING = WM_APP + 22;
    private const nuint DEMO_TIMER = 30, DEMO_ACTION_TIMER = 31;
    private const uint DEMO_MS = 7000, DEMO_ACTION_MS = 1800, DEMO_ANSWER_MS = 500, DEMO_SILENCE_MS = 3000;
    private const int LISTEN_SECONDS = 20;
    // A right click reaches the tray icon as "button up" and then "context menu"; the menu key sends only the second.
    private const long SAME_CLICK_MS = 1000;
    // A menu item's number: the row's action and 1, then the value picked, then the row's id.
    private const int MENU_CHOICE_SHIFT = 4, MENU_ID_SHIFT = 8, MENU_PART_MASK = 15;
    // "Settings" in Segoe Fluent Icons.
    private const string EARBUD_SETTINGS_GLYPH = "";
    /// <summary>The long status message this PC's pair sent on 12-10, with the levels and places of the sample.</summary>
    public static readonly BudsStatus SAMPLE = new("Galaxy Buds2 Pro", 95, 24, true,
        BudsProperties.PLACE_IN_EAR, BudsProperties.PLACE_IN_EAR, NoiseControl.Ambient,
        new BudsSettings(Convert.FromHexString("0E045F18010011000003BF12020047014701000003660101001000020000110201000000" + new string('0', 24))));

    private static nint _window;
    private static uint _taskbarCreated;
    private static Card? _card;
    private static Panel? _panel;
    private static HistoryWindow? _history;
    private static SettingsWindow? _settings;
    private static Tray? _tray;
    private static BudsWatcher? _watcher;
    private static bool _menuOpen;
    private static string? _demoAction;
    private static Action? _demoAnswer;
    private static CardKind _demoKind;
    private static long _rightClickAt = long.MinValue / 2, _menuClosedAt = long.MinValue / 2;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run();
        if (args.Contains("--render")) return Preview.Render(args);
        if (args.Contains("--listen")) return BudsWatcher.Listen(int.TryParse(args[^1], out int seconds) ? Math.Clamp(seconds, 1, 60) : LISTEN_SECONDS);
        // "--setting <message> <payload in hex>" has the running app send the earbuds one settings message, as its panel does.
        if (args.Length == 3 && args[0] == "--setting" && byte.TryParse(args[1], out byte message) && Convert.FromHexString(args[2]) is { Length: <= sizeof(long) } payload)
        {
            long packed = 0;
            for (int i = 0; i < payload.Length; i++) packed |= (long)payload[i] << (8 * i);
            return PostMessageW(FindWindowW(WINDOW_CLASS, null), MSG_SEND_SETTING, (nint)(message | (payload.Length << 8)), (nint)packed) != 0 ? 0 : 1;
        }

        RegisterWindowClass(WINDOW_CLASS);
        RegisterWindowClass(Card.WINDOW_CLASS);
        RegisterWindowClass(Panel.WINDOW_CLASS);
        RegisterWindowClass(HistoryWindow.WINDOW_CLASS);
        RegisterWindowClass(SettingsWindow.WINDOW_CLASS);
        if (args.Contains("--demo")) return RunDemo(args);

        using var mutex = new Mutex(false, MUTEX_NAME);
        try
        {
            if (!mutex.WaitOne(0)) return 0;
        }
        catch (AbandonedMutexException)
        {
            // The previous holder crashed; the mutex is ours now.
        }

        Log.Write($"started, version {typeof(Program).Assembly.GetName().Version}, pid {Environment.ProcessId}");
        // Asks Windows to start the app again should it ever crash or hang; Windows does so only
        // for a program that had been running for a minute, which also rules out a restart loop.
        int restart = RegisterApplicationRestart(null, RESTART_NO_PATCH | RESTART_NO_REBOOT);
        if (restart != 0) Log.Write($"restart after a crash not registered, result 0x{restart:X8}");

        _window = CreateWindowExW(0, WINDOW_CLASS, APP_NAME, WS_POPUP, 0, 0, 0, 0, 0, 0, GetModuleHandleW(null), 0);
        if (_window == 0)
        {
            Log.Write($"ERROR: no window, error {Marshal.GetLastPInvokeError()}");
            return 1;
        }
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        _card = new Card();
        _panel = new Panel();
        _panel.Chosen += Do;
        _watcher = new BudsWatcher(_window);
        _tray = new Tray(_window, MSG_TRAY);
        _tray.Add(null);
        _watcher.StatusChanged += () =>
        {
            _tray.Update(_watcher.Status);
            _panel.Refresh(_watcher.Status, Rows());
            _settings?.Refresh(_watcher.Status);
        };
        _watcher.Notify += _card.Notify;
        _watcher.Start();
        // Asked after the watcher is running, so an unanswered question never delays auto switch.
        PostMessageW(_window, MSG_FIRST_RUN, 0, 0);

        RunMessageLoop();
        _watcher.Stop();
        _tray.Dispose();
        return 0;
    }

    /// <summary>Handles the messages that are waiting, without blocking.</summary>
    /// <returns>False when the app is quitting.</returns>
    public static bool PumpMessages()
    {
        MSG message;
        while (PeekMessageW(&message, 0, 0, 0, PM_REMOVE) != 0)
        {
            if (message.Message == WM_QUIT)
            {
                PostQuitMessage((int)message.WParam);
                return false;
            }
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
        return true;
    }

    private static void RunMessageLoop()
    {
        MSG message;
        while (GetMessageW(&message, 0, 0, 0) > 0)
        {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }

    private static int RunDemo(string[] args)
    {
        Look? look = args.Contains("light") ? Look.Light : args.Contains("dark") ? Look.Dark : args.Contains("contrast") ? Look.Contrast : null;
        if (args.Contains("history"))
        {
            // The real window on this PC's own log, until it is closed.
            OpenHistory();
            _history!.Closed += () => PostQuitMessage(0);
            RunMessageLoop();
            return 0;
        }
        if (args.Contains("settings"))
        {
            // The real window on the sample earbuds; nothing is sent anywhere. They answer after a moment, or never with "unanswered".
            BudsStatus status = SAMPLE;
            _settings = new SettingsWindow(status);
            _settings.Closed += () => PostQuitMessage(0);
            _settings.Chosen += (action, choice, id) =>
            {
                BudsSettings known = status.Settings!;
                SettingMessage[] sent = action switch
                {
                    PanelAction.Noise => [new(BudsSetting.SET_NOISE, [SettingsChannel.NoiseValue((NoiseControl)choice)])],
                    PanelAction.Setting => MessagesFor(BudsSetting.ALL[id], known.Extended!, choice),
                    PanelAction.Find => [new(known.Finding ? SettingsChannel.MSG_FIND_STOP : SettingsChannel.MSG_FIND_START, [])],
                    _ => [new(SettingsChannel.MSG_FIT_TEST, [(byte)(known.Fitting ? 0 : 1)])],
                };
                foreach (SettingMessage message in sent) known = SettingsChannel.Sent(known, message.Message, message.Payload);
                _settings.Refresh(status = status with { Settings = known });
                bool silent = args.Contains("unanswered");
                _demoAnswer = () => _settings?.Refresh(status = silent ? status with { Settings = SettingsChannel.Expired(known) } : status with
                {
                    Noise = action == PanelAction.Noise ? (NoiseControl)choice : status.Noise,
                    Settings = known with
                    {
                        Confirmed = known.Extended, Pending = [], Fitting = false, Fit = known.Fitting ? (BudsSettings.FIT_GOOD, BudsSettings.FIT_LOOSE) : known.Fit,
                    },
                });
                SetTimer(_settings.Handle, DEMO_ACTION_TIMER, silent ? DEMO_SILENCE_MS : DEMO_ANSWER_MS, 0);
            };
            _settings.Show();
            RunMessageLoop();
            return 0;
        }
        if (args.Contains("panel") || args.Contains("off"))
        {
            // The demo panel opens in the corner where the tray is; its switches only flip themselves.
            _panel = new Panel(look);
            BudsStatus? status = args.Contains("off") ? null : SAMPLE;
            PanelRow[] rows = Rows(status, autostart: true);
            _panel.Chosen += (action, choice, id) =>
            {
                if (Array.FindIndex(rows, row => row.Action == action) is >= 0 and var index)
                {
                    if (rows[index].On is bool on) rows[index] = rows[index] with { On = !on };
                    if (rows[index].Choices is not null) rows[index] = rows[index] with { Selected = choice };
                }
                _panel.Refresh(status, rows);
            };
            SetTimer(_panel.Handle, DEMO_TIMER, DEMO_MS, 0);
            RECT work;
            SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
            _panel.Open(status, rows, new POINT { X = work.Right, Y = work.Bottom });
            RunMessageLoop();
            return 0;
        }

        _card = new Card(excludeFromCapture: args.Contains("excluded"), lookOverride: look, noMotion: args.Contains("still"));
        SetTimer(_card.Handle, DEMO_TIMER, DEMO_MS, 0);
        _demoAction = args.FirstOrDefault(a => a is "update" or "dismiss" or "again");
        if (_demoAction is not null)
            SetTimer(_card.Handle, DEMO_ACTION_TIMER, uint.TryParse(args[^1], out uint delay) ? delay : DEMO_ACTION_MS, 0);
        _demoKind = args.Contains("connected") ? CardKind.Connected : args.Contains("low") ? CardKind.LowBattery : CardKind.Switched;
        _card.Show(_demoKind, _demoKind == CardKind.LowBattery ? SAMPLE with { BatteryRight = 9 } : SAMPLE);
        RunMessageLoop();
        return 0;
    }

    private static void RegisterWindowClass(string name)
    {
        fixed (char* className = name)
        {
            var windowClass = new WNDCLASSEXW
            {
                Size = (uint)sizeof(WNDCLASSEXW), WndProc = &WindowProc, Instance = GetModuleHandleW(null), ClassName = className,
                // Without a cursor of its own a window shows whatever shape the pointer had when it came in.
                Cursor = LoadCursorW(0, IDC_ARROW),
                // The exe's own icon, for the one window that has a title bar and a taskbar button.
                Icon = LoadIconW(GetModuleHandleW(null), IDI_APPLICATION),
            };
            if (RegisterClassExW(&windowClass) == 0)
                throw new InvalidOperationException($"could not register {name}, error {Marshal.GetLastPInvokeError()}");
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProc(nint window, uint message, nint wParam, nint lParam)
    {
        // An exception must not leave this function: it would end the process.
        try
        {
            if (message == WM_TIMER && (nuint)wParam == DEMO_TIMER)
            {
                PostQuitMessage(0);
                return 0;
            }
            if (_card is not null && window == _card.Handle)
            {
                if (message == WM_TIMER && (nuint)wParam == DEMO_ACTION_TIMER)
                {
                    KillTimer(window, DEMO_ACTION_TIMER);
                    if (_demoAction == "update") _card.Notify(BudsEvent.SwitchedToThisPc, SAMPLE);
                    else if (_demoAction == "dismiss") _card.Dismiss();
                    else _card.Show(_demoKind, SAMPLE);
                    return 0;
                }
                return _card.WindowProc(message, wParam, lParam);
            }
            if (_panel is not null && window == _panel.Handle) return _panel.WindowProc(message, wParam, lParam);
            if (_history is not null && window == _history.Handle) return _history.WindowProc(message, wParam, lParam);
            if (_settings is not null && window == _settings.Handle)
            {
                if (message == WM_TIMER && (nuint)wParam == DEMO_ACTION_TIMER)
                {
                    KillTimer(window, DEMO_ACTION_TIMER);
                    _demoAnswer?.Invoke();
                    return 0;
                }
                return _settings.WindowProc(message, wParam, lParam);
            }
            if (window == _window && _watcher is not null) return HandleAppMessage(message, wParam, lParam);
        }
        catch (Exception ex)
        {
            Log.Write($"ERROR (window): {ex}");
        }
        return DefWindowProcW(window, message, wParam, lParam);
    }

    private static nint HandleAppMessage(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_DEVICECHANGE:
                _watcher!.OnDeviceChange((uint)wParam, lParam);
                return 1;

            case BudsWatcher.MSG_OPENED or BudsWatcher.MSG_STATUS or BudsWatcher.MSG_CLOSED or BudsWatcher.MSG_SETTINGS:
                _watcher!.OnSessionMessage(message, (int)wParam, lParam);
                return 0;

            case WM_TIMER:
                _watcher!.OnTimer((nuint)wParam);
                return 0;

            // A connection made while the PC slept or woke may have been missed.
            case WM_POWERBROADCAST when (uint)wParam == PBT_APMRESUMEAUTOMATIC:
                _watcher!.ResyncSoon();
                return 1;

            // The taskbar may have changed between light and dark.
            case WM_SETTINGCHANGE when lParam != 0 && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet":
                _tray!.Update(_watcher!.Status);
                return 0;

            case MSG_TRAY:
                switch ((uint)(lParam & 0xFFFF))
                {
                    case NIN_SELECT:
                        TogglePanel();
                        break;
                    case WM_RBUTTONUP:
                        _rightClickAt = Environment.TickCount64;
                        break;
                    case WM_CONTEXTMENU when Environment.TickCount64 - _rightClickAt < SAME_CLICK_MS:
                        TogglePanel();
                        break;
                    // Whoever reaches the icon with the keyboard gets Windows' own menu: a screen
                    // reader can read that one, and cannot read a panel this app draws itself.
                    case NIN_KEYSELECT or WM_CONTEXTMENU:
                        ShowMenu();
                        break;
                }
                return 0;

            case MSG_FIRST_RUN:
                AskAutostartOnFirstRun();
                return 0;

            case MSG_SEND_SETTING:
                long bytes = lParam;
                _watcher!.SendSetting((byte)wParam, new ReadOnlySpan<byte>(&bytes, (int)(wParam >> 8) & 0xF));
                return 0;
        }

        if (message == _taskbarCreated)
        {
            _tray!.Add(_watcher!.Status);
            return 0;
        }
        return DefWindowProcW(_window, message, wParam, lParam);
    }

    private static void TogglePanel()
    {
        if (_panel!.IsOpen)
        {
            _panel.Close();
            return;
        }
        if (_panel.JustClosed) return;

        int screenReader = 0;
        SystemParametersInfoW(SPI_GETSCREENREADER, 0, &screenReader, 0);
        if (screenReader != 0)
        {
            ShowMenu();
            return;
        }
        // Opening the panel is also the way to make the app look again, should an event ever be missed.
        _watcher!.Resync();
        Log.Write("panel opened");
        _panel.Open(_watcher.Status, Rows(), _tray!.Anchor());
    }

    /// <summary>The panel's rows in their current state.</summary>
    private static PanelRow[] Rows() => Rows(_watcher?.Status, IsAutostartEnabled());

    /// <summary>What a click on a setting's row sends: a switch turns over, a list takes the value picked.</summary>
    private static SettingMessage[] MessagesFor(BudsSetting setting, byte[] extended, int choice) =>
        setting.Set(extended, setting.Values is not null ? choice : setting.Get(extended) == 1 ? 0 : 1);

    /// <summary>
    /// The keyboard menu's items for the earbuds' settings: the pages, one page's settings, or one
    /// setting's values. A screen reader reads the menu; it cannot read the window this app draws.
    /// </summary>
    private static PanelRow[] PageRows(BudsStatus status, int page)
    {
        BudsSettings known = status.Settings!;
        byte[] extended = known.Extended!;
        if (page >= BudsSetting.FIRST_VALUES_PAGE)
        {
            int listed = page - BudsSetting.FIRST_VALUES_PAGE, current = BudsSetting.ALL[listed].Get(extended);
            return [.. BudsSetting.ALL[listed].Values!(extended).Select((value, i) => new PanelRow(PanelAction.Setting, "", value.ToString(), Id: listed, Selected: i, Checked: i == current))];
        }
        if (page == BudsSetting.PAGE_EARBUDS)
            return [.. Enumerable.Range(BudsSetting.PAGE_NOISE, SettingsWindow.PAGE_COUNT).Select(at => new PanelRow(PanelAction.OpenPage, "", Texts.PageTitle(at), Id: at))];

        var rows = new List<PanelRow>();
        for (int i = 0; i < BudsSetting.ALL.Length; i++)
        {
            BudsSetting setting = BudsSetting.ALL[i];
            if (setting.Page != page) continue;
            bool usable = setting.Usable?.Invoke(extended) ?? true;
            int current = setting.Get(extended);
            Words[]? values = setting.Values?.Invoke(extended);
            rows.Add(values is null
                ? new(PanelAction.Setting, "", setting.Label.ToString(), On: current == 1, StartsGroup: setting.StartsGroup, Id: i, Enabled: usable)
                : new(PanelAction.OpenPage, "", setting.Label.ToString(), StartsGroup: setting.StartsGroup, Id: BudsSetting.FIRST_VALUES_PAGE + i,
                    Value: current >= 0 && current < values.Length ? values[current].ToString() : null, Enabled: usable));
        }
        if (page != BudsSetting.PAGE_MORE) return [.. rows];

        bool worn = !BudsWatcher.MayRing(status), both = status is { PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_EAR };
        return
        [
            .. rows,
            // The search sound is loud and never goes into an ear; one that is playing can always be stopped.
            new(PanelAction.Find, "", known.Finding ? Texts.StopSound : Texts.FindEarbuds, StartsGroup: true,
                Value: worn && !known.Finding ? Texts.NotWhileWorn : null, Enabled: known.Finding || !worn),
            // The test plays its sound into both ears.
            new(PanelAction.FitTest, "", Texts.FitTest,
                Value: known.Fitting ? Texts.Measuring : !both ? Texts.WearBoth : known.Fit is { } fit ? Texts.Fit(fit) : null, Enabled: both || known.Fitting),
        ];
    }

    /// <summary>The panel's rows, which are also the keyboard menu's items; for another page, that menu's items alone.</summary>
    /// <param name="page">0, a <see cref="BudsSetting"/> PAGE value, or the page of one setting's values.</param>
    internal static PanelRow[] Rows(BudsStatus? status, bool autostart, int page = BudsSetting.PAGE_MAIN) => page != BudsSetting.PAGE_MAIN ? PageRows(status!, page) :
    [
        // Offered only while the earbuds take the request. It belongs to them, so the app's own rows start a new group.
        .. status is { Settings: not null }
            ? (PanelRow[])[new(PanelAction.Noise, "", Texts.NoiseTitle, Choices: Texts.NoiseNames, Selected: (int?)status.Noise ?? -1)] : [],
        .. BudsSetting.Knows(status?.Settings?.Extended)
            ? (PanelRow[])[new(PanelAction.OpenPage, EARBUD_SETTINGS_GLYPH, Texts.EarbudSettings, Id: BudsSetting.PAGE_EARBUDS)] : [],
        new(PanelAction.History, "", Texts.History, StartsGroup: status is { Settings: not null }),
        new(PanelAction.BluetoothSettings, "", Texts.BluetoothSettings, OpensElsewhere: true),
        new(PanelAction.Autostart, "", Texts.StartWithWindows, autostart, StartsGroup: true),
        new(PanelAction.Language, "", Texts.Language, Choices: Texts.LanguageNames, Selected: Texts.Turkish ? 0 : 1),
        new(PanelAction.Exit, "", Texts.Exit, StartsGroup: true),
    ];

    private static void ShowMenu()
    {
        // The Enter key arrives twice; the second one must not open the menu again.
        if (_menuOpen || Environment.TickCount64 - _menuClosedAt < SAME_CLICK_MS / 2) return;
        _menuOpen = true;
        _watcher!.Resync();
        Log.Write("menu opened");
        nint menu = CreatePopupMenu();
        AppendMenuW(menu, MF_STRING | MF_GRAYED, 0, Texts.MenuHeader(_watcher.Status));
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        AppendRows(menu, Rows(_watcher.Status, IsAutostartEnabled()), _watcher.Status);

        POINT anchor = _tray!.Anchor();
        // Without this the menu does not close when the user clicks elsewhere.
        SetForegroundWindow(_window);
        int choice = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_RIGHTALIGN | TPM_BOTTOMALIGN, anchor.X, anchor.Y, _window, 0);
        PostMessageW(_window, WM_NULL, 0, 0);
        DestroyMenu(menu);
        _menuOpen = false;
        _menuClosedAt = Environment.TickCount64;
        if (choice > 0) Do((PanelAction)((choice & MENU_PART_MASK) - 1), (choice >> MENU_CHOICE_SHIFT) & MENU_PART_MASK, choice >> MENU_ID_SHIFT);
    }

    /// <summary>Adds a page's rows to a menu. A row that opens a page becomes a submenu with that page's rows.</summary>
    private static void AppendRows(nint menu, PanelRow[] rows, BudsStatus? status)
    {
        for (int at = 0; at < rows.Length; at++)
        {
            PanelRow row = rows[at];
            if (row.StartsGroup && at > 0) AppendMenuW(menu, MF_SEPARATOR, 0, null);
            string label = row.Value is null ? row.Label : $"{row.Label}: {row.Value}";
            uint state = (row.On == true || row.Checked == true ? MF_CHECKED : 0) | (row.Enabled ? 0 : MF_GRAYED);
            if (row.Choices is { } choices)
            {
                // One item per value; the current one is checked and does nothing when picked again.
                for (int i = 0; i < choices.Length; i++)
                    AppendMenuW(menu, MF_STRING | (i == row.Selected ? MF_CHECKED : 0),
                        i == row.Selected ? 0 : MenuItem(row.Action, i, 0), row.ChoicesOnly ? $"{row.Label}: {choices[i]}" : choices[i]);
            }
            else if (row.Action == PanelAction.OpenPage && row.Enabled)
            {
                nint page = CreatePopupMenu();
                AppendRows(page, Rows(status, autostart: false, row.Id), status);
                AppendMenuW(menu, MF_POPUP, (nuint)page, label);
            }
            else AppendMenuW(menu, MF_STRING | state, row.Checked == true ? 0 : MenuItem(row.Action, row.Checked is null ? 0 : row.Selected, row.Id), label);
        }
    }

    private static nuint MenuItem(PanelAction action, int choice, int id) => (nuint)(((int)action + 1) | (choice << MENU_CHOICE_SHIFT) | (id << MENU_ID_SHIFT));

    /// <param name="choice">The value picked on a row of choices or of a list's values; 0 on any other row.</param>
    /// <param name="id">The row's <see cref="PanelRow.Id"/>.</param>
    private static void Do(PanelAction action, int choice, int id)
    {
        BudsSettings? known = _watcher!.Status?.Settings;
        switch (action)
        {
            case PanelAction.Noise:
                // The row shows the new mode once the earbuds report it, not before.
                _watcher.SendSetting(BudsSetting.SET_NOISE, [SettingsChannel.NoiseValue((NoiseControl)choice)]);
                return;
            case PanelAction.OpenPage:
                OpenSettings();
                return;
            case PanelAction.Setting when known is { Extended: { } extended } && BudsSetting.Knows(extended):
                foreach (SettingMessage message in MessagesFor(BudsSetting.ALL[id], extended, choice)) _watcher.SendSetting(message.Message, message.Payload);
                break;
            case PanelAction.Find when known is not null:
                _watcher.SendSetting(known.Finding ? SettingsChannel.MSG_FIND_STOP : SettingsChannel.MSG_FIND_START, []);
                break;
            case PanelAction.FitTest when known is not null:
                _watcher.SendSetting(SettingsChannel.MSG_FIT_TEST, [(byte)(known.Fitting ? 0 : 1)]);
                break;
            case PanelAction.History:
                Log.Write("history opened");
                OpenHistory();
                break;
            case PanelAction.BluetoothSettings:
                ShellExecuteW(0, "open", BLUETOOTH_SETTINGS, null, null, SW_SHOWNORMAL);
                break;
            case PanelAction.Autostart:
                SetAutostart(!IsAutostartEnabled());
                break;
            case PanelAction.Language:
                Texts.Turkish = choice == 0;
                _tray!.Update(_watcher!.Status);
                _history?.Refresh();
                _settings?.Redraw();
                break;
            case PanelAction.Exit:
                PostQuitMessage(0);
                break;
        }
        _panel!.Refresh(_watcher.Status, Rows());
    }

    private static void OpenSettings()
    {
        Log.Write("settings opened");
        if (_settings is null)
        {
            _settings = new SettingsWindow(_watcher?.Status);
            _settings.Chosen += Do;
            _settings.Closed += () =>
            {
                _settings = null;
                // Nobody would see that the search sound is still playing, or where to stop it.
                if (_watcher?.Status?.Settings is { Finding: true }) _watcher.SendSetting(SettingsChannel.MSG_FIND_STOP, []);
                // GalaxyBudsClient ends a fit test that is left before its result.
                if (_watcher?.Status?.Settings is { Fitting: true }) _watcher.SendSetting(SettingsChannel.MSG_FIT_TEST, [0]);
            };
        }
        _settings.Show();
    }

    private static void OpenHistory()
    {
        if (_history is null)
        {
            _history = new HistoryWindow();
            _history.Closed += () => _history = null;
        }
        _history.Show();
    }

    private static void AskAutostartOnFirstRun()
    {
        using RegistryKey settings = Registry.CurrentUser.CreateSubKey(SETTINGS_KEY);
        if (settings.GetValue(ASKED_AUTOSTART_VALUE) is not null) return;
        if (MessageBoxW(0, Texts.FirstRunQuestion, APP_NAME, MB_YESNO | MB_ICONQUESTION | MB_SETFOREGROUND) == IDYES)
            SetAutostart(true);
        // Only once answered: an app that is closed with the question still open asks again next time.
        settings.SetValue(ASKED_AUTOSTART_VALUE, 1);
    }

    private static bool IsAutostartEnabled()
    {
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RUN_KEY);
        return run?.GetValue(APP_NAME) is string command
            && command.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase);
    }

    private static void SetAutostart(bool enabled)
    {
        using RegistryKey run = Registry.CurrentUser.CreateSubKey(RUN_KEY);
        if (enabled) run.SetValue(APP_NAME, $"\"{Environment.ProcessPath}\"");
        else run.DeleteValue(APP_NAME, throwOnMissingValue: false);
    }
}
