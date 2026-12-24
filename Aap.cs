namespace BudsSwitch;

/// <summary>
/// The protocol AirPods speak with the device they are connected to, on a channel of their own (L2CAP,
/// PSM 0x1001); Apple's name for it is not public, the programs that read it call it AAP. Each packet
/// is one message. This app sends four of them and no others, see <see cref="MaySend"/>: the greeting
/// without which the headset says nothing, the host's features, the request to be told of changes,
/// and a listening mode. It reads the battery levels, where the earbuds are and the listening mode.
/// The layout is the work of LibrePods' authors (docs/AAP Definitions.md and the Linux and Android
/// sources there); nothing here is their code, and nothing here has met real AirPods.
/// </summary>
internal static class Aap
{
    public const ushort PSM = 0x1001;
    public const byte OPCODE_BATTERY = 0x04, OPCODE_EARS = 0x06, OPCODE_CONTROL = 0x09;
    public const byte CONTROL_LISTENING_MODE = 0x0D;
    private const byte OPCODE_NOTIFICATIONS = 0x0F, OPCODE_FEATURES = 0x4D;
    private const int OPCODE_OFFSET = 4, BODY_OFFSET = 6;

    /// <summary>The greeting. Until it has come the headset answers nothing.</summary>
    public static readonly byte[] Handshake = [0x00, 0x00, 0x04, 0x00, 0x01, 0x00, 0x02, 0x00, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>What the host can do, as LibrePods sends it. Without it AirPods Pro 2 do not take the adaptive mode.</summary>
    public static readonly byte[] Features = [0x04, 0x00, 0x04, 0x00, OPCODE_FEATURES, 0x00, 0xD7, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>Asks to be told of the battery, the ears and the settings, now and when they change.</summary>
    public static readonly byte[] Notifications = [0x04, 0x00, 0x04, 0x00, OPCODE_NOTIFICATIONS, 0x00, 0xFF, 0xFF, 0xFF, 0xFF];

    /// <summary>The message that asks for a listening mode; the headset answers with the mode it took.</summary>
    public static byte[] NoiseFrame(NoiseControl mode) => [0x04, 0x00, 0x04, 0x00, OPCODE_CONTROL, 0x00, CONTROL_LISTENING_MODE, ModeValue(mode), 0, 0, 0];

    /// <summary>The only messages this app sends to an Apple headset.</summary>
    public static bool MaySend(ReadOnlySpan<byte> frame) =>
        frame.SequenceEqual(Handshake) || frame.SequenceEqual(Features) || frame.SequenceEqual(Notifications)
        || (frame.Length == 11 && frame[..7].SequenceEqual(NoiseFrame(NoiseControl.Off).AsSpan(0, 7)) && frame[7] is >= 1 and <= 4 && frame[8..].IndexOfAnyExcept((byte)0) < 0);

    private static byte ModeValue(NoiseControl mode) =>
        (byte)(mode switch { NoiseControl.NoiseCancelling => 2, NoiseControl.Ambient => 3, NoiseControl.Adaptive => 4, _ => 1 });

    /// <summary>The listening mode a headset reports; null for a value that is not known.</summary>
    internal static NoiseControl? Mode(byte value) => value switch
    {
        1 => NoiseControl.Off,
        2 => NoiseControl.NoiseCancelling,
        3 => NoiseControl.Ambient,
        4 => NoiseControl.Adaptive,
        _ => null,
    };

    /// <summary>The models that have the adaptive mode: AirPods Pro 2 (both cases), AirPods Pro 3 and AirPods 4 with noise cancelling.</summary>
    public static bool HasAdaptive(ushort model) => model is 0x2014 or 0x2024 or 0x2027 or 0x201B;

    /// <summary>Whether a packet is a message of the protocol, and which.</summary>
    public static bool IsMessage(ReadOnlySpan<byte> packet, out byte opcode)
    {
        opcode = packet.Length >= BODY_OFFSET ? packet[OPCODE_OFFSET] : (byte)0;
        return packet.Length >= BODY_OFFSET && packet[0] == 0x04 && packet[1] == 0x00 && packet[2] == 0x04 && packet[3] == 0x00;
    }

    /// <summary>What follows a message's kind.</summary>
    public static ReadOnlySpan<byte> Body(ReadOnlySpan<byte> packet) => packet[BODY_OFFSET..];

    /// <summary>
    /// A packet for the log: its kind and its length, and for a setting its number and value. Never its
    /// bytes: some kinds carry serial numbers and the addresses of the wearer's other devices.
    /// </summary>
    public static string Describe(ReadOnlySpan<byte> packet) => !IsMessage(packet, out byte opcode) ? $"headset packet, {packet.Length} bytes"
        : opcode == OPCODE_CONTROL && packet.Length >= BODY_OFFSET + 2 ? $"headset setting {packet[BODY_OFFSET]:X2}: {packet[BODY_OFFSET + 1]:X2}"
        : $"headset message {opcode:X2}, {packet.Length} bytes";
}

/// <summary>What an Apple headset has said on its channel since it opened; values are null until it says them.</summary>
internal sealed class PodsState
{
    private const byte RIGHT = 0x02, LEFT = 0x04, CASE = 0x08, ONE_PIECE = 0x01;
    private const byte CHARGING = 0x01, DISCONNECTED = 0x04;
    private const int BATTERY_ENTRY_BYTES = 5;
    private const byte IN_EAR = 0, OUT = 1, IN_CASE = 2;

    // The ears are told of the earbud that holds the microphone and of the other one; which side that is
    // comes from the battery message, which names the one with the microphone first.
    private bool? _leftFirst;
    private bool _onePiece;
    private int _earFirst = -1, _earSecond = -1;

    public int? Left { get; private set; }
    public int? Right { get; private set; }
    public int? Case { get; private set; }
    public bool ChargingLeft { get; private set; }
    public bool ChargingRight { get; private set; }
    public bool ChargingCase { get; private set; }
    public NoiseControl? Noise { get; private set; }

    /// <summary>A <see cref="BudsProperties"/> PLACE value; the channel does not say whether the case is open.</summary>
    public int? PlaceLeft => Place(_onePiece || _leftFirst == true ? _earFirst : _leftFirst == false ? _earSecond : -1);
    public int? PlaceRight => Place(_onePiece || _leftFirst == false ? _earFirst : _leftFirst == true ? _earSecond : -1);

    /// <summary>Takes in one packet.</summary>
    /// <returns>Whether something that is shown changed.</returns>
    public bool Read(ReadOnlySpan<byte> packet)
    {
        if (!Aap.IsMessage(packet, out byte opcode)) return false;
        var before = (Left, Right, Case, ChargingLeft, ChargingRight, ChargingCase, Noise, PlaceLeft, PlaceRight);
        ReadOnlySpan<byte> body = Aap.Body(packet);
        switch (opcode)
        {
            case Aap.OPCODE_BATTERY when body.Length >= 1 && body.Length >= 1 + body[0] * BATTERY_ENTRY_BYTES:
                bool podSeen = false;
                for (int i = 0; i < body[0]; i++)
                {
                    ReadOnlySpan<byte> entry = body.Slice(1 + i * BATTERY_ENTRY_BYTES, BATTERY_ENTRY_BYTES);
                    // An earbud that is away, or a closed case, has no level to tell.
                    int? level = entry[3] != DISCONNECTED && entry[2] <= 100 ? entry[2] : null;
                    bool charging = entry[3] == CHARGING;
                    switch (entry[0])
                    {
                        case LEFT: (Left, ChargingLeft) = (level, charging); break;
                        case RIGHT: (Right, ChargingRight) = (level, charging); break;
                        case CASE: (Case, ChargingCase) = (level, charging); break;
                        case ONE_PIECE: (Left, Right, ChargingLeft, ChargingRight, _onePiece) = (level, level, charging, charging, true); break;
                    }
                    if (entry[0] is LEFT or RIGHT && !podSeen) (_leftFirst, podSeen) = (entry[0] == LEFT, true);
                }
                break;
            case Aap.OPCODE_EARS when body.Length >= 2:
                (_earFirst, _earSecond) = (body[0], body[1]);
                break;
            case Aap.OPCODE_CONTROL when body.Length >= 2 && body[0] == Aap.CONTROL_LISTENING_MODE && Aap.Mode(body[1]) is { } mode:
                Noise = mode;
                break;
        }
        return before != (Left, Right, Case, ChargingLeft, ChargingRight, ChargingCase, Noise, PlaceLeft, PlaceRight);
    }

    /// <summary>The state as the status the windows draw; its settings are not marked as heard, so its levels count as exact.</summary>
    public BudsStatus ToStatus(string name, ushort model) => new(name, Left, Right, null, PlaceLeft, PlaceRight, Noise,
        new BudsSettings(null, Case, ChargingLeft, ChargingRight, ChargingCase)) { Model = model };

    private static int? Place(int ear) => ear switch
    {
        IN_EAR => BudsProperties.PLACE_IN_EAR,
        OUT => BudsProperties.PLACE_OUT,
        IN_CASE => BudsProperties.PLACE_IN_CASE,
        _ => null,
    };
}
