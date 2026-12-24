namespace BudsSwitch;

/// <summary>A text in both of the app's languages.</summary>
internal readonly record struct Words(string Turkish, string English)
{
    public override string ToString() => Texts.Turkish ? Turkish : English;
}

/// <summary>One message for the earbuds' settings channel.</summary>
internal readonly record struct SettingMessage(byte Message, byte[] Payload);

/// <summary>How the settings window shows a setting that has a list of values.</summary>
internal enum SettingShape { Menu, Chips, Slider }

/// <summary>One of the earbuds' settings: where its value sits in the long status message and what changes it.</summary>
/// <param name="Page">The page of the settings window the setting is on, a <see cref="BudsSetting"/> PAGE value.</param>
/// <param name="Values">The values to pick from, given the long status message; null for a switch, whose values are off and on.</param>
/// <param name="Get">The index of the current value; -1 when it is none of the offered ones.</param>
/// <param name="Set">The messages that set the value with an index, given the long status message as it is now.</param>
/// <param name="Usable">Whether the setting does anything right now; null when it always does.</param>
internal sealed record BudsSetting(int Page, Words Label, Func<byte[], Words[]>? Values, Func<byte[], int> Get, Func<byte[], int, SettingMessage[]> Set,
    Func<byte[], bool>? Usable = null, bool StartsGroup = false)
{
    /// <summary>The pages of the settings window, in its order; <see cref="PAGE_EARBUDS"/> is the keyboard menu's item that leads to them.</summary>
    public const int PAGE_MAIN = 0, PAGE_NOISE = 1, PAGE_SOUND = 2, PAGE_TOUCH = 3, PAGE_CALLS = 4, PAGE_MORE = 5, PAGE_EARBUDS = 6;
    /// <summary>The page that lists the values of setting 0; the next settings' pages follow.</summary>
    public const int FIRST_VALUES_PAGE = 16;

    /// <summary>What the setting does, in one short line. What each does is GalaxyBudsClient's description of it unless a comment says it was seen here.</summary>
    public Words Hint { get; init; }

    /// <summary>What has to be on for the setting to do anything, said in place of the hint while it is not <see cref="Usable"/>.</summary>
    public Words Needs { get; init; }

    public SettingShape Shape { get; init; }

    /// <summary>Two of these share a row of the window.</summary>
    public bool Half { get; init; }

    /// <summary>For a touch gesture, how many taps it is, drawn before its name; <see cref="HELD"/> for a touch that is held, 0 for any other setting.</summary>
    public int Taps { get; init; }
    public const int HELD = -1;

    /// <summary>Whether Buds3 Pro are offered the setting: only those whose message a pair of them acknowledged on 12-24; docs/PROTOCOL.md says which values.</summary>
    public bool Buds3Pro { get; init; }

    /// <summary>Whether Buds2 Pro are offered the setting; false for what only the earbuds with a stem have.</summary>
    public bool Buds2Pro { get; init; } = true;

    /// <summary>Whether the earbuds this long status message came from are offered the setting.</summary>
    public bool Offered(byte[] extended) => IsBuds3Pro(extended) ? Buds3Pro : Buds2Pro;

    /// <summary>Whether the value shown was sent from here and the earbuds have not answered yet.</summary>
    public bool IsWaiting(BudsSettings known) => known.Pending.Length > 0 && Get(known.Extended!) != Get(known.Confirmed!);

    /// <summary>The line under the setting's name: what it does, or what it needs while it does nothing.</summary>
    public Words Line(byte[] extended) => Usable?.Invoke(extended) == false && Needs.Turkish is not null ? Needs : Hint;

    // Where each value sits in the long status message and which message sets it are GalaxyBudsClient's
    // for Buds2 Pro; on 12-10 this PC's pair answered them as noted at Patch.
    private const int AT_EQUALIZER = 9, AT_TOUCH = 10, AT_HOLD = 11, AT_NOISE = 12, AT_VOICE_WAKE_UP = 13, AT_COLOR = 14,
        AT_NOISE_CYCLE = 21, AT_AMBIENT_VOLUME = 23, AT_BALANCE = 25, AT_CONVERSATIONS = 26, AT_CONVERSATION_SECONDS = 27, AT_ONE_EARBUD_NOISE = 28,
        AT_CUSTOM_AMBIENT = 29, AT_CUSTOM_VOLUMES = 30, AT_CUSTOM_TONE = 31, AT_EDGE_DOUBLE_TAP = 32, AT_SIDETONE = 33, AT_CALL_PATH = 34,
        AT_CUSTOM_REST = 36, AT_CLEAR_CALLS = 44, AT_EXTRA_AMBIENT = 45,
        // Only Buds3 Pro have these two.
        AT_PAUSE_MEDIA = 46, AT_LIGHT = 51;
    private const byte SET_CLEAR_CALLS = 72, SET_PAUSE_MEDIA = 108, SET_CALL_PATH = 110, SET_ONE_EARBUD_NOISE = 111, SET_NOISE_CYCLE = 121,
        SET_CONVERSATIONS = 122, SET_CONVERSATION_SECONDS = 123, SET_CUSTOM_AMBIENT = 130, SET_AMBIENT_VOLUME = 132,
        SET_EQUALIZER = 134, SET_SIDETONE = 139, SET_BALANCE = 143, SET_TOUCH = 144, SET_HOLD = 146, SET_EDGE_DOUBLE_TAP = 149,
        SET_EXTRA_AMBIENT = 150, SET_VOICE_WAKE_UP = 151;
    public const byte SET_NOISE = 120, ACKNOWLEDGED = 66;

    /// <summary>
    /// Whether a message sets one of the settings here and is as long as the earbuds read it; nothing
    /// else is ever sent as a setting. They took a message that was too short on 12-10 and filled in the rest themselves.
    /// </summary>
    public static bool Sets(byte message, int length) => length == message switch
    {
        SET_TOUCH => length == BUDS3_PRO_TOUCH_LENGTH ? BUDS3_PRO_TOUCH_LENGTH : 7,
        SET_NOISE_CYCLE or SET_CUSTOM_AMBIENT => 6,
        SET_HOLD => 2,
        SET_CLEAR_CALLS or SET_PAUSE_MEDIA or SET_CALL_PATH or SET_ONE_EARBUD_NOISE or SET_NOISE or SET_CONVERSATIONS or SET_CONVERSATION_SECONDS or SET_AMBIENT_VOLUME
            or SET_EQUALIZER or SET_SIDETONE or SET_BALANCE or SET_EDGE_DOUBLE_TAP or SET_EXTRA_AMBIENT or SET_VOICE_WAKE_UP => 1,
        _ => -1,
    };

    /// <summary>Whether the earbuds answer a setting's message. Seen on 12-10: the hold actions changed without any answer.</summary>
    public static bool IsAnswered(byte message) => message != SET_HOLD;

    private const int TOUCH_UNLOCKED = 0x80, TOUCH_SINGLE = 8, TOUCH_DOUBLE = 4, TOUCH_TRIPLE = 2, TOUCH_HOLD = 1, TOUCH_CALL_DOUBLE = 16, TOUCH_CALL_HOLD = 32,
        // The stem of Buds3 Pro is pinched where Buds2 Pro are tapped; the phone app turns the three pinches and the swipe on and off together.
        TOUCH_SWIPE = 64, TOUCH_MEDIA = TOUCH_SINGLE | TOUCH_DOUBLE | TOUCH_TRIPLE | TOUCH_SWIPE;
    private const int BUDS3_PRO_TOUCH_LENGTH = 10;
    private const byte HOLD_NOISE_CONTROL = 2;
    private const int EXTRA_AMBIENT_VOLUME = 3, HIGHEST_CUSTOM_VOLUME_WITHOUT_EXTRA = 2;
    private const byte HIGHEST_CUSTOM_VOLUMES = 0x44;
    private const int MIN_REVISION = 13, MIN_LENGTH = AT_EXTRA_AMBIENT + 1, FIRST_BUDS2_PRO_COLOR = 325, LAST_BUDS2_PRO_COLOR = 328,
        // The lowest revision a Buds3 Pro message was seen with (12-24), and GalaxyBudsClient's numbers for silver and white.
        MIN_BUDS3_PRO_REVISION = 4, FIRST_BUDS3_PRO_COLOR = 340, LAST_BUDS3_PRO_COLOR = 341;

    /// <summary>
    /// Whether a long status message has the layout this table reads.
    /// Buds2 Pro on the firmware that has every byte below, and Buds3 Pro for the settings marked
    /// <see cref="Buds3Pro"/>; another model needs its own table.
    /// </summary>
    public static bool Knows(byte[]? extended) => extended is { Length: >= MIN_LENGTH } && (IsBuds3Pro(extended) ? extended[0] >= MIN_BUDS3_PRO_REVISION && extended.Length > AT_LIGHT
        : extended[0] >= MIN_REVISION && Color(extended) is >= FIRST_BUDS2_PRO_COLOR and <= LAST_BUDS2_PRO_COLOR);

    private static bool IsBuds3Pro(byte[] extended) => Color(extended) is >= FIRST_BUDS3_PRO_COLOR and <= LAST_BUDS3_PRO_COLOR;

    private static int Color(byte[] extended) => extended[AT_COLOR] | extended[AT_COLOR + 1] << 8;

    // Plain steps: GalaxyBudsClient names them -2 to +2, but this pair stood at the second of the three it has without the extra high sound.
    private static readonly Words[] CUSTOM_VOLUMES = [new("1", "1"), new("2", "2"), new("3", "3"), new("4", "4"), new("5", "5")];
    // Buds3 Pro took 0 to 4 with the extra high ambient sound off (12-24); its phone app shows five steps without names.
    private static readonly Words[] BUDS3_PRO_AMBIENT_VOLUMES = CUSTOM_VOLUMES;
    private static readonly Words[] AMBIENT_VOLUMES = [new("Düşük", "Low"), new("Orta", "Medium"), new("Yüksek", "High"), new("Çok yüksek", "Extra high")];
    private static readonly Words[] HOLD_ACTIONS = [new("Sesli asistan", "Voice assistant"), new("Gürültü denetimi", "Noise control"), new("Ses düzeyi", "Volume"), new("Spotify", "Spotify")];
    private static readonly Words[] NOISE_CYCLES =
        [new("Engelleme ↔ Ortam sesi", "Cancelling ↔ Ambient"), new("Engelleme ↔ Kapalı", "Cancelling ↔ Off"), new("Ortam sesi ↔ Kapalı", "Ambient ↔ Off")];
    // Noise cancelling, ambient sound, off: the bits of one side in the status message, in the order the message that sets them has them.
    private static readonly byte[] NOISE_CYCLE_BITS = [0b110, 0b101, 0b011];
    private static readonly Words NEEDS_CUSTOM = new("Özelleştirme açıkken", "While customizing is on"),
        NEEDS_HOLD = new("Basılı tutma gürültü denetimindeyken", "While touch and hold is noise control");

    /// <summary>Every setting, in the order its page shows them.</summary>
    public static readonly BudsSetting[] ALL =
    [
        new(PAGE_NOISE, new("Ortam sesi düzeyi", "Ambient sound level"), e => IsBuds3Pro(e) ? BUDS3_PRO_AMBIENT_VOLUMES : AMBIENT_VOLUMES[..(e[AT_EXTRA_AMBIENT] == 1 ? 4 : 3)], e => e[AT_AMBIENT_VOLUME],
            (_, value) => [new(SET_AMBIENT_VOLUME, [(byte)value])]) { Buds3Pro = true, Shape = SettingShape.Slider, Hint = new("Çevreyi ne kadar duyacağınız", "How much of your surroundings you hear") },
        // Seen on 12-10: the earbuds turn the customized ambient sound on with it.
        new(PAGE_NOISE, new("Çok yüksek ortam sesi", "Extra high ambient sound"), null, e => e[AT_EXTRA_AMBIENT], ExtraAmbient)
            { Hint = new("Bir kademe daha ekler, özelleştirmeyi de açar", "Adds one more step and turns customizing on") },
        Switch(PAGE_NOISE, new("Tek kulaklıkla gürültü denetimi", "Noise control with one earbud"), AT_ONE_EARBUD_NOISE, SET_ONE_EARBUD_NOISE)
            with { Hint = new("Kapalıyken iki kulaklık da takılı olmalı", "While off, both earbuds have to be worn") },
        Switch(PAGE_NOISE, new("Konuşmayı algıla", "Detect conversations"), AT_CONVERSATIONS, SET_CONVERSATIONS, startsGroup: true)
            with { Buds3Pro = true, Hint = new("Konuşunca ortam sesini açar, müziği kısar", "Speaking turns ambient sound on and the music down") },
        new(PAGE_NOISE, new("Konuşma bitince", "After the conversation"), _ => [new("5 sn", "5 s"), new("10 sn", "10 s"), new("15 sn", "15 s")], e => e[AT_CONVERSATION_SECONDS],
            (_, value) => [new(SET_CONVERSATION_SECONDS, [(byte)value])], e => e[AT_CONVERSATIONS] == 1)
            { Shape = SettingShape.Chips, Needs = new("Konuşmayı algıla açıkken", "While detecting conversations") },

        List(PAGE_SOUND, new("Ekolayzer", "Equalizer"),
            [new("Normal", "Normal"), new("Bas", "Bass"), new("Yumuşak", "Soft"), new("Dinamik", "Dynamic"), new("Net", "Clear"), new("Tiz", "Treble")],
            [0, 1, 2, 3, 4, 5], e => e[AT_EQUALIZER], (_, value) => [new(SET_EQUALIZER, [value])]) with { Buds3Pro = true, Shape = SettingShape.Chips },
        // Five steps of the 0 (all left) to 32 (all right) the earbuds take; more stops if anyone needs the steps between.
        List(PAGE_SOUND, new("Ses dengesi", "Sound balance"),
            [new("Sol", "Left"), new("Hafif sol", "Slightly left"), new("Orta", "Center"), new("Hafif sağ", "Slightly right"), new("Sağ", "Right")],
            [8, 12, 16, 20, 24], e => e[AT_BALANCE], (_, value) => [new(SET_BALANCE, [value])])
            with { Buds3Pro = true, Shape = SettingShape.Slider, Hint = new("Sesi sola ya da sağa kaydırır", "Moves the sound to the left or the right") },
        new(PAGE_SOUND, new("Ortam sesini özelleştir", "Customize ambient sound"), null, e => e[AT_CUSTOM_AMBIENT],
            (e, on) => [CustomAmbient(e,on, e[AT_CUSTOM_VOLUMES] >> 4, e[AT_CUSTOM_VOLUMES] & 15, e[AT_CUSTOM_TONE])], StartsGroup: true)
            { Hint = new("Her kulak için ayrı düzey ve ton", "A level for each ear, and a tone") },
        new(PAGE_SOUND, new("Sol kulaklık", "Left earbud"), CustomVolumes, e => e[AT_CUSTOM_VOLUMES] >> 4,
            (e, value) => [CustomAmbient(e,1, value, e[AT_CUSTOM_VOLUMES] & 15, e[AT_CUSTOM_TONE])], e => e[AT_CUSTOM_AMBIENT] == 1) { Shape = SettingShape.Slider, Needs = NEEDS_CUSTOM },
        new(PAGE_SOUND, new("Sağ kulaklık", "Right earbud"), CustomVolumes, e => e[AT_CUSTOM_VOLUMES] & 15,
            (e, value) => [CustomAmbient(e,1, e[AT_CUSTOM_VOLUMES] >> 4, value, e[AT_CUSTOM_TONE])], e => e[AT_CUSTOM_AMBIENT] == 1) { Shape = SettingShape.Slider, Needs = NEEDS_CUSTOM },
        new(PAGE_SOUND, new("Ton", "Tone"),
            _ => [new("Yumuşak +2", "Soft +2"), new("Yumuşak +1", "Soft +1"), new("Nötr", "Neutral"), new("Net +1", "Clear +1"), new("Net +2", "Clear +2")],
            e => e[AT_CUSTOM_TONE], (e, value) => [CustomAmbient(e,1, e[AT_CUSTOM_VOLUMES] >> 4, e[AT_CUSTOM_VOLUMES] & 15, value)], e => e[AT_CUSTOM_AMBIENT] == 1)
            { Shape = SettingShape.Slider, Needs = NEEDS_CUSTOM },

        new(PAGE_TOUCH, new("Dokunmaları engelle", "Block touches"), null, e => (e[AT_TOUCH] & TOUCH_UNLOCKED) == 0 ? 1 : 0,
            (e, on) => [new(SET_TOUCH, Touch(on == 1 ? e[AT_TOUCH] & ~TOUCH_UNLOCKED : e[AT_TOUCH] | TOUCH_UNLOCKED))])
            { Hint = new("Kulaklığa dokunmak hiçbir şey yapmaz", "Touching the earbuds does nothing") },
        Gesture(new("Tek dokunma", "Single tap"), TOUCH_SINGLE, 1, new("Çalar ya da duraklatır", "Plays or pauses")),
        Gesture(new("Çift dokunma", "Double tap"), TOUCH_DOUBLE, 2, new("Sonraki parça", "Next track")),
        Gesture(new("Üç kez dokunma", "Triple tap"), TOUCH_TRIPLE, 3, new("Önceki parça", "Previous track")),
        Gesture(new("Dokunup basılı tutma", "Touch and hold"), TOUCH_HOLD, HELD, new("Aşağıda seçtiğiniz işlem", "The action chosen below")),
        Gesture(new("Aramada çift dokunma", "Double tap in calls"), TOUCH_CALL_DOUBLE, 2, new("Yanıtlar ya da bitirir", "Answers or ends the call")),
        Gesture(new("Aramada basılı tutma", "Touch and hold in calls"), TOUCH_CALL_HOLD, HELD, new("Aramayı reddeder", "Declines the call")),
        Pinch(PAGE_TOUCH, new("Medya denetimleri", "Media controls"), TOUCH_MEDIA, new("Sıkıştırma parçayı, kaydırma sesi yönetir", "Pinching controls the track, swiping the volume")),
        Pinch(PAGE_TOUCH, new("Aramada sıkıştırma", "Pinch in calls"), TOUCH_CALL_DOUBLE, new("Yanıtlar ya da bitirir", "Answers or ends the call")),
        Pinch(PAGE_TOUCH, new("Aramada sıkıştırıp tutma", "Pinch and hold in calls"), TOUCH_CALL_HOLD, new("Aramayı reddeder", "Declines the call")),
        List(PAGE_TOUCH, new("Sol basılı tutma", "Left touch and hold"), HOLD_ACTIONS, [1, 2, 3, 4], e => e[AT_HOLD] >> 4,
            (e, value) => HoldActions(e, value, (byte)(e[AT_HOLD] & 15)), startsGroup: true),
        List(PAGE_TOUCH, new("Sağ basılı tutma", "Right touch and hold"), HOLD_ACTIONS, [1, 2, 3, 4], e => e[AT_HOLD] & 15,
            (e, value) => HoldActions(e, (byte)(e[AT_HOLD] >> 4), value)),
        List(PAGE_TOUCH, new("Sol mod geçişi", "Left switches"), NOISE_CYCLES, NOISE_CYCLE_BITS, e => (e[AT_NOISE_CYCLE] >> 4) & 7,
            (e, value) => [NoiseCycle(value, (byte)(e[AT_NOISE_CYCLE] & 7))], usable: e => e[AT_HOLD] >> 4 == HOLD_NOISE_CONTROL) with { Needs = NEEDS_HOLD },
        List(PAGE_TOUCH, new("Sağ mod geçişi", "Right switches"), NOISE_CYCLES, NOISE_CYCLE_BITS, e => e[AT_NOISE_CYCLE] & 7,
            (e, value) => [NoiseCycle((byte)((e[AT_NOISE_CYCLE] >> 4) & 7), value)], usable: e => (e[AT_HOLD] & 15) == HOLD_NOISE_CONTROL) with { Needs = NEEDS_HOLD },
        Switch(PAGE_TOUCH, new("Kenara çift dokunarak ses", "Volume by double tap on the edge"), AT_EDGE_DOUBLE_TAP, SET_EDGE_DOUBLE_TAP, startsGroup: true)
            with { Hint = new("Sol kulaklıkta kısar, sağda açar", "Down on the left earbud, up on the right") },

        Switch(PAGE_CALLS, new("Aramalarda ortam sesi", "Ambient sound during calls"), AT_SIDETONE, SET_SIDETONE)
            with { Buds3Pro = true, Hint = new("Arama sırasında kendi sesinizi daha net duyarsınız", "You hear your own voice more clearly on a call") },
        Switch(PAGE_CALLS, new("Aramada kulağa takmayı algıla", "In-ear detection for calls"), AT_CALL_PATH, SET_CALL_PATH, inverted: true)
            with { Buds3Pro = true, Hint = new("Arama, kulaklık takılı değilken cihazın hoparlöründen duyulur", "A call plays on the device's speaker while the earbuds are out") },
        Switch(PAGE_CALLS, new("Arama sesini netleştir", "Sharpen call sound"), AT_CLEAR_CALLS, SET_CLEAR_CALLS)
            with { Hint = new("Gürültülü yerde işe yarar, pili daha çok kullanır", "Helps where it is noisy, uses more battery") },

        Switch(PAGE_MORE, new("Bixby ile sesli uyandırma", "Bixby voice wake-up"), AT_VOICE_WAKE_UP, SET_VOICE_WAKE_UP)
            with { Hint = new("Seslenince Samsung telefonda Bixby açılır", "Calling it opens Bixby on a Samsung phone") },
        Switch(PAGE_MORE, new("Kulaklık çıkınca duraklat", "Pause when an earbud is out"), AT_PAUSE_MEDIA, SET_PAUSE_MEDIA)
            with { Buds2Pro = false, Buds3Pro = true, Hint = new("Geri takınca kaldığı yerden sürer", "Playing goes on once it is back in") },
        List(PAGE_MORE, new("Kulaklık ışıkları", "Earbud lights"), [new("Düzenli", "Steady"), new("Yanıp sönme", "Blinking"), new("Yavaşça yanma", "Fading")],
            [1, 2, 3], e => e[AT_LIGHT], (e, value) => [new(SET_TOUCH, StemTouch(e[AT_TOUCH], value))])
            with { Buds2Pro = false, Buds3Pro = true, Shape = SettingShape.Chips },
    ];

    /// <summary>
    /// The long status message as it is once the earbuds took a setting; they acknowledge a setting
    /// with the bytes it was sent with. Seen on 12-10 for the noise control, its switching modes, the
    /// customized ambient sound, its level, the balance, the touches and the edge double tap; the
    /// hold actions changed without an acknowledgement. The rest came from the open source untried.
    /// </summary>
    /// <returns><paramref name="extended"/> itself when nothing changes.</returns>
    public static byte[] Patch(byte[] extended, byte message, ReadOnlySpan<byte> sent)
    {
        byte[] e = (byte[])extended.Clone();
        int at = (message, sent.Length) switch
        {
            (SET_EQUALIZER, 1) => AT_EQUALIZER, (SET_NOISE, 1) => AT_NOISE, (SET_VOICE_WAKE_UP, 1) => AT_VOICE_WAKE_UP,
            (SET_AMBIENT_VOLUME, 1) => AT_AMBIENT_VOLUME, (SET_BALANCE, 1) => AT_BALANCE, (SET_CONVERSATIONS, 1) => AT_CONVERSATIONS,
            (SET_CONVERSATION_SECONDS, 1) => AT_CONVERSATION_SECONDS, (SET_ONE_EARBUD_NOISE, 1) => AT_ONE_EARBUD_NOISE, (SET_EDGE_DOUBLE_TAP, 1) => AT_EDGE_DOUBLE_TAP,
            (SET_SIDETONE, 1) => AT_SIDETONE, (SET_CALL_PATH, 1) => AT_CALL_PATH, (SET_CLEAR_CALLS, 1) => AT_CLEAR_CALLS, (SET_PAUSE_MEDIA, 1) => AT_PAUSE_MEDIA, (SET_EXTRA_AMBIENT, 1) => AT_EXTRA_AMBIENT,
            _ => -1,
        };
        if (at >= 0)
        {
            e[at] = sent[0];
            // Seen on 12-10: with it the earbuds turn the customized ambient sound on, both sides on the highest step.
            if (at == AT_EXTRA_AMBIENT && sent[0] == 1) (e[AT_CUSTOM_AMBIENT], e[AT_CUSTOM_VOLUMES]) = (1, HIGHEST_CUSTOM_VOLUMES);
        }
        else switch (message, sent.Length)
        {
            case (SET_TOUCH, 7):
                e[AT_TOUCH] = (byte)(sent[0] << 7 | sent[1] << 3 | sent[2] << 2 | sent[3] << 1 | sent[4] | sent[5] << 4 | sent[6] << 5);
                break;
            case (SET_TOUCH, BUDS3_PRO_TOUCH_LENGTH) when e.Length > AT_LIGHT:
                e[AT_TOUCH] = (byte)(sent[0] << 7 | sent[1] << 3 | sent[2] << 2 | sent[3] << 1 | sent[4] | sent[5] << 4 | sent[6] << 5 | sent[7] << 6);
                e[AT_LIGHT] = sent[8];
                break;
            case (SET_HOLD, 2):
                e[AT_HOLD] = (byte)(sent[0] << 4 | sent[1]);
                break;
            case (SET_NOISE_CYCLE, 6):
                e[AT_NOISE_CYCLE] = (byte)(sent[0] << 6 | sent[1] << 5 | sent[2] << 4 | sent[3] << 2 | sent[4] << 1 | sent[5]);
                break;
            case (SET_CUSTOM_AMBIENT, 6):
                (e[AT_CUSTOM_AMBIENT], e[AT_CUSTOM_VOLUMES], e[AT_CUSTOM_TONE]) = (sent[0], (byte)(sent[1] << 4 | sent[2]), sent[3]);
                sent[4..].CopyTo(e.AsSpan(AT_CUSTOM_REST));
                break;
        }
        return e.AsSpan().SequenceEqual(extended) ? extended : e;
    }

    /// <summary>
    /// Whether the earbuds keep noise control with one earbud out of the ear. Seen on 12-10: while
    /// they do not, taking one out turned the noise control off until it was back in.
    /// </summary>
    public static bool KeepsNoiseWithOneEarbud(byte[] extended) => extended[AT_ONE_EARBUD_NOISE] == 1;

    /// <summary>
    /// Whether ambient sound stays on with one earbud out of the ear. Buds3 Pro kept it, and went from noise
    /// cancelling to it, with the setting for one earbud off and on alike (12-24, one was taken out five times); that setting is not offered for them.
    /// </summary>
    public static bool KeepsAmbientWithOneEarbud(byte[] extended) => IsBuds3Pro(extended) || KeepsNoiseWithOneEarbud(extended);

    private static BudsSetting Switch(int page, Words label, int at, byte message, bool inverted = false, bool startsGroup = false) =>
        new(page, label, null, e => (e[at] == 1) != inverted ? 1 : 0, (_, on) => [new(message, [(byte)((on == 1) != inverted ? 1 : 0)])], StartsGroup: startsGroup);

    /// <summary>A setting whose values are not simply 0, 1, 2: <paramref name="raw"/> has what the earbuds call each.</summary>
    private static BudsSetting List(int page, Words label, Words[] values, byte[] raw, Func<byte[], int> get, Func<byte[], byte, SettingMessage[]> set,
        Func<byte[], bool>? usable = null, bool startsGroup = false) =>
        new(page, label, _ => values, e => Array.IndexOf(raw, (byte)get(e)), (e, index) => set(e, raw[index]), usable, startsGroup);

    private static BudsSetting Gesture(Words label, int bit, int taps, Words hint) =>
        new(PAGE_TOUCH, label, null, e => (e[AT_TOUCH] & bit) != 0 ? 1 : 0, (e, on) => [new(SET_TOUCH, Touch(on == 1 ? e[AT_TOUCH] | bit : e[AT_TOUCH] & ~bit))])
            { Hint = hint, Half = true, Taps = taps };

    /// <summary>The touch byte of the status message as the message that sets it wants it: one byte per bit.</summary>
    private static byte[] Touch(int bits) => [.. new[] { TOUCH_UNLOCKED, TOUCH_SINGLE, TOUCH_DOUBLE, TOUCH_TRIPLE, TOUCH_HOLD, TOUCH_CALL_DOUBLE, TOUCH_CALL_HOLD }
        .Select(bit => (byte)((bits & bit) != 0 ? 1 : 0))];

    private static BudsSetting Pinch(int page, Words label, int bits, Words hint) =>
        new(page, label, null, e => (e[AT_TOUCH] & bits) == bits ? 1 : 0, (e, on) => [new(SET_TOUCH, StemTouch(on == 1 ? e[AT_TOUCH] | bits : e[AT_TOUCH] & ~bits, e[AT_LIGHT]))])
            { Hint = hint, Buds2Pro = false, Buds3Pro = true };

    /// <summary>
    /// The same message as Buds3 Pro take it: the swipe, the style of the lights and a last byte that was
    /// always 0 follow. On 12-24 the phone app changed each of them and the earbuds acknowledged these bytes.
    /// </summary>
    private static byte[] StemTouch(int bits, byte light) => [.. Touch(bits), (byte)((bits & TOUCH_SWIPE) != 0 ? 1 : 0), light, 0];

    // The two highest steps exist only with the extra high ambient sound on, as in GalaxyBudsClient.
    private static Words[] CustomVolumes(byte[] e) => CUSTOM_VOLUMES[..(e[AT_EXTRA_AMBIENT] == 1 ? CUSTOM_VOLUMES.Length : HIGHEST_CUSTOM_VOLUME_WITHOUT_EXTRA + 1)];

    /// <summary>
    /// Switched off, nothing may stay on a step that exists only while it is on: the earbuds leave the
    /// level and the customized steps where they were (seen on 12-10).
    /// </summary>
    private static SettingMessage[] ExtraAmbient(byte[] e, int on)
    {
        if (on == 1) return [new(SET_EXTRA_AMBIENT, [1])];
        int left = e[AT_CUSTOM_VOLUMES] >> 4, right = e[AT_CUSTOM_VOLUMES] & 15;
        return
        [
            .. e[AT_AMBIENT_VOLUME] >= EXTRA_AMBIENT_VOLUME ? (SettingMessage[])[new(SET_AMBIENT_VOLUME, [EXTRA_AMBIENT_VOLUME - 1])] : [],
            .. Math.Max(left, right) > HIGHEST_CUSTOM_VOLUME_WITHOUT_EXTRA
                ? (SettingMessage[])[CustomAmbient(e, e[AT_CUSTOM_AMBIENT], Math.Min(left, HIGHEST_CUSTOM_VOLUME_WITHOUT_EXTRA), Math.Min(right, HIGHEST_CUSTOM_VOLUME_WITHOUT_EXTRA), e[AT_CUSTOM_TONE])] : [],
            new(SET_EXTRA_AMBIENT, [0]),
        ];
    }

    // Two more values follow the tone, kept as they are. GalaxyBudsClient sends the message without
    // them; sent so on 12-10, this pair's status message had two stray bytes in their place afterwards.
    private static SettingMessage CustomAmbient(byte[] e, int on, int left, int right, int tone) =>
        new(SET_CUSTOM_AMBIENT, [(byte)on, (byte)left, (byte)right, (byte)tone, e[AT_CUSTOM_REST], e[AT_CUSTOM_REST + 1]]);

    // GalaxyBudsClient sends the modes again whenever a side is set to switch them.
    private static SettingMessage[] HoldActions(byte[] e, byte left, byte right) => left == HOLD_NOISE_CONTROL || right == HOLD_NOISE_CONTROL
        ? [new(SET_HOLD, [left, right]), NoiseCycle((byte)((e[AT_NOISE_CYCLE] >> 4) & 7), (byte)(e[AT_NOISE_CYCLE] & 7))] : [new(SET_HOLD, [left, right])];

    private static SettingMessage NoiseCycle(byte left, byte right) =>
        new(SET_NOISE_CYCLE, [(byte)(left >> 2 & 1), (byte)(left >> 1 & 1), (byte)(left & 1), (byte)(right >> 2 & 1), (byte)(right >> 1 & 1), (byte)(right & 1)]);
}
