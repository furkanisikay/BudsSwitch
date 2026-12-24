namespace BudsSwitch;

/// <summary>
/// A stand-in for a system's Bluetooth with a pair of AirPods Pro paired, and for the air around them,
/// inside the program, for "--hostcheck &lt;folder&gt; pods". It shows the watcher's way with a headset
/// that is only heard: found by its maker and not its name, shown before anything is heard, the
/// loudest pair of a stretch believed, no serial channel asked for, gone when the link goes. With
/// <see cref="HasChannel"/> it also answers on the headset's own channel, the way LibrePods' notes say
/// AirPods do, and tells when the app sends anything but its four messages. It cannot show
/// anything of real AirPods or of a system's listening. Only a Debug build has it; the first
/// advertisement is one CAPod's authors captured with the levels changed, the rest was written here.
/// </summary>
internal sealed class FakePods : IBluetooth
{
    private const int ECONNREFUSED = 111;
    // On the channel: the left earbud, which holds the microphone, at 87% in an ear; the right one at 64%,
    // charging in the case; the case at 52%; noise cancelling on.
    private static readonly byte[] BATTERY = Convert.FromHexString("04000400040003" + "0401570201" + "0201400101" + "0801340201"),
        EARS = Convert.FromHexString("0400040006000002"), CANCELLING = Aap.NoiseFrame(NoiseControl.NoiseCancelling);

    /// <summary>Whether the headset's own channel opens when the app asks; without it the headset is only heard.</summary>
    public bool HasChannel { get; set; }

    /// <summary>Whether the app sent the headset anything it must not send, or anything before its greeting.</summary>
    public bool Unexpected { get; private set; }

    private Pods? _channel;

    public Dictionary<ulong, ushort> AppleHeadsets() => new() { [PODS] = PRODUCT };

    public IBluetoothChannel? OpenL2cap(ulong address, ushort psm, out int error)
    {
        bool opens = HasChannel && address == PODS && psm == Aap.PSM;
        Console.WriteLine($"headset's own channel: {(opens ? "opened" : "refused")}");
        error = opens ? 0 : ECONNREFUSED;
        return opens ? _channel = new Pods(this) : null;
    }

    /// <summary>The headset closes its channel and stays connected.</summary>
    public void HangUp() => _channel?.Close();

    /// <summary>The headset's end of its own channel.</summary>
    private sealed unsafe class Pods(FakePods owner) : IBluetoothChannel
    {
        private readonly System.Collections.Concurrent.BlockingCollection<byte[]> _said = [];
        private bool _greeted;

        public int Send(byte* buffer, int length)
        {
            byte[] frame = new ReadOnlySpan<byte>(buffer, length).ToArray();
            bool greeting = frame.AsSpan().SequenceEqual(Aap.Handshake);
            if (!Aap.MaySend(frame) || (!_greeted && !greeting))
            {
                owner.Unexpected = true;
                Console.WriteLine($"unexpected message to the headset, {length} bytes");
            }
            _greeted |= greeting;
            // Asked to tell, it tells how it is; asked for a mode, it answers with the mode it took.
            if (frame.AsSpan().SequenceEqual(Aap.Notifications) && _said.Count == 0) foreach (byte[] packet in (byte[][])[BATTERY, EARS, CANCELLING]) _said.Add(packet);
            else if (frame.Length == CANCELLING.Length && frame[6] == Aap.CONTROL_LISTENING_MODE) _said.Add(frame);
            return length;
        }

        public int Receive(byte* buffer, int length)
        {
            if (!_said.TryTake(out byte[]? packet, Timeout.Infinite)) return 0;
            packet.AsSpan(0, Math.Min(packet.Length, length)).CopyTo(new Span<byte>(buffer, length));
            return Math.Min(packet.Length, length);
        }

        public int WaitReadable(int milliseconds)
        {
            for (long until = Environment.TickCount64 + milliseconds; Environment.TickCount64 < until; Thread.Sleep(10))
            {
                if (_said.Count > 0) return 1;
                if (_said.IsAddingCompleted) return -1;
            }
            return 0;
        }

        public void Close()
        {
            try { _said.CompleteAdding(); }
            catch (ObjectDisposedException) { }
        }
    }

    public const ulong PODS = 0xA1B2C3D4E5F6;
    public const ushort PRODUCT = 0x200E;
    // Named after an owner, as AirPods are, and without the word the watcher knows Galaxy Buds by.
    public const string NAME = "Deniz's AirPods Pro";
    private const ulong RADIO = 0x001A7DDA11AA;
    private const int LINK_DELAY_MS = 300, AIR_DELAY_MS = 400;
    private const int ENOTCONN = 107;

    // Someone else's pair of the same model, farther away, at 30%; then the user's own: left 70% in an ear,
    // right 80% charging in the case, the case at 60%.
    private static readonly byte[] ANOTHER = Frame("0719010E200B338F030005"), OWN = Frame("0719010E203387A6030004");

    /// <summary>
    /// What the headset says while it is away, for <see cref="Say"/>: in the open case, in the closed case,
    /// both in the ears (left 80%, right 70%), and the same while it plays music on another device.
    /// The first three say they are connected to nothing.
    /// </summary>
    public static readonly byte[] OPENED = Frame("0719010E201587F6510000"), CASED = Frame("0719010E201587F6590000"),
        WORN = Frame("0719010E200B878F030000"), WORN_BUSY = Frame("0719010E200B878F030005"),
        // In the ears and connected to a device that plays nothing.
        WORN_IDLE = Frame("0719010E200B878F030004");

    private readonly Lock _gate = new();
    private Action<ulong, bool>? _linkChanged;
    private bool _connected;
    private PodsEar? _ear;

    /// <summary>Whether the app asked for a serial channel to the headset, which it must never do.</summary>
    public bool ChannelAsked { get; private set; }

    /// <summary>How often the app asked the system to connect the headset.</summary>
    public int ConnectsAsked { get; private set; }

    public void Start(Action<ulong, bool> linkChanged, Action<bool> radioChanged) => _linkChanged = linkChanged;

    public ulong? RadioAddress => RADIO;

    public (ulong Address, string Name, bool Connected)[] PairedDevices()
    {
        lock (_gate) return [(PODS, NAME, _connected)];
    }

    public bool Connect(string deviceName)
    {
        if (deviceName != NAME) return false;
        ConnectsAsked++;
        Console.WriteLine("bluetooth connect asked");
        _ = Task.Delay(LINK_DELAY_MS).ContinueWith(_ => Link(true));
        return true;
    }

    public IBluetoothChannel? Open(ulong address, Guid service, out int error)
    {
        ChannelAsked = true;
        Console.WriteLine($"channel asked: {service}");
        error = ENOTCONN;
        return null;
    }

    /// <summary>
    /// The app began to listen. For a connected headset the air of one stretch plays by itself: the other
    /// pair first and quieter, then the user's own. For one that is away the check says what is heard.
    /// </summary>
    public void Play(PodsEar ear, bool away)
    {
        _ear = ear;
        if (away) return;
        _ = Task.Delay(AIR_DELAY_MS).ContinueWith(_ =>
        {
            ear.CheckHear(ANOTHER, 2, -72);
            ear.CheckHear(OWN, 1, -48);
        });
    }

    /// <summary>Lets the app hear one advertisement of the headset.</summary>
    public void Say(byte[] frame, int signal = -50) => _ear?.CheckHear(frame, 1, signal);

    public void Drop()
    {
        _channel?.Close();
        Link(false);
    }

    // The encrypted end is never read: zeros stand for it.
    private static byte[] Frame(string start) => Convert.FromHexString(start.PadRight(AirPodsAdvert.LENGTH * 2, '0'));

    private void Link(bool up)
    {
        lock (_gate) _connected = up;
        _linkChanged?.Invoke(PODS, up);
    }
}
