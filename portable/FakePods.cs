namespace BudsSwitch;

/// <summary>
/// A stand-in for a system's Bluetooth with a pair of AirPods Pro paired, and for the air around them,
/// inside the program, for "--hostcheck &lt;folder&gt; pods". It shows the watcher's way with a headset
/// that is only heard: found by its maker and not its name, shown before anything is heard, the
/// loudest pair of a stretch believed, no channel asked for, gone when the link goes. It cannot show
/// anything of real AirPods or of a system's listening. Only a Debug build has it; the first
/// advertisement is one CAPod's authors captured with the levels changed, the second was written here.
/// </summary>
internal sealed class FakePods : IBluetooth
{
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

    /// <summary>Whether the app asked for a channel to the headset, which it must never do.</summary>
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

    public void Drop() => Link(false);

    // The encrypted end is never read: zeros stand for it.
    private static byte[] Frame(string start) => Convert.FromHexString(start.PadRight(AirPodsAdvert.LENGTH * 2, '0'));

    private void Link(bool up)
    {
        lock (_gate) _connected = up;
        _linkChanged?.Invoke(PODS, up);
    }
}
