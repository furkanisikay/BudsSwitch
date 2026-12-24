using Microsoft.Win32;

namespace BudsSwitch;

/// <summary>Everything the user reads, in Turkish or English. The choice is kept in the registry.</summary>
internal static class Texts
{
    private const string SETTINGS_KEY = @"Software\BudsSwitch";
    private const string LANGUAGE_VALUE = "Language";
    private const string TURKISH = "tr";
    private const string ENGLISH = "en";
    // winnt.h: the low ten bits of a language id are the primary language.
    private const int PRIMARY_LANGUAGE_MASK = 0x3FF;
    private const int LANG_TURKISH = 0x1F;

    private static bool _turkish = Saved() is string saved ? saved == TURKISH : IsTurkishSystem();

    /// <summary>Draws a preview in the other language without remembering it.</summary>
    public static void PreviewInEnglish() => _turkish = false;

    /// <summary>Whether the interface is in Turkish; setting it remembers the choice.</summary>
    public static bool Turkish
    {
        get => _turkish;
        set
        {
            _turkish = value;
            Save(value ? TURKISH : ENGLISH);
        }
    }

    public static string Language => _turkish ? "Dil" : "Language";
    /// <summary>Each language under its own name, so that someone who cannot read the current one still finds theirs.</summary>
    public static readonly string[] LanguageNames = ["Türkçe", "English"];

    public static string Connected => _turkish ? "Bağlandı" : "Connected";
    public static string SwitchedToThisPc => _turkish ? "Ses bu bilgisayara geçti" : "Audio switched to this PC";
    public static string Case => _turkish ? "Kutu" : "Case";
    public static string NoiseTitle => _turkish ? "Gürültü denetimi" : "Noise control";
    /// <summary>In the order of <see cref="NoiseControl"/>.</summary>
    public static string[] NoiseNames => _turkish ? NOISE_NAMES_TR : NOISE_NAMES_EN;
    private static readonly string[] NOISE_NAMES_TR = ["Kapalı", "Ortam sesi", "Gürültü engelleme"];
    private static readonly string[] NOISE_NAMES_EN = ["Off", "Ambient sound", "Noise cancelling"];
    /// <summary>
    /// The listening modes of an Apple headset, in the order of <see cref="NoiseControl"/>; the last one only for a
    /// model that has it. The words are those of Apple's AirPods guide ("Kapalı", "Şeffaf Mod", "Aktif Gürültü
    /// Engelleme", "Uyarlanabilir" in the Turkish one, read on 12-24), in this app's lower case.
    /// </summary>
    public static string[] PodsNoiseNames(bool adaptive) => (_turkish ? PODS_NOISE_NAMES_TR : PODS_NOISE_NAMES_EN)[..(adaptive ? 4 : 3)];
    // Four of them share one row of the panel: the third is cut down to its last word.
    private static readonly string[] PODS_NOISE_NAMES_TR = ["Kapalı", "Şeffaf mod", "Engelleme", "Uyarlanabilir"];
    private static readonly string[] PODS_NOISE_NAMES_EN = ["Off", "Transparency", "Noise cancelling", "Adaptive"];
    public static string Charging => _turkish ? "Şarj oluyor" : "Charging";
    /// <summary>The switch for asking an Apple headset over by itself; see <see cref="BudsWatcher.PodsAuto"/>.</summary>
    public static string PodsAuto => _turkish ? "AirPods takılınca bağla" : "Connect AirPods when worn";
    /// <summary>Under the levels of earbuds that are only heard (see <see cref="AirPodsAdvert"/>): where the numbers come from, or that none came yet.</summary>
    public static string HeardLine(bool heard) => heard
        ? _turkish ? "Kulaklığın yayınından, %10 adımlarla" : "From their broadcast, in steps of 10%"
        : _turkish ? "Kulaklığın yayını bekleniyor" : "Waiting for their broadcast";

    public static string EarbudSettings => _turkish ? "Kulaklık ayarları" : "Earbud settings";
    /// <summary>The title of a page of the earbuds' settings, a <see cref="BudsSetting"/> PAGE value.</summary>
    public static string PageTitle(int page) => page switch
    {
        BudsSetting.PAGE_NOISE => _turkish ? "Gürültü" : "Noise",
        BudsSetting.PAGE_SOUND => _turkish ? "Ses" : "Sound",
        BudsSetting.PAGE_TOUCH => _turkish ? "Dokunma" : "Touch",
        BudsSetting.PAGE_CALLS => _turkish ? "Aramalar" : "Calls",
        BudsSetting.PAGE_MORE => _turkish ? "Diğer" : "More",
        _ => EarbudSettings,
    };
    public static string SettingsUnread => _turkish ? "Kulaklığın ayarlarına ulaşılamıyor" : "The earbuds' settings cannot be reached";
    public static string SettingsAwaited => _turkish ? "Ayarlar kulaklıktan bekleniyor…" : "Waiting for the earbuds' settings…";
    public static string SettingsUnknown => _turkish ? "Bu kulaklığın ayarları tanınmıyor" : "This model's settings are not known";
    public static string FindHint => _turkish ? "Kulaklıklarda bir ses çalar" : "Plays a sound on the earbuds";
    public static string Ringing => _turkish ? "Ses çalıyor…" : "Playing the sound…";
    public static string FitHint => _turkish ? "Kulağa iyi oturup oturmadığını ölçer" : "Checks whether they are seated well";
    public static string Play => _turkish ? "Çal" : "Play";
    public static string Start => _turkish ? "Başlat" : "Start";
    public static string Stop => _turkish ? "Durdur" : "Stop";
    public static string FindEarbuds => _turkish ? "Kulaklığımı bul" : "Find my earbuds";
    public static string StopSound => _turkish ? "Sesi durdur" : "Stop the sound";
    public static string NotWhileWorn => _turkish ? "Takılıyken çalmaz" : "Not while worn";
    public static string FitTest => _turkish ? "Kulağa oturma testi" : "Earbud fit test";
    public static string WearBoth => _turkish ? "İkisini de takın" : "Wear both";
    public static string Measuring => _turkish ? "Ölçülüyor…" : "Measuring…";
    /// <summary>A fit test's result, such as "Left good, right loose".</summary>
    public static string Fit((int Left, int Right) fit) => _turkish ? $"Sol {FitWord(fit.Left)}, sağ {FitWord(fit.Right)}" : $"Left {FitWord(fit.Left)}, right {FitWord(fit.Right)}";
    private static string FitWord(int fit) => fit switch
    {
        BudsSettings.FIT_GOOD => _turkish ? "iyi" : "good",
        BudsSettings.FIT_LOOSE => _turkish ? "gevşek" : "loose",
        _ => _turkish ? "ölçülemedi" : "not measured",
    };

    /// <summary>Where an earbud is, in a word or two; empty while it has not said.</summary>
    public static string Place(int? place, bool charging) => charging ? Charging : place switch
    {
        BudsProperties.PLACE_IN_EAR => _turkish ? "Takılı" : "In ear",
        BudsProperties.PLACE_OUT => _turkish ? "Takılı değil" : "Not in ear",
        BudsProperties.PLACE_IN_OPEN_CASE or BudsProperties.PLACE_IN_CASE => _turkish ? "Kutuda" : "In case",
        _ => "",
    };

    public static string Left => _turkish ? "Sol" : "Left";
    public static string Right => _turkish ? "Sağ" : "Right";
    public static string NotConnected => _turkish ? "Kulaklık bağlı değil" : "Earbuds not connected";
    public static string HowToConnect => _turkish
        ? "Kulaklığı takın ya da Bluetooth ayarlarından bağlayın"
        : "Put the earbuds in, or connect them in Bluetooth settings";
    public static string TakeEarbuds => _turkish ? "Kulaklığı bu bilgisayara al" : "Bring earbuds to this PC";
    public static string Connecting => _turkish ? "Bağlanıyor…" : "Connecting…";
    public static string TakeAgain => _turkish ? "Yanıt yok, yeniden dene" : "No answer, try again";
    public static string Connect => _turkish ? "Bağlan" : "Connect";
    public static string Retry => _turkish ? "Yeniden dene" : "Try again";
    /// <summary>The second line of the nearby card: where the request its button makes stands.</summary>
    public static string NearbyLine(TakeState take) => take switch
    {
        TakeState.Asking => Connecting,
        TakeState.NoAnswer => NoAnswer,
        _ => _turkish ? "Bağlanmaya hazır" : "Ready to connect",
    };
    public static string StatusHere => _turkish ? "Ses bu bilgisayarda" : "Playing this PC's audio";
    public static string StatusElsewhere => _turkish ? "Ses başka cihazda" : "Audio is on another device";
    public static string BluetoothSettings => _turkish ? "Bluetooth ayarları" : "Bluetooth settings";
#if WINDOWS
    public static string StartWithWindows => _turkish ? "Windows ile başlat" : "Start with Windows";
#else
    public static string StartWithWindows => _turkish ? "Oturum açılınca başlat" : "Start at login";
    /// <summary>The tray menu's way to the panel, for a system whose tray icon shows only a menu when clicked.</summary>
    public static string OpenPanel => _turkish ? "Panoyu aç" : "Open panel";
#endif
    public static string Exit => _turkish ? "Çıkış" : "Exit";

    public static string History => _turkish ? "Geçmiş" : "History";
    public static string HistoryTitle => _turkish ? "BudsSwitch geçmişi" : "BudsSwitch history";
    public static string[] HistoryViews => _turkish ? ["Olaylar", "Tüm kayıt"] : ["Events", "Full log"];
    public static string Copy => _turkish ? "Kopyala" : "Copy";
    public static string Copied => _turkish ? "Kopyalandı" : "Copied";
    public static string Today => _turkish ? "Bugün" : "Today";
    public static string EarbudsConnected => _turkish ? "Kulaklık bağlandı" : "Earbuds connected";
    public static string EarbudsPutAway => _turkish ? "Kulaklık kutuya kondu" : "Earbuds put in their case";
    public static string EarbudsDisconnected => _turkish ? "Kulaklığın bağlantısı kesildi" : "Earbuds disconnected";
    public static string AudioMovedAway => _turkish ? "Ses başka cihaza geçti" : "Audio moved to another device";
    public static string BatteryLow => _turkish ? "Kulaklığın şarjı azaldı" : "Earbuds are running low";
    public static string NoAnswer => _turkish ? "Kulaklık yanıt vermedi" : "Earbuds did not answer";
    public static string NoDropsToday => _turkish ? "Bugün kesinti kaydı yok" : "No drops recorded today";
    public static string NoSwitchesToday => _turkish ? "Ses bugün bu bilgisayara geçmedi" : "Audio has not switched to this PC today";
    public static string HistoryEmpty => _turkish ? "Henüz kayıt yok" : "Nothing recorded yet";
    public static string HistoryEmptyHint => _turkish ? "Kulaklık bağlandığında burada görünür" : "Events appear here once the earbuds connect";

    private static readonly string[] MONTHS_TR = ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"];
    private static readonly string[] MONTHS_EN = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    public static string Dropped(int seconds) => _turkish ? $"Bağlantı {seconds} sn kesildi" : $"Connection dropped for {seconds} s";
    public static string DropsToday(int count) => _turkish ? $"Bugün {count} kısa kesinti" : count == 1 ? "1 short drop today" : $"{count} short drops today";
    public static string SwitchesToday(int count) => _turkish ? $"Ses {count} kez bu bilgisayara geçti"
        : count == 1 ? "Audio switched to this PC once" : $"Audio switched to this PC {count} times";

    /// <summary>A day of the log ("MM-dd") as a heading: today, yesterday, or the date in words.</summary>
    public static string Day(string date)
    {
        if (date == $"{DateTime.Now:MM-dd}") return Today;
        if (date == $"{DateTime.Now.AddDays(-1):MM-dd}") return _turkish ? "Dün" : "Yesterday";
        if (date.Length != 5 || !int.TryParse(date.AsSpan(0, 2), out int month) || !int.TryParse(date.AsSpan(3), out int day) || month is < 1 or > 12)
            return date;
        return _turkish ? $"{day} {MONTHS_TR[month - 1]}" : $"{MONTHS_EN[month - 1]} {day}";
    }

    public static string FirstRunQuestion => _turkish
        ? "BudsSwitch Windows açılışında kendiliğinden başlasın mı?\n\nSimgesi görev çubuğunun sağ köşesinde durur; sağ tıklayarak bu ayarı sonradan değiştirebilirsiniz."
        : "Start BudsSwitch automatically when Windows starts?\n\nIts icon lives in the taskbar corner; right-click it to change this later.";

    public static string Percent(int value) => _turkish ? $"%{value}" : $"{value}%";

    /// <summary>What the earbuds do with the sound around the wearer; empty while they have not said.</summary>
    public static string Noise(NoiseControl? noise) => noise switch
    {
        NoiseControl.Ambient => _turkish ? "Ortam sesi açık" : "Ambient sound on",
        NoiseControl.NoiseCancelling => _turkish ? "Gürültü engelleme açık" : "Noise cancelling on",
        NoiseControl.Off => _turkish ? "Gürültü denetimi kapalı" : "Noise control off",
        _ => "",
    };

    /// <summary>Where the audio is, as a sentence; "Connected" while the earbuds have not said.</summary>
    public static string StatusLine(BudsStatus status) =>
        status.OwnsAudio switch { true => StatusHere, false => StatusElsewhere, null => Connected };

    /// <summary>Both battery levels in a few words, or null while neither is known.</summary>
    public static string? Levels(BudsStatus status) => (status.BatteryLeft, status.BatteryRight) switch
    {
        (int left, int right) => $"{Left} {Percent(left)}, {Right} {Percent(right)}",
        (int left, null) => $"{Left} {Percent(left)}",
        (null, int right) => $"{Right} {Percent(right)}",
        _ => null,
    };

    /// <summary>Everything known about the earbuds on up to three lines, for the tray icon's tooltip.</summary>
    public static string Tooltip(BudsStatus? status) => status is null
        ? $"{Program.APP_NAME}\n{NotConnected}"
        : string.Join('\n', new[] { status.Name, Levels(status), StatusLine(status) }.Where(line => line is not null));

    /// <summary>The same on one line, for the top of the keyboard menu.</summary>
    public static string MenuHeader(BudsStatus? status) =>
        status is null ? NotConnected : Levels(status) is string levels ? $"{status.Name}: {levels}" : status.Name;

    public static string CardTitle(CardKind kind, BudsStatus status) => kind switch
    {
        CardKind.Connected or CardKind.Nearby => status.Name,
        CardKind.Switched => SwitchedToThisPc,
        _ => (IsCritical(status.BatteryLeft), IsCritical(status.BatteryRight), _turkish) switch
        {
            (true, false, true) => "Sol kulaklığın şarjı azaldı",
            (false, true, true) => "Sağ kulaklığın şarjı azaldı",
            (_, _, true) => "Kulaklığın şarjı azaldı",
            (true, false, false) => "Left earbud is running low",
            (false, true, false) => "Right earbud is running low",
            _ => "Earbuds are running low",
        },
    };

    public static string CardLine(CardKind kind, BudsStatus status) => kind switch
    {
        // A level that needs charging soon is said in words too, not only shown in red.
        CardKind.Connected when IsCritical(status.BatteryLeft) || IsCritical(status.BatteryRight) =>
            _turkish ? "Bağlandı, şarjı az" : "Connected, battery low",
        CardKind.Connected => Connected,
        CardKind.Nearby => NearbyLine(TakeState.Ready),
        CardKind.Switched => status.Name,
        _ => Levels(status) ?? status.Name,
    };

    private static bool IsCritical(int? percent) => percent < Scene.CRITICAL_BATTERY_PERCENT;

#if WINDOWS
    private static string? Saved() => Registry.GetValue($@"HKEY_CURRENT_USER\{SETTINGS_KEY}", LANGUAGE_VALUE, null) as string;

    private static void Save(string language)
    {
        using RegistryKey settings = Registry.CurrentUser.CreateSubKey(SETTINGS_KEY);
        settings.SetValue(LANGUAGE_VALUE, language);
    }

    // Many Turkish users run Windows in English; the time zone is the hint that is left.
    private static bool IsTurkishSystem() =>
        (Native.GetUserDefaultUILanguage() & PRIMARY_LANGUAGE_MASK) == LANG_TURKISH
        || (Native.GetUserDefaultLangID() & PRIMARY_LANGUAGE_MASK) == LANG_TURKISH
        || TimeZoneInfo.Local.Id == "Turkey Standard Time";
#else
    // Linux and macOS have no registry: the choice is a file next to the log, where the account value is kept too.
    private static string LanguageFile => Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "language");

    private static string? Saved()
    {
        try
        {
            return File.Exists(LanguageFile) ? File.ReadAllText(LanguageFile).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void Save(string language)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LanguageFile)!);
            File.WriteAllText(LanguageFile, language);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"language NOT kept: {ex.Message}"); }
    }

    // The session's language where it is set, and the time zone as on Windows.
    private static bool IsTurkishSystem() =>
        new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(value => !string.IsNullOrEmpty(value))
            is string locale && locale.StartsWith(TURKISH, StringComparison.OrdinalIgnoreCase)
        || TimeZoneInfo.Local.Id is "Europe/Istanbul" or "Turkey" or "Turkey Standard Time";
#endif
}
