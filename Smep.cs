namespace BudsSwitch;

/// <summary>What the earbuds report about this PC in a state frame.</summary>
/// <param name="AutoSwitchVersion">The auto switch flag the earbuds hold for this PC; 2 means enabled.</param>
/// <param name="OwnsAudio">Whether the earbuds are currently playing this PC's audio.</param>
/// <param name="Account">The account value the earbuds hold for this PC; 0 when they hold none.</param>
/// <param name="OtherAccount">The account value of a device connected alongside; 0 when there is none.</param>
/// <param name="OwnerId">What that device's record holds next to its account value: the id the earbuds broadcast for phones, see <see cref="Nearby"/>.</param>
internal readonly record struct HostState(int AutoSwitchVersion, bool OwnsAudio, int Account = 0, int OtherAccount = 0, int OwnerId = 0);

/// <summary>
/// The earbuds' other serial channel, the one their own app changes settings on: the SMEP frame with
/// other markers and a message number where SMEP has its id. Numbers and layouts are GalaxyBudsClient's.
/// </summary>
internal static class SettingsChannel
{
    public static readonly Guid SERVICE_UUID = new("2e73a4ad-332d-41fc-90e2-16bef06523f2");
    public const byte FRAME_START = 0xFD, FRAME_END = 0xDD;

    public const byte MSG_STATUS = 96, MSG_EXTENDED_STATUS = 97;
    /// <summary>The fit test: 1 starts it, 0 ends it; its result comes as a message of its own, a 0 to 2 for each earbud.</summary>
    public const byte MSG_FIT_TEST = 157, MSG_FIT_RESULT = 158;
    /// <summary>
    /// The search sound. The start is the plain one, not the one GalaxyBudsClient sends this model to
    /// ring an earbud that is worn too; this pair acknowledged both the start and the stop on 12-10.
    /// The earbuds send the stop themselves when they end the sound.
    /// </summary>
    public const byte MSG_FIND_START = 160, MSG_FIND_STOP = 161;
    /// <summary>
    /// Tells the earbuds which class of device this is. They never keep two devices of the "computer"
    /// class connected together, so a PC that wants to stay next to another PC says "phone". Firmware
    /// R510XXU0AZD1 also treats the message as a request for the sound; sent only while this PC is the
    /// one connected device. On 12-11 two PCs stayed connected and the sound switched between them.
    /// </summary>
    public const byte MSG_DEVICE_CLASS = 113, CLASS_PHONE = 2;
    private const int MAX_PERCENT = 100;
    // One bit each while it charges, in the last byte of the short status message and, from this
    // revision on, at this place in the long one. Seen on 12-10; the case's bit went out when its lid closed.
    private const int CHARGING_LEFT = 0x10, CHARGING_RIGHT = 0x04, CHARGING_CASE = 0x01, EXTENDED_CHARGING_AT = 43, EXTENDED_CHARGING_REVISION = 11;

    public static byte[] Frame(byte message, ReadOnlySpan<byte> payload) => Smep.Build(FRAME_START, FRAME_END, [message], payload);

    public static byte Message(ReadOnlySpan<byte> frame) => frame[3];

    public static byte NoiseValue(NoiseControl mode) =>
        (byte)(mode switch { NoiseControl.NoiseCancelling => 1, NoiseControl.Ambient => 2, NoiseControl.Adaptive => 3, _ => 0 });

    /// <summary>The only messages this app sends on the channel: settings, the search sound and the fit test.</summary>
    public static bool MaySend(byte message, ReadOnlySpan<byte> payload) =>
        BudsSetting.Sets(message, payload.Length) || (message == MSG_FIT_TEST && payload.Length == 1) || (message is MSG_FIND_START or MSG_FIND_STOP && payload.Length == 0);

    /// <summary>
    /// What is known once a message has gone out. A setting shows at once and waits for the earbuds'
    /// answer; one they never answer counts as taken.
    /// </summary>
    public static BudsSettings Sent(BudsSettings known, byte message, ReadOnlySpan<byte> payload) => message switch
    {
        MSG_FIND_START => known with { Finding = true },
        MSG_FIND_STOP => known with { Finding = false },
        MSG_FIT_TEST => known with { Fitting = payload[0] == 1, Fit = payload[0] == 1 ? null : known.Fit },
        _ when !BudsSetting.Knows(known.Confirmed) => known,
        _ when !BudsSetting.IsAnswered(message) => known with { Confirmed = BudsSetting.Patch(known.Confirmed!, message, payload), Unanswered = false },
        _ => known with { Pending = [.. known.Pending, new(message, payload.ToArray())], Unanswered = false },
    };

    /// <summary>What is known once the earbuds have left every sent setting unanswered for too long: those settings are back where they were.</summary>
    public static BudsSettings Expired(BudsSettings known) => known.Pending.Length == 0 ? known : known with { Pending = [], Unanswered = true };

    public static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> frame) => frame[4..^3];

    /// <summary>The earbuds took a setting: it is confirmed, and no longer waited for if it was sent from here.</summary>
    private static BudsSettings Answered(BudsSettings known, byte message, ReadOnlySpan<byte> bytes)
    {
        byte[] confirmed = BudsSetting.Patch(known.Confirmed!, message, bytes);
        int waiting = -1;
        for (int i = 0; i < known.Pending.Length && waiting < 0; i++)
            if (known.Pending[i].Message == message && bytes.SequenceEqual(known.Pending[i].Payload)) waiting = i;
        return waiting < 0 && confirmed == known.Confirmed ? known
            : known with { Confirmed = confirmed, Pending = waiting < 0 ? known.Pending : [.. known.Pending[..waiting], .. known.Pending[(waiting + 1)..]] };
    }

    /// <summary>Takes in a message from the earbuds.</summary>
    /// <returns>What is known after it; a value equal to <paramref name="known"/> when the message says nothing new.</returns>
    public static BudsSettings Read(BudsSettings known, byte message, ReadOnlySpan<byte> payload)
    {
        switch (message)
        {
            // The acknowledgement of a setting repeats its message; the long status message itself comes only now and then.
            case BudsSetting.ACKNOWLEDGED when payload.Length > 1 && BudsSetting.Knows(known.Confirmed):
                return Answered(known, payload[0], payload[1..]);
            // The extra high ambient sound is answered with its own message in place of an acknowledgement.
            case var _ when BudsSetting.Sets(message, payload.Length) && BudsSetting.Knows(known.Confirmed):
                return Answered(known, message, payload);
            case MSG_FIND_STOP:
                return known with { Finding = false };
            case MSG_FIT_RESULT when payload.Length >= 2:
                return known with { Fit = (payload[0], payload[1]), Fitting = false };
        }
        // The places and then the case; the long message has one more byte before them.
        int at = message switch { MSG_STATUS => 5, MSG_EXTENDED_STATUS => 6, _ => -1 };
        if (at < 0 || payload.Length < at + 3) return known;
        int level = payload[at + 1];
        // Worn earbuds kept sending the case's last level in one message and 0 in the other; they know it only from inside the case.
        bool inCase = BudsProperties.IsInCase(payload[at] >> 4) || BudsProperties.IsInCase(payload[at] & 15);
        BudsSettings read = known with { CaseBattery = inCase && level is >= 1 and <= MAX_PERCENT ? level : inCase ? known.CaseBattery : null };
        // What was sent since stays shown on top of it: the message may have been on its way before the earbuds took that.
        if (message == MSG_EXTENDED_STATUS)
            read = read with { Confirmed = known.Confirmed is { } same && payload.SequenceEqual(same) ? same : payload.ToArray(), Unanswered = false };
        int charging = message == MSG_STATUS ? payload[at + 2]
            : payload.Length > EXTENDED_CHARGING_AT && payload[0] >= EXTENDED_CHARGING_REVISION ? payload[EXTENDED_CHARGING_AT] : -1;
        return charging < 0 ? read : read with
        {
            ChargingLeft = (charging & CHARGING_LEFT) != 0, ChargingRight = (charging & CHARGING_RIGHT) != 0, ChargingCase = (charging & CHARGING_CASE) != 0,
        };
    }
}

/// <summary>What the earbuds last said on their settings channel.</summary>
/// <param name="Confirmed">The long status message, which holds every setting, as the earbuds last confirmed it; null until it has come.</param>
/// <param name="CaseBattery">The charging case's level; null while no earbud is in the case.</param>
/// <param name="Finding">The earbuds are playing their search sound.</param>
/// <param name="Fit">The last fit test's result for the left and the right earbud, a FIT value each; null before the first test.</param>
/// <param name="Fitting">A fit test is running.</param>
internal sealed record BudsSettings(byte[]? Confirmed = null, int? CaseBattery = null, bool ChargingLeft = false, bool ChargingRight = false, bool ChargingCase = false,
    bool Finding = false, (int Left, int Right)? Fit = null, bool Fitting = false)
{
    public const int FIT_LOOSE = 0, FIT_GOOD = 1;

    /// <summary>The settings sent from here that the earbuds have not answered yet, oldest first.</summary>
    public SettingMessage[] Pending { get; init; } = [];

    /// <summary>The earbuds left a sent setting unanswered; said until the next one is sent or their next long status message comes.</summary>
    public bool Unanswered { get; init; }

    /// <summary>
    /// The long status message as it is shown: what the earbuds confirmed, with what was sent since
    /// on top. Never kept on its own, so an answer that comes late or twice cannot undo a newer change.
    /// </summary>
    public byte[]? Extended => Confirmed is null ? null : Pending.Aggregate(Confirmed, (shown, sent) => BudsSetting.Patch(shown, sent.Message, sent.Payload));

    /// <summary>Whether a setting's message is waiting for the earbuds' answer.</summary>
    public bool Awaits(byte message) => Array.Exists(Pending, sent => sent.Message == message);
}

/// <summary>What the earbuds do with the sound around the wearer. Buds2 Pro have no adaptive mode.</summary>
internal enum NoiseControl { Off, Ambient, NoiseCancelling, Adaptive }

/// <summary>Values the earbuds report in property frames. Null until the earbuds have sent them.</summary>
internal sealed class BudsProperties
{
    public int? BatteryLeft { get; private set; }
    public int? BatteryRight { get; private set; }
    public int? ConnectedDevices { get; private set; }

    /// <summary>Where each earbud is: one of the PLACE values, or a number nobody has seen yet.</summary>
    public int? PlaceLeft { get; private set; }
    public int? PlaceRight { get; private set; }

    /// <summary>Null until the earbuds have said which of their noise controls is on.</summary>
    public NoiseControl? Noise => (_noiseCancelling, _ambient, _adaptive) switch
    {
        (null, null, null) => null,
        (true, _, _) => NoiseControl.NoiseCancelling,
        (_, true, _) => NoiseControl.Ambient,
        (_, _, true) => NoiseControl.Adaptive,
        _ => NoiseControl.Off,
    };

    // Seen on 12-10. 3 came from an earbud charging in the open case, 4 only in the second before the lid closed;
    // an earbud laid into the case without sitting on its contacts still said 2.
    public const int PLACE_IN_EAR = 1, PLACE_OUT = 2, PLACE_IN_OPEN_CASE = 3, PLACE_IN_CASE = 4;

    public static bool IsInCase(int? place) => place is PLACE_IN_OPEN_CASE or PLACE_IN_CASE;

    private bool? _noiseCancelling, _ambient, _adaptive;

    private const int PROPERTY_PLACE_LEFT = 0x0206;
    private const int PROPERTY_PLACE_RIGHT = 0x0207;
    // Seen on 12-10: the phone switching to noise cancelling sends cancelling 1 with ambient 0, switching back the reverse.
    private const int PROPERTY_NOISE_CANCELLING = 0x020C;
    private const int PROPERTY_AMBIENT = 0x020D;
    // Seen on Buds3 Pro on 12-24: picking adaptive on the phone sends this as 1 with the two above 0, leaving it sends 0.
    private const int PROPERTY_ADAPTIVE = 0x022F;
    private const int PROPERTY_BATTERY_LEFT = 0x0208;
    private const int PROPERTY_BATTERY_RIGHT = 0x0209;
    private const int PROPERTY_CONNECTED_DEVICES = 0x021F;
    private const int MAX_BATTERY_PERCENT = 100;

    /// <summary>Stores one reported property and returns whether a known value changed.</summary>
    public bool Set(int id, byte value)
    {
        // What an earbud that is not there (in the closed case, out of reach) reports has not been
        // captured. 0 is taken as "not there": an earbud at 0 % has switched itself off anyway,
        // and a warning about an earbud nobody is wearing would be a false alarm.
        int? level = value == 0 ? null : value;
        switch (id)
        {
            case PROPERTY_BATTERY_LEFT when value <= MAX_BATTERY_PERCENT && level != BatteryLeft:
                BatteryLeft = level;
                return true;
            case PROPERTY_BATTERY_RIGHT when value <= MAX_BATTERY_PERCENT && level != BatteryRight:
                BatteryRight = level;
                return true;
            case PROPERTY_CONNECTED_DEVICES when value != ConnectedDevices:
                ConnectedDevices = value;
                return true;
            case PROPERTY_PLACE_LEFT when value != PlaceLeft:
                PlaceLeft = value;
                return true;
            case PROPERTY_PLACE_RIGHT when value != PlaceRight:
                PlaceRight = value;
                return true;
            case PROPERTY_NOISE_CANCELLING when (value != 0) != _noiseCancelling:
                _noiseCancelling = value != 0;
                return true;
            case PROPERTY_AMBIENT when (value != 0) != _ambient:
                _ambient = value != 0;
                return true;
            case PROPERTY_ADAPTIVE when (value != 0) != _adaptive:
                _adaptive = value != 0;
                return true;
            default:
                return false;
        }
    }
}

/// <summary>
/// Reads the frames Galaxy Buds send on their SMEP channel (SPPSERVICE4) and holds the two frames
/// this app sends. Frame layout: FC | length (2 bytes, low 10 bits) | id | type | payload | CRC16 | CC.
/// The layout of state frames was worked out from captures of Buds2 Pro; see docs/PROTOCOL.md.
/// </summary>
internal static class Smep
{
    public static readonly Guid SERVICE_UUID = new("f8620674-a1ed-41ab-a8b9-de9ad655729d");

    /// <summary>Flag value that makes the earbuds keep this PC connected next to a phone.</summary>
    public const int AUTO_SWITCH_ENABLED = 2;

    /// <summary>
    /// The only frame this app sends that changes anything in the earbuds: MDE_VERSION with the flag
    /// set to 2, without the account fields. Source: timschneeb/GalaxyBudsClient pull request 729.
    /// </summary>
    public static ReadOnlySpan<byte> EnableAutoSwitchFrame =>
        [0xFC, 0x0B, 0x00, 0x01, 0x43, 0x04, 0x03, 0x04, 0x00, 0x00, 0x0B, 0x02, 0x1E, 0xAF, 0xCC];

    /// <summary>
    /// Asks the earbuds for their current values (battery and the like), so that these are known
    /// right after the app starts instead of at the earbuds' next report. It changes nothing in them.
    /// </summary>
    public static readonly byte[] ReadStatesFrame = Frame(TYPE_READ_PROPERTY, [0x00, 0x02]);

    private const byte FRAME_START = 0xFC;
    private const byte FRAME_END = 0xCC;
    private const int LENGTH_MASK = 0x3FF;
    // In the second length byte: the frame is one piece of a longer message.
    private const int FRAGMENT_BIT = 0x20;
    private const int FRAME_OVERHEAD = 4;
    private const int MIN_FRAME_LENGTH = 7;
    private const byte ID_SMEP = 0x01;
    private const byte TYPE_READ_PROPERTY = 0x44;
    private const byte TYPE_NOTIFY_PROPERTY = 0x45;
    private const byte TYPE_SET = 0x43;
    private const int FIRST_RECORD_OFFSET = 19;
    private const int RECORD_LENGTH = 30;
    private const int ACCOUNT_OFFSET = 19;
    private const int OWNER_ID_OFFSET = 16;
    // The firmware only asks that this is not 0.
    private const byte ACCOUNT_SELECTOR = 1;

    /// <summary>Wraps a message of the given type in a frame.</summary>
    public static byte[] Frame(byte type, ReadOnlySpan<byte> payload) => Build(FRAME_START, FRAME_END, [ID_SMEP, type], payload);

    /// <summary>Start marker, length, head and payload, CRC16 over those two, end marker.</summary>
    public static byte[] Build(byte startMarker, byte endMarker, ReadOnlySpan<byte> head, ReadOnlySpan<byte> payload)
    {
        int length = head.Length + payload.Length + 2;
        byte[] frame = new byte[length + FRAME_OVERHEAD];
        (frame[0], frame[1], frame[2]) = (startMarker, (byte)length, (byte)(length >> 8));
        head.CopyTo(frame.AsSpan(3));
        payload.CopyTo(frame.AsSpan(3 + head.Length));
        int crc = Crc(frame.AsSpan()[3..^3]);
        (frame[^3], frame[^2], frame[^1]) = ((byte)crc, (byte)(crc >> 8), endMarker);
        return frame;
    }

    /// <summary>Removes every complete, intact frame from the front of the receive buffer.</summary>
    /// <param name="buffer">Bytes received so far; an incomplete frame at the end is left in place.</param>
    /// <returns>The frames in the order they arrived.</returns>
    public static List<byte[]> TakeFrames(List<byte> buffer, byte startMarker = FRAME_START, byte endMarker = FRAME_END)
    {
        var frames = new List<byte[]>();
        while (true)
        {
            int start = buffer.IndexOf(startMarker);
            if (start < 0)
            {
                buffer.Clear();
                break;
            }
            buffer.RemoveRange(0, start);
            if (buffer.Count < FRAME_OVERHEAD) break;

            int total = ((buffer[1] | (buffer[2] << 8)) & LENGTH_MASK) + FRAME_OVERHEAD;
            if (total >= MIN_FRAME_LENGTH && buffer.Count < total) break;

            byte[] frame = buffer.GetRange(0, Math.Min(total, buffer.Count)).ToArray();
            if (IsIntact(frame, startMarker, endMarker))
            {
                frames.Add(frame);
                buffer.RemoveRange(0, total);
            }
            else
            {
                // Not a frame start after all; look for the next one.
                buffer.RemoveAt(0);
            }
        }
        return frames;
    }

    /// <summary>Checks the end marker and the CRC16 (CCITT, start value 0) over id, type and payload.</summary>
    public static bool IsIntact(ReadOnlySpan<byte> frame, byte startMarker = FRAME_START, byte endMarker = FRAME_END)
    {
        if (frame.Length < MIN_FRAME_LENGTH || frame[0] != startMarker || frame[^1] != endMarker) return false;
        return Crc(frame[3..^3]) == (frame[^3] | (frame[^2] << 8));
    }

    private static int Crc(ReadOnlySpan<byte> bytes)
    {
        int crc = 0;
        foreach (byte b in bytes)
        {
            crc ^= b << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x1021) & 0xFFFF : (crc << 1) & 0xFFFF;
        }
        return crc;
    }

    /// <summary>Reads this PC's entry out of a state frame.</summary>
    /// <param name="frame">A complete frame from <see cref="TakeFrames"/>.</param>
    /// <param name="hostAddressTail">The last two bytes of this PC's Bluetooth address.</param>
    /// <param name="state">The flag and audio ownership the earbuds report for this PC.</param>
    /// <returns>False when the frame is not a state frame or does not list this PC.</returns>
    public static bool TryReadHostState(ReadOnlySpan<byte> frame, ushort hostAddressTail, out HostState state)
    {
        state = default;
        if (!IsState(frame) || frame.Length <= FIRST_RECORD_OFFSET) return false;

        int frameVersion = frame[11];
        int audioOwnerIndex = frame[12];
        // One 30-byte record per connected device: FF FF FF FF | address tail | index | flag | ...
        bool listed = false;
        int otherAccount = 0, ownerId = 0;
        for (int p = FIRST_RECORD_OFFSET; p + 7 < frame.Length && frame[p] == 0xFF && frame[p + 3] == 0xFF; p += RECORD_LENGTH)
        {
            int account = p + ACCOUNT_OFFSET + 1 < frame.Length ? (frame[p + ACCOUNT_OFFSET + 1] << 8) | frame[p + ACCOUNT_OFFSET] : 0;
            if (((frame[p + 4] << 8) | frame[p + 5]) != hostAddressTail)
            {
                if (account == 0) continue;
                otherAccount = account;
                // A PC that copied a phone's account value has no id (12-11); the last phone's is kept.
                if (((frame[p + OWNER_ID_OFFSET + 1] << 8) | frame[p + OWNER_ID_OFFSET]) is not 0 and var id) ownerId = id;
                continue;
            }
            // The flag counts as set only when both the frame header and this PC's own record say so.
            state = new HostState(Math.Min(frameVersion, frame[p + 7]), audioOwnerIndex == frame[p + 6], account);
            listed = true;
        }
        state = state with { OtherAccount = otherAccount, OwnerId = ownerId };
        return listed;
    }

    /// <summary>
    /// Enables auto switch like <see cref="EnableAutoSwitchFrame"/> and also gives this PC the account
    /// value of a device connected alongside. The earbuds keep two devices of the "phone" class
    /// together only when both hold the same value. Source: reading firmware R510XXU0AZD1.
    /// </summary>
    /// <param name="account">A value from <see cref="HostState.OtherAccount"/>.</param>
    public static byte[] AccountFrame(int account) =>
        Frame(TYPE_SET, [0x04, 0x03, 0x07, 0x00, 0x00, 0x0B, AUTO_SWITCH_ENABLED, ACCOUNT_SELECTOR, (byte)(account >> 8), (byte)account]);

    /// <summary>
    /// Reads a property frame (id, length, value triples) into <paramref name="properties"/>: one the
    /// earbuds send by themselves, or their answer to <see cref="ReadStatesFrame"/>.
    /// </summary>
    /// <returns>Whether any known value changed.</returns>
    public static bool ReadProperties(ReadOnlySpan<byte> frame, BudsProperties properties)
    {
        bool changed = false;
        int end = frame.Length - 3;
        for (int i = FirstProperty(frame); i + 3 < end; i += 3 + frame[i + 2])
        {
            if (frame[i + 2] == 1) changed |= properties.Set(frame[i] | (frame[i + 1] << 8), frame[i + 3]);
        }
        return changed;
    }

    /// <summary>
    /// A frame in a few words for the log: each property as "id=value". Values longer than two bytes
    /// are names, addresses and serial numbers; only their length is given.
    /// </summary>
    public static string Describe(ReadOnlySpan<byte> frame)
    {
        var text = new System.Text.StringBuilder($"type {frame[4]:X2}, {frame.Length} bytes{((frame[2] & FRAGMENT_BIT) != 0 ? ", fragment" : "")}:");
        int end = frame.Length - 3;
        for (int i = FirstProperty(frame); i + 3 <= end; i += 3 + frame[i + 2])
        {
            int id = frame[i] | (frame[i + 1] << 8), length = frame[i + 2];
            text.Append(i + 3 + length > end ? $" {id:X4}:{length}!"
                : length == 1 ? $" {id:X4}={frame[i + 3]}"
                : length == 2 ? $" {id:X4}={frame[i + 3] | (frame[i + 4] << 8)}"
                : $" {id:X4}:{length}");
        }
        return text.ToString();
    }

    /// <summary>Where the properties start; past the end for a frame that holds none this app reads.</summary>
    private static int FirstProperty(ReadOnlySpan<byte> frame) =>
        // No piece of a split message has been captured; where its properties start is not known.
        IsState(frame) || frame.Length < 9 || frame[3] != ID_SMEP || (frame[2] & FRAGMENT_BIT) != 0 ? frame.Length
        : frame[4] == TYPE_NOTIFY_PROPERTY ? 5
        // An answer repeats the id that was asked for before the properties.
        : frame[4] == TYPE_READ_PROPERTY ? 7
        : frame.Length;

    private static bool IsNotify(ReadOnlySpan<byte> frame) =>
        frame.Length >= 9 && frame[3] == ID_SMEP && frame[4] == TYPE_NOTIFY_PROPERTY;

    private static bool IsState(ReadOnlySpan<byte> frame) =>
        IsNotify(frame) && frame[5] == 0x02 && frame[6] == 0x05 && frame[7] == 0x4C && frame[8] == 0x0B;
}
