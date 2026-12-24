using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// "--hostcheck folder [real]", a development tool like the self-test: opens the app's real windows
/// with sample earbuds, clicks and types the way a user would, and checks what they do. It proves the
/// layer between the windows and Avalonia (Native.Avalonia.cs), which the self-test and the picture
/// renderer never reach. Without "real" nothing appears on a screen: the windows are drawn into
/// memory and saved as pictures in the folder. With "real" they appear for a moment and the
/// pictures are left out. Only a Debug build has it. Nothing here touches Bluetooth.
/// </summary>
internal static unsafe partial class Program
{
    private const int SETTLE_MS = 700, STEP_MS = 120;

    private static int HostCheck(string[] args)
    {
        string folder = args[Array.IndexOf(args, "--hostcheck") + 1];
        bool real = args.Contains("real");
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Log.CHECK_FOLDER_VARIABLE)))
        {
            Console.WriteLine($"hostcheck: set {Log.CHECK_FOLDER_VARIABLE} to a folder for this run's log; it must not write into the log of the app in use");
            return 1;
        }
        // With "bluetooth" the watcher asks the system's Bluetooth service to connect the earbuds and writes
        // to them. That is meant for checks/fake-bluez.py on a bus of its own, never for someone's real earbuds.
        // With "fake" as well, the stand-in is inside this program (FakeEarbuds.cs) and no system's Bluetooth is asked at all.
        // With "pods" the stand-in is a pair of AirPods and the air around them (FakePods.cs).
        // With "l2cap" alone, on Linux: asks the kernel for the kind of channel AirPods have, to an address
        // nobody has, and tells the kernel's answer. Meant for a machine without a radio: there the answer
        // shows whether the kernel knows the call (no route to the device) or not (no such address family).
        if (args.Contains("l2cap"))
        {
            if (!OperatingSystem.IsLinux()) return 1;
            IBluetoothChannel? channel = new Bluez().OpenL2cap(FakePods.PODS, Aap.PSM, out int answer);
            channel?.Close();
            Console.WriteLine($"l2cap: the kernel's answer to opening channel {Aap.PSM:X4}: {(channel is null ? $"error {answer}" : "open")}");
            return 0;
        }
        // With "media" alone, on Linux: watches the media players of the session bus while checks/fake-player.py
        // plays, pauses, plays and leaves without a word. Meant for a private bus.
        if (args.Contains("media"))
        {
            var told = new List<bool>();
            using Mpris? players = Mpris.Start(playing =>
            {
                lock (told) told.Add(playing);
            });
            for (long until = Environment.TickCount64 + 15_000; players is not null && Environment.TickCount64 < until; Thread.Sleep(50))
                lock (told)
                    if (told.Count >= 4) break;
            bool asExpected;
            lock (told)
            {
                Console.WriteLine($"media: told {string.Join(", ", told.Select(playing => playing ? "plays" : "silent"))}");
                asExpected = told.SequenceEqual([true, false, true, false]);
            }
            Console.WriteLine($"{(asExpected ? "ok  " : "FAIL")} Mpris_PlayerPlaysPausesPlaysAndVanishes_IsToldEachTime");
            return asExpected ? 0 : 1;
        }
        FakePods? pods = args.Contains("pods") ? new FakePods() : null;
        if (pods is not null)
        {
            CheckBluetooth = pods;
            PodsEar.CheckListen = pods.Play;
        }
        if (args.Contains("bluetooth") && args.Contains("fake")) CheckBluetooth = new FakeEarbuds();
        else if (args.Contains("bluetooth") && (Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS") is not { Length: > 0 } bus
            || bus.Contains("system_bus_socket", StringComparison.Ordinal) || !OperatingSystem.IsLinux()))
        {
            Console.WriteLine("hostcheck: \"bluetooth\" runs only on Linux with DBUS_SYSTEM_BUS_ADDRESS pointing at a private bus that checks/fake-bluez.py answers on; \"bluetooth fake\" runs anywhere");
            return 1;
        }
        Directory.CreateDirectory(folder);
        Headless = !real;
        int failures = 0;

        RegisterWindowClass(WINDOW_CLASS);
        RegisterWindowClass(Card.WINDOW_CLASS);
        RegisterWindowClass(Panel.WINDOW_CLASS);
        RegisterWindowClass(HistoryWindow.WINDOW_CLASS);
        RegisterWindowClass(SettingsWindow.WINDOW_CLASS);
        _window = CreateWindowExW(0, WINDOW_CLASS, APP_NAME, WS_POPUP, 0, 0, 0, 0, 0, 0, 0, 0);
        _watcher = new BudsWatcher(_window);
        _card = new Card();
        _panel = new Panel();

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                Script();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL the script stopped: {ex}");
                failures++;
            }
            PostQuitMessage(0);
        });
        RunMessageLoop();
        Console.WriteLine(failures == 0 ? "hostcheck: all checks passed" : $"hostcheck: {failures} FAILED");
        return failures;

        void Check(string name, bool ok)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}");
            if (!ok) failures++;
        }

        // The windows' own loops wait the same way, so everything they started gets to run.
        void Wait(int milliseconds)
        {
            for (long until = Environment.TickCount64 + milliseconds; Environment.TickCount64 < until;) DwmFlush();
        }

        void Shot(Window? window, string name)
        {
            if (real || window is null) return;
            using var frame = window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        // A point of a window in the windows' own units (96 DPI), as Avalonia wants it.
        Point At(HostWindow window, float x, float y) => new(x * (GetDpiForSystem() / 96f) / window.Scale, y * (GetDpiForSystem() / 96f) / window.Scale);

        void Click(Window window, Point point)
        {
            if (real) return;
            window.MouseMove(point, RawInputModifiers.None);
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        }

        void Key(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            if (real) return;
            window.KeyPressQwerty(ToPhysical(key), modifiers);
            // The key may have closed the window.
            if (window.IsVisible) window.KeyReleaseQwerty(ToPhysical(key), modifiers);
        }

        void Script()
        {
            BudsStatus sample = Preview.SAMPLE;
            float scale = GetDpiForSystem() / 96f;
            RECT work;
            SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
            Console.WriteLine($"scale {scale}, work area {work.Left},{work.Top} {work.Right - work.Left}x{work.Bottom - work.Top}, look {Palette.CurrentLook()}, accent {Palette.Accent(Palette.CurrentLook()):X8}");

            // ---- the card ----
            HostWindow card = WindowOf(_card!.Handle)!;
            _card.Show(CardKind.Connected, sample);
            Check("Card_Shown_IsVisible", card.IsVisible);
            Check("Card_Shown_HasTheCardsSize", card.PixelSize == ((int)MathF.Ceiling(Scene.WidthOf(CardKind.Connected) * scale), (int)MathF.Ceiling(Scene.HeightOf(CardKind.Connected) * scale)));
            if (!real) Check("Card_Shown_SitsAtTheBottomCenter", Math.Abs(card.Position.X + card.PixelSize.Width / 2 - (work.Left + work.Right) / 2) <= 1 && card.Position.Y + card.PixelSize.Height > work.Bottom - 2 * Scene.MARGIN * scale);
            // On a real screen the window manager has the last word (WSLg's gives every new window the focus), so this is told, not judged.
            if (real) Console.WriteLine($"card takes the focus on this desktop: {card.IsActive}");
            else Check("Card_Shown_DoesNotTakeFocus", !card.IsActive);
            Console.WriteLine($"card: backend {card.PlatformImpl?.GetType().Name}, transparency {card.ActualTransparencyLevel}, position {card.Position}, topmost {card.Topmost}");
            Shot(card, "card-connected");

            int accepted = 0;
            _card.Accepted += () => accepted++;
            _card.Show(CardKind.Nearby, new BudsStatus(sample.Name, null, null, null));
            var (buttonX, buttonY, buttonWidth, buttonHeight) = Scene.BUTTON_AREA;
            Point button = At(card, buttonX + buttonWidth / 2, buttonY + buttonHeight / 2);
            if (!real) card.MouseMove(button, RawInputModifiers.None);
            Wait(STEP_MS);
            Shot(card, "card-nearby-pointed-at");
            Click(card, button);
            if (!real) Check("Card_ButtonClicked_RaisesAccepted", accepted == 1);
            // While a request is under way the card keeps turning, and the call that started it returns
            // only once the request is answered; the answer therefore comes from a timer, as it does in use.
            DispatcherTimer.RunOnce(() =>
            {
                Shot(card, "card-nearby-asking");
                _card.TakeChanged(TakeState.NoAnswer);
            }, TimeSpan.FromMilliseconds(SETTLE_MS));
            _card.TakeChanged(TakeState.Asking);
            Wait(STEP_MS);
            Shot(card, "card-nearby-no-answer");
            Click(card, At(card, Scene.MARGIN + 20, Scene.MARGIN + 20));
            Wait(SETTLE_MS);
            if (!real) Check("Card_ClickedBesideTheButton_Leaves", !card.IsVisible);
            _card.Show(CardKind.LowBattery, sample with { BatteryRight = 9 });
            Shot(card, "card-low");
            _card.Dismiss();
            Wait(SETTLE_MS);
            Check("Card_Dismissed_IsHidden", !card.IsVisible);

            // ---- the panel ----
            HostWindow panel = WindowOf(_panel!.Handle)!;
            var chosen = new List<(PanelAction Action, int Choice, int Id)>();
            _panel.Chosen += (action, choice, id) => chosen.Add((action, choice, id));
            PanelRow[] rows = Rows(sample, autostart: true, take: TakeState.Unavailable);
            _panel.Open(sample, rows, new POINT { X = work.Right - 120, Y = work.Bottom - 4 });
            Wait(SETTLE_MS);
            Check("Panel_Opened_IsOpenAndVisible", _panel.IsOpen && panel.IsVisible);
            if (!real) Check("Panel_OpenedAtTheBottom_KeepsInsideTheWorkArea", panel.Position.X + panel.PixelSize.Width <= work.Right + Scene.MARGIN * scale && panel.Position.Y + panel.PixelSize.Height <= work.Bottom + Scene.MARGIN * scale);
            Shot(panel, "panel");
            Key(panel, Avalonia.Input.Key.Down);
            Key(panel, Avalonia.Input.Key.Down);
            Wait(STEP_MS);
            Shot(panel, "panel-second-row-by-keyboard");
            Key(panel, Avalonia.Input.Key.Enter);
            Wait(STEP_MS);
            if (!real) Check("Panel_EnterOnTheSecondRow_ChoosesIt", chosen.Count == 1 && chosen[0].Action == rows[1].Action);
            if (!real && _panel.IsOpen)
            {
                Key(panel, Avalonia.Input.Key.Escape);
                Wait(STEP_MS);
            }
            if (!real) Check("Panel_AfterARowThatLeaves_IsClosed", !_panel.IsOpen);
            _panel.Close();

            // ---- the settings window ----
            // In the field Program is what its messages are routed through.
            SettingsWindow settings = _settings = new SettingsWindow(sample);
            HostWindow window = WindowOf(settings.Handle)!;
            bool settingsClosed = false;
            settings.Chosen += (action, choice, id) => chosen.Add((action, choice, id));
            settings.Closed += () => settingsClosed = true;
            settings.Show();
            Wait(SETTLE_MS);
            Check("Settings_Shown_IsVisibleWithItsTitle", window.IsVisible && window.Title == Texts.EarbudSettings);
            Check("Settings_Shown_HasItsSize", Math.Abs(window.PixelSize.Width - SettingsWindow.WIDTH * scale) <= 1 && Math.Abs(window.PixelSize.Height - SettingsWindow.HEIGHT * scale) <= 1);
            Shot(window, "settings-noise");
            List<SettingsWindow.Control> controls = SettingsWindow.Lay(new SettingsView(sample, BudsSetting.PAGE_NOISE));
            SettingsWindow.Control touch = controls[BudsSetting.PAGE_TOUCH - 1];
            Click(window, At(window, touch.X + touch.Width / 2, touch.Y + touch.Height / 2));
            Wait(SETTLE_MS);
            Shot(window, "settings-touch-after-click");
            int before = chosen.Count;
            controls = SettingsWindow.Lay(new SettingsView(sample, BudsSetting.PAGE_TOUCH));
            int flip = controls.FindIndex(control => control is { Part: SettingsWindow.Part.Setting, Enabled: true } && BudsSetting.ALL[control.Id].Values is null);
            if (flip >= 0 && !real)
            {
                Click(window, At(window, controls[flip].X + controls[flip].Width - 30, controls[flip].Y + controls[flip].Height / 2));
                Wait(STEP_MS);
                Check("Settings_SwitchClicked_AsksForTheSetting", chosen.Count == before + 1 && chosen[^1].Action == PanelAction.Setting && chosen[^1].Id == controls[flip].Id);
            }
            Key(window, Avalonia.Input.Key.Tab);
            Key(window, Avalonia.Input.Key.Tab);
            Wait(STEP_MS);
            Shot(window, "settings-focus-by-keyboard");

            // A list too long to lie open is a popup; the pick comes back from a window of its own.
            int menuSetting = Array.FindIndex(BudsSetting.ALL, setting => setting is { Shape: SettingShape.Menu, Values: not null });
            int listed = -1;
            if (menuSetting >= 0 && !real)
            {
                int page = BudsSetting.ALL[menuSetting].Page;
                SettingsWindow.Control tab = controls[page - 1];
                Click(window, At(window, tab.X + tab.Width / 2, tab.Y + tab.Height / 2));
                Wait(SETTLE_MS);
                controls = SettingsWindow.Lay(new SettingsView(sample, page));
                listed = controls.FindIndex(control => control is { Part: SettingsWindow.Part.Setting, Enabled: true } && control.Id == menuSetting);
                Console.WriteLine($"a setting with a list: number {menuSetting} on page {page}, {(listed >= 0 ? "usable" : "not usable on the sample earbuds")}");
            }
            if (listed >= 0 && !real)
            {
                before = chosen.Count;
                DispatcherTimer.RunOnce(() =>
                {
                    Window? popup = OpenWindows.FirstOrDefault(open => open is not HostWindow && open.IsVisible);
                    Check("Popup_Opened_IsThere", popup is not null);
                    if (popup is null) return;
                    Shot(popup, "popup-list");
                    // The second item of the list.
                    Click(popup, new Point(Scene.MARGIN + 60, Scene.MARGIN + 4 + 32 + 16));
                }, TimeSpan.FromMilliseconds(400));
                int current = BudsSetting.ALL[menuSetting].Get(sample.Settings!.Extended!);
                Click(window, At(window, controls[listed].X + controls[listed].Width - 30, controls[listed].Y + controls[listed].Height / 2));
                Wait(STEP_MS);
                Check("Popup_ItemClicked_Closes", !OpenWindows.Any(open => open is not HostWindow && open.IsVisible));
                // Picking the value the earbuds already have asks for nothing.
                Check("Popup_SecondItemClicked_AsksForThatValue", current == 1 ? chosen.Count == before
                    : chosen.Count == before + 1 && chosen[^1] == (PanelAction.Setting, 1, menuSetting));
            }
            Key(window, Avalonia.Input.Key.Escape);
            Wait(STEP_MS);
            if (!real) Check("Settings_Escape_ClosesAndTells", settingsClosed && !window.IsVisible);
            if (real) DestroyWindow(settings.Handle);

            // ---- the history window ----
            HistoryWindow history = _history = new HistoryWindow();
            HostWindow log = WindowOf(history.Handle)!;
            bool historyClosed = false;
            history.Closed += () => historyClosed = true;
            history.Show();
            Wait(STEP_MS * 2);
            Check("History_Shown_IsVisible", log.IsVisible);
            Shot(log, "history");
            Key(log, Avalonia.Input.Key.Tab);
            Wait(STEP_MS);
            Shot(log, "history-full-log");
            Key(log, Avalonia.Input.Key.C, RawInputModifiers.Control);
            Wait(STEP_MS);
            Shot(log, "history-copied");
            Key(log, Avalonia.Input.Key.Escape);
            Wait(STEP_MS);
            if (!real) Check("History_Escape_ClosesAndTells", historyClosed);
            if (real) DestroyWindow(history.Handle);

            // ---- the tray icon ----
            _tray = new Tray(_window, MSG_TRAY);
            _tray.Add(null);
            TrayIcon? icon = TrayIcon.GetIcons(Application.Current!)?.FirstOrDefault();
            Check("Tray_Added_HasIconTooltipAndMenu", icon is { Icon: not null, Menu.Items.Count: > 4 } && icon.ToolTipText == Texts.Tooltip(null));
            Console.WriteLine($"tray menu: {string.Join(" | ", icon?.Menu?.Items.Select(item => item is NativeMenuItem named ? named.Header : "-") ?? [])}");
            // A second, different menu. macOS takes one menu object from an icon for good: the first build
            // handed it a new one here and died of it, which only the system's own tray shows.
            NativeMenu? first = icon?.Menu;
            Texts.Turkish = !Texts.Turkish;
            _tray.Update(null);
            Check("Tray_MenuChanged_RefillsTheSameMenu", first is not null && icon?.Menu == first && (first.Items.FirstOrDefault() as NativeMenuItem)?.Header == Texts.OpenPanel);
            Texts.Turkish = !Texts.Turkish;
            _tray.Update(null);
            if (real) Wait(SETTLE_MS * 3);
            // macOS's Bluetooth itself is never asked here: that needs the user's permission and a radio.
            // This plays the system's part towards the library and reads what comes out (bs_check in mac/budsbt.m).
            if (OperatingSystem.IsMacOS())
            {
                int step = MacBluetooth.SelfCheck();
                Console.WriteLine($"macOS Bluetooth library: {(step == 0 ? "every step passed" : $"step {step} failed")}");
                Check("MacBluetooth_WhatTheSystemDelivers_ReachesTheReader", step == 0);
            }
            if (args.Contains("bluetooth") && args.Contains("airpods")) PodsThroughBluez();
            else if (args.Contains("bluetooth")) Earbuds();
            if (pods is not null) Pods(pods);
            _tray.Dispose();
        }

        // With "pods": the watcher with a paired Apple headset, which it only hears until, at the end, its own channel opens.
        void Pods(FakePods air)
        {
            bool Until(Func<bool> reached)
            {
                for (long until = Environment.TickCount64 + 20_000; Environment.TickCount64 < until && !reached();) DwmFlush();
                return reached();
            }

            // Lets what was said reach the window and be acted on, when nothing is expected to come of it.
            void Settle()
            {
                for (long until = Environment.TickCount64 + 500; Environment.TickCount64 < until;) DwmFlush();
            }

            var events = new List<(BudsEvent Reason, BudsStatus Pair)>();
            int Cards() => events.Count(told => told.Reason == BudsEvent.Nearby);
            _watcher!.Notify += (reason, pair) => events.Add((reason, pair));
            _watcher.StatusChanged += () => _tray!.Update(_watcher.Status);
            BudsWatcher.PodsAuto = false;
            _watcher.Start();
            Check("Watcher_PairedAirPodsAway_CanBeAskedOver", _watcher.Status is null && _watcher is { Take: TakeState.Ready, HasPods: true });
            Check("Rows_AirPodsPaired_OfferTheSwitchAndItIsOff", Rows(null, autostart: false, podsAuto: BudsWatcher.PodsAuto).Single(row => row.Action == PanelAction.PodsAuto).On == false
                && Rows(null, autostart: false).All(row => row.Action != PanelAction.PodsAuto));

            // The case is opened next to the computer: a card offers the pair, once, and nothing is asked of it.
            air.Say(FakePods.OPENED);
            Check("Watcher_AirPodsCaseOpened_OffersThemOnACard", Until(() => Cards() == 1) && events[0].Pair is { Name: FakePods.NAME, Model: FakePods.PRODUCT });
            air.Say(FakePods.WORN);
            Settle();
            Check("Watcher_AirPodsWornWithTheSwitchOff_AsksNothingAndOffersNoSecondCard", Cards() == 1 && air.ConnectsAsked == 0);

            // The card's button. What they said while they were away is shown at once.
            _watcher.TakeOffered();
            Check("Watcher_AirPodsConnected_ShowsWhatTheySaidAMomentAgo", Until(() => _watcher.Status is { Name: FakePods.NAME, Model: FakePods.PRODUCT, BatteryLeft: 80, BatteryRight: 70 }));
            Check("Watcher_AirPodsNotHeardHereYet_AnnouncesNothing", events.Count == 1 && air.ConnectsAsked == 1);
            // The stretch ends four seconds after the first advertisement; the louder of the two pairs is the user's.
            Check("Watcher_TwoPairsHeard_ShowsTheLouderOnesLevels", Until(() => _watcher.Status is { BatteryLeft: 70, BatteryRight: 80,
                PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_OPEN_CASE, Settings: { Heard: true, CaseBattery: 60, ChargingRight: true } }));
            Check("Watcher_AirPodsHeard_AnnouncesTheConnectionOnce", events.Select(told => told.Reason).SequenceEqual([BudsEvent.Nearby, BudsEvent.Connected]));
            Check("Rows_AirPodsShown_OfferNoNoiseAndNoSettings", !Rows(_watcher.Status, autostart: false).Any(row => row.Action is PanelAction.Noise or PanelAction.OpenPage));
            Check("Tray_AirPodsConnected_SaysSo", TrayIcon.GetIcons(Application.Current!)?.FirstOrDefault()?.ToolTipText == Texts.Tooltip(_watcher.Status));
            air.Drop();
            Check("Watcher_AirPodsGone_ShowsNone", Until(() => _watcher.Status is null));

            // They went to another device and are still in the ears: with the switch on as well, they are left alone.
            BudsWatcher.PodsAuto = true;
            air.Say(FakePods.WORN);
            Settle();
            Check("Watcher_AirPodsThatJustLeft_AreNotAskedBack", air.ConnectsAsked == 1 && Cards() == 1);
            // Put away and taken out again while they play on a phone: busy, nothing is asked.
            air.Say(FakePods.CASED);
            air.Say(FakePods.WORN_BUSY);
            Settle();
            Check("Watcher_AirPodsPlayingElsewhere_AreNotAskedOver", air.ConnectsAsked == 1 && Cards() == 1);
            // Worn, free, but across the room: a card, no request.
            air.Say(FakePods.CASED);
            air.Say(FakePods.WORN, -75);
            Check("Watcher_AirPodsWornFarAway_AreOfferedNotAsked", Until(() => Cards() == 2) && air.ConnectsAsked == 1);
            // Worn, free and close: asked over without a card, once.
            air.Say(FakePods.CASED);
            air.Say(FakePods.WORN);
            Check("Watcher_AirPodsWornNearWithTheSwitchOn_AreAskedOver", Until(() => _watcher.Status is not null) && air.ConnectsAsked == 2 && Cards() == 2);
            air.Drop();
            Check("Watcher_AirPodsGoneAgain_ShowsNone", Until(() => _watcher.Status is null));

            // This PC's media. Idle on a phone and nothing plays here: they are the phone's.
            air.Say(FakePods.CASED);
            air.Say(FakePods.WORN_IDLE);
            Settle();
            Check("Watcher_AirPodsIdleElsewhereAndNothingPlaysHere_AreLeftAlone", air.ConnectsAsked == 2);
            // What real AirPods do by themselves, several times a second: they go on saying how they are.
            // Two words in turn, because the same word again is passed on only every few seconds.
            bool BackWhileTheySay(byte[] word) => Until(() =>
            {
                if (_watcher!.Status is null && _watcher.Take != TakeState.Asking)
                {
                    air.Say(FakePods.WORN_BUSY);
                    air.Say(word);
                }
                return _watcher.Status is not null;
            });

            // Media starts here: worn, close, idle on the phone. They left this PC seconds ago, so not at
            // once; when those seconds are over, they are asked over.
            PcMedia.CheckPlaying = true;
            _watcher.OnPcMedia(true);
            Check("Watcher_MediaStartsRightAfterAirPodsLeft_DoesNotAskYet", air.ConnectsAsked == 2);
            Check("Watcher_MediaPlaysHereWhileAirPodsIdleElsewhere_AsksThemOver", BackWhileTheySay(FakePods.WORN_IDLE) && air.ConnectsAsked == 3);
            // A phone takes them while this PC still plays. While they say they play there, nothing is asked;
            // once they say they are idle, and the first seconds after the loss are over, they are asked back.
            air.Drop();
            Check("Watcher_AirPodsTakenWhileThisPcPlays_ShowsNone", Until(() => _watcher.Status is null));
            air.Say(FakePods.WORN_BUSY);
            Settle();
            air.Say(FakePods.WORN_IDLE);
            Settle();
            Check("Watcher_AirPodsBusyElsewhereOrJustTaken_AreNotAskedBack", air.ConnectsAsked == 3);
            Check("Watcher_AirPodsIdleElsewhereWhileThisPcPlays_AreAskedBack", BackWhileTheySay(FakePods.WORN_IDLE) && air.ConnectsAsked == 4);
            // The phone takes them again and again while the media plays on. A third time they are asked,
            // and then no more: a phone and this PC must not go on pulling them from each other.
            void TheySayForSevenSeconds()
            {
                for (int i = 0; i < 14; i++)
                {
                    air.Say(i % 2 == 0 ? FakePods.WORN_BUSY : FakePods.WORN_IDLE);
                    Settle();
                }
            }
            air.Drop();
            Check("Watcher_AirPodsTakenASecondTime_AreAskedAThirdTime", Until(() => _watcher.Status is null) && BackWhileTheySay(FakePods.WORN_IDLE) && air.ConnectsAsked == 5);
            air.Drop();
            Check("Watcher_AirPodsGoneAThirdTime_ShowsNone", Until(() => _watcher.Status is null));
            TheySayForSevenSeconds();
            Check("Watcher_AirPodsTakenAThirdTime_AreLeftToThePhone", air.ConnectsAsked == 5 && _watcher.Status is null);
            // A player that stops and plays on by itself is no new reason.
            _watcher.OnPcMedia(false);
            _watcher.OnPcMedia(true);
            TheySayForSevenSeconds();
            Check("Watcher_MediaThatStartsAgainAtOnce_DoesNotStartThePullingAgain", air.ConnectsAsked == 5);
            // Taken out of the ears and put back: the wearer's own doing, and they are asked once more.
            air.Say(FakePods.CASED);
            Check("Watcher_AirPodsPutAwayAndWornAgainWhileThisPcPlays_AreAskedAgain", BackWhileTheySay(FakePods.WORN_IDLE) && air.ConnectsAsked == 6);
            // The media stops: a phone that takes them keeps them.
            PcMedia.CheckPlaying = false;
            _watcher.OnPcMedia(false);
            air.Drop();
            Check("Watcher_AirPodsGoneAFourthTime_ShowsNone", Until(() => _watcher.Status is null));
            TheySayForSevenSeconds();
            Check("Watcher_AirPodsTakenWhileNothingPlaysHere_AreNotAskedBack", air.ConnectsAsked == 6);

            // The headset's own channel, where the system opens one. Until here it was refused each time,
            // and the headset was only heard. Now it opens: exact levels, where each earbud is, the mode.
            air.HasChannel = true;
            int told = events.Count;
            _watcher.TakeHere();
            Check("Watcher_AirPodsChannelOpens_ShowsWhatTheHeadsetSaysThere", Until(() => _watcher.Status is { BatteryLeft: 87, BatteryRight: 64,
                PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_CASE, Noise: NoiseControl.NoiseCancelling,
                Settings: { Heard: false, CaseBattery: 52, ChargingLeft: false, ChargingRight: true } }));
            Check("Watcher_AirPodsOnTheirChannel_AnnounceTheConnectionWithExactLevels",
                events.Count == told + 1 && events[^1] is (BudsEvent.Connected, { BatteryLeft: 87, BatteryRight: 64 }));
            PanelRow[] podsRows = Rows(_watcher.Status, autostart: false, podsAuto: true);
            Check("Rows_AirPodsOnTheirChannel_OfferTheirThreeModesFirst", podsRows[0] is { Action: PanelAction.Noise, Choices.Length: 3, Selected: (int)NoiseControl.NoiseCancelling }
                && podsRows[1] is { Action: PanelAction.PodsAuto, StartsGroup: true } && podsRows.All(row => row.Action != PanelAction.OpenPage));
            _watcher.SetPodsNoise(NoiseControl.Ambient);
            Check("Watcher_AirPodsAskedForTransparency_ShowsItOnceTheySaySo", Until(() => _watcher.Status is { Noise: NoiseControl.Ambient, BatteryLeft: 87 }));
            // The headset closes its channel and stays connected: it is heard again, as on a system without the channel.
            air.HangUp();
            Check("Watcher_AirPodsChannelClosesWhileTheyStay_HearsThemAgain", Until(() => _watcher.Status is { Settings.Heard: true, BatteryLeft: 70, BatteryRight: 80 }));
            Check("Rows_AirPodsOnlyHeardAgain_OfferNoNoise", Rows(_watcher.Status, autostart: false).All(row => row.Action != PanelAction.Noise));
            _watcher.SetPodsNoise(NoiseControl.Off);
            air.Drop();
            Check("Watcher_AirPodsGoneFromTheirChannel_ShowsNone", Until(() => _watcher.Status is null));
            Check("Watcher_AirPods_GetOnlyTheFourMessages", !air.Unexpected);
            Check("Watcher_AirPods_NoChannelIsAskedFor", !air.ChannelAsked);
            BudsWatcher.PodsAuto = false;
            _watcher.Stop();
        }

        // With "bluetooth airpods": the watcher against checks/fake-bluez.py started with "pods", which has a
        // pair of AirPods paired and plays what they broadcast whenever it is asked to look for devices. It
        // shows the Linux program's own side of knowing, hearing and connecting them. Their channel is not
        // played: the kernel refuses it on a machine without a radio, and the pair is then only heard.
        void PodsThroughBluez()
        {
            bool Until(Func<bool> reached)
            {
                for (long until = Environment.TickCount64 + 20_000; Environment.TickCount64 < until && !reached();) DwmFlush();
                return reached();
            }

            var events = new List<(BudsEvent Reason, BudsStatus Pair)>();
            _watcher!.Notify += (reason, pair) => events.Add((reason, pair));
            _watcher.StatusChanged += () => _tray!.Update(_watcher.Status);
            BudsWatcher.PodsAuto = false;
            _watcher.Start();
            Check("Watcher_AirPodsPairedInBluez_AreKnownByTheirMakerAndCanBeHeard", _watcher is { Status: null, HasPods: true, CanAskPods: true, Take: TakeState.Ready });
            Check("Watcher_AirPodsHeardThroughBluez_AreOfferedOnACard",
                Until(() => events.Count == 1) && events[0] is (BudsEvent.Nearby, { Name: "Deniz's AirPods Pro", Model: 0x200E }));
            _watcher.TakeOffered();
            Check("Watcher_AirPodsConnectedThroughBluez_ShowsWhatIsHeardOfThem", Until(() => _watcher.Status is { Name: "Deniz's AirPods Pro", Model: 0x200E,
                BatteryLeft: 70, BatteryRight: 80, PlaceLeft: BudsProperties.PLACE_IN_EAR, Settings: { Heard: true, CaseBattery: 60, ChargingRight: true } }));
            Check("Watcher_AirPodsConnectedThroughBluez_AnnouncesTheConnection", events.Select(told => told.Reason).SequenceEqual([BudsEvent.Nearby, BudsEvent.Connected]));
            _watcher.Stop();
        }

        // With "bluetooth": the watcher against whatever answers as the system's Bluetooth service. Meant
        // for checks/fake-bluez.py on a private bus, which also plays the earbuds; see that file.
        void Earbuds()
        {
            const int LONGEST_WAIT_MS = 20_000;
            bool Until(Func<bool> reached)
            {
                for (long until = Environment.TickCount64 + LONGEST_WAIT_MS; Environment.TickCount64 < until && !reached();) DwmFlush();
                return reached();
            }

            var events = new List<BudsEvent>();
            _watcher!.Notify += (reason, _) => events.Add(reason);
            _watcher.StatusChanged += () => _tray!.Update(_watcher.Status);
            _watcher.Start();
            Check("Watcher_PairedEarbudsAway_CanBeAskedOver", _watcher.Status is null && _watcher.Take == TakeState.Ready);
            _watcher.TakeHere();
            Check("Watcher_AskedOver_ConnectsAndReadsTheLevels", Until(() => _watcher.Status is { BatteryLeft: 95, BatteryRight: 24 }));
            Check("Watcher_Connected_HasTheSystemsNameAndPlaces", _watcher.Status is { Name: "Galaxy Buds2 Pro", PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_EAR });
            // The flag is written four seconds after the channel opens; the earbuds then give this PC the audio.
            Check("Watcher_FlagWritten_AudioMovesHere", Until(() => _watcher.Status is { OwnsAudio: true }));
            Check("Watcher_AudioMovedHere_TellsBothEvents", events.Contains(BudsEvent.Connected) && events.Contains(BudsEvent.SwitchedToThisPc));
            Check("Watcher_SettingsChannel_Opens", Until(() => _watcher.Status is { Settings: not null }));
            Check("Tray_EarbudsConnected_SaysSo", TrayIcon.GetIcons(Application.Current!)?.FirstOrDefault()?.ToolTipText == Texts.Tooltip(_watcher.Status));
            _watcher.SendSetting(BudsSetting.SET_NOISE, [SettingsChannel.NoiseValue(NoiseControl.Ambient)]);
            Check("Watcher_EarbudsGone_ShowsNone", Until(() => _watcher.Status is null));
            _watcher.Stop();
        }

        static PhysicalKey ToPhysical(Key key) => key switch
        {
            Avalonia.Input.Key.Down => PhysicalKey.ArrowDown,
            Avalonia.Input.Key.Enter => PhysicalKey.Enter,
            Avalonia.Input.Key.Escape => PhysicalKey.Escape,
            Avalonia.Input.Key.Tab => PhysicalKey.Tab,
            Avalonia.Input.Key.C => PhysicalKey.C,
            _ => PhysicalKey.None,
        };
    }
}
