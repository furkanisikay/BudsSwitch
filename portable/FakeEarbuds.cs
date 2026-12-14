namespace BudsSwitch;

/// <summary>
/// A stand-in for a system's Bluetooth and for a pair of earbuds, inside the program, for
/// "--hostcheck &lt;folder&gt; bluetooth fake". It is for systems whose Bluetooth service cannot be played
/// from outside, which is macOS: there the app would call the system's framework directly and there
/// is no bus to answer on. It plays what checks/fake-bluez.py plays, with the same bytes, and prints
/// every write of the app as "&lt;channel&gt; &lt;hex&gt;".
///
/// What it shows: BudsWatcher, the Bluetooth calls it makes and the window, tray and card behind them,
/// on that system. What it cannot show: anything of a system's real Bluetooth, of which macOS has no
/// code here yet (MacBluetooth.cs). Only a Debug build has it. Nothing here was captured from real earbuds.
/// </summary>
internal sealed class FakeEarbuds : IBluetooth
{
    // The made-up addresses of the self-test and of fake-bluez.py: this computer ends in 11 AA.
    private const ulong RADIO = 0x001A7DDA11AA, EARBUDS = 0xAABBCC0022BB;
    private const string NAME = "Galaxy Buds2 Pro";
    private const int LINK_DELAY_MS = 300, DROP_DELAY_MS = 2500;
    private const int ENOTCONN = 107;

    private static readonly Guid SMEP = new("f8620674-a1ed-41ab-a8b9-de9ad655729d");

    // The frames of fake-bluez.py, as that file builds them (docs/PROTOCOL.md): the state with no flag and
    // the audio elsewhere, the levels (left 95, right 24, both in an ear), the state once the flag is taken.
    private static readonly byte[] STATE_AWAY = Convert.FromHexString("FC3000014502054C0B00000000000000000000FFFFFFFF11AA010000000000000000000000000000000000000000000000FF99CC");
    private static readonly byte[] PROPERTIES = Convert.FromHexString("FC180001450802015F0902011806020101070201011F020101E0C1CC");
    private static readonly byte[] STATE_HERE = Convert.FromHexString("FC3000014502054C0B00000201000000000000FFFFFFFF11AA010200000000000000000000000000000000000000000000B57ECC");
    private static readonly byte[] SET_FLAG = Convert.FromHexString("FC0B0001430403040000");

    private readonly Lock _gate = new();
    private readonly List<Channel> _channels = [];
    private Action<ulong, bool>? _linkChanged;
    private bool _connected;

    public void Start(Action<ulong, bool> linkChanged, Action<bool> radioChanged) => _linkChanged = linkChanged;

    public ulong? RadioAddress => RADIO;

    public (ulong Address, string Name, bool Connected)[] PairedDevices()
    {
        lock (_gate) return [(EARBUDS, NAME, _connected)];
    }

    public bool Connect(string deviceName)
    {
        if (deviceName != NAME) return false;
        Console.WriteLine("bluetooth connect asked");
        _ = Task.Delay(LINK_DELAY_MS).ContinueWith(_ => Link(true));
        return true;
    }

    public IBluetoothChannel? Open(ulong address, Guid service, out int error)
    {
        Channel channel;
        lock (_gate)
        {
            if (address != EARBUDS || !_connected)
            {
                error = ENOTCONN;
                return null;
            }
            channel = new Channel(this, service == SMEP ? "smep" : "settings");
            _channels.Add(channel);
        }
        error = 0;
        // What earbuds say by themselves once the channel is up: no flag yet, the audio is elsewhere.
        if (service == SMEP) channel.FromEarbuds([.. STATE_AWAY, .. PROPERTIES]);
        return channel;
    }

    private void Link(bool up)
    {
        Channel[] dropped = [];
        lock (_gate)
        {
            _connected = up;
            if (!up)
            {
                dropped = [.. _channels];
                _channels.Clear();
            }
        }
        foreach (Channel channel in dropped) channel.Drop();
        _linkChanged?.Invoke(EARBUDS, up);
    }

    private void Wrote(Channel channel, string name, byte[] data)
    {
        Console.WriteLine($"{name} {Convert.ToHexString(data)}");
        // The flag is taken and the audio moves to this computer.
        if (name == "smep" && data.AsSpan().StartsWith(SET_FLAG)) channel.FromEarbuds(STATE_HERE);
        // The earbuds go away a moment after the first setting; the app must notice.
        if (name == "settings") _ = Task.Delay(DROP_DELAY_MS).ContinueWith(_ => Link(false));
    }

    /// <summary>A serial channel kept in memory: what the earbuds said waits here until the app reads it.</summary>
    private sealed unsafe class Channel(FakeEarbuds owner, string name) : IBluetoothChannel
    {
        private readonly object _sync = new();
        private readonly Queue<byte> _waiting = new();
        private bool _closed;

        public void FromEarbuds(byte[] data)
        {
            lock (_sync)
            {
                foreach (byte value in data) _waiting.Enqueue(value);
                Monitor.PulseAll(_sync);
            }
        }

        /// <summary>The other side went away, or the app closed its end: a waiting reader wakes and reads nothing.</summary>
        public void Drop()
        {
            lock (_sync)
            {
                _closed = true;
                Monitor.PulseAll(_sync);
            }
        }

        public int Receive(byte* buffer, int length)
        {
            lock (_sync)
            {
                while (_waiting.Count == 0 && !_closed) Monitor.Wait(_sync);
                int count = Math.Min(length, _waiting.Count);
                for (int i = 0; i < count; i++) buffer[i] = _waiting.Dequeue();
                return count;
            }
        }

        public int Send(byte* buffer, int length)
        {
            lock (_sync)
            {
                if (_closed) return -1;
            }
            owner.Wrote(this, name, new ReadOnlySpan<byte>(buffer, length).ToArray());
            return length;
        }

        public int WaitReadable(int milliseconds)
        {
            long until = Environment.TickCount64 + milliseconds;
            lock (_sync)
            {
                // A closed channel is readable too, as a socket is: the read then says that it ended.
                while (_waiting.Count == 0 && !_closed)
                {
                    long left = until - Environment.TickCount64;
                    if (left <= 0) return 0;
                    Monitor.Wait(_sync, (int)left);
                }
                return 1;
            }
        }

        public void Close() => Drop();
    }
}
