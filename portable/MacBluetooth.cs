using System.Runtime.InteropServices;

namespace BudsSwitch;

/// <summary>
/// macOS: IOBluetooth, reached through the small Objective-C library built from mac/budsbt.m, which lies
/// beside the program as libbudsbt.dylib. It has never met real earbuds: the build machines have no
/// Bluetooth, so what ran there is the library's own check and the program's start.
/// </summary>
internal sealed unsafe partial class MacBluetooth : IBluetooth
{
    private const string LIBRARY = "budsbt";
    private const int ENODEV = 19;
    private const int NAME_BYTES = 248, MOST_DEVICES = 64;
    // The library waits 6 s for the earbuds' list of services before it opens the channel.
    private const int OPEN_TIMEOUT_MS = 20_000;
    // CBManagerAuthorization, "CBManager.authorization" in Apple's Core Bluetooth documentation.
    private const int NOT_ASKED = 0, ALLOWED = 3;

    /// <summary>The same layout as bs_device in mac/budsbt.m; the name is UTF-8 and ends with a zero.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Device
    {
        public ulong Address;
        public int Connected;
        public fixed byte Name[NAME_BYTES];
    }

    [LibraryImport(LIBRARY)] private static partial int bs_start(delegate* unmanaged<ulong, int, void> link, delegate* unmanaged<int, void> radio);
    [LibraryImport(LIBRARY)] private static partial int bs_radio(ulong* address);
    [LibraryImport(LIBRARY)] private static partial int bs_paired(Device* devices, int capacity);
    [LibraryImport(LIBRARY)] private static partial int bs_connect(ulong address);
    [LibraryImport(LIBRARY)] private static partial nint bs_open(ulong address, byte* service, int timeoutMs, int* error, int* status);
    [LibraryImport(LIBRARY)] private static partial int bs_receive(nint channel, byte* buffer, int length);
    [LibraryImport(LIBRARY)] private static partial int bs_wait(nint channel, int milliseconds);
    [LibraryImport(LIBRARY)] private static partial int bs_send(nint channel, byte* bytes, int length);
    [LibraryImport(LIBRARY)] private static partial void bs_close(nint channel);
    [LibraryImport(LIBRARY)] private static partial void bs_release(nint channel);
    [LibraryImport(LIBRARY)] private static partial int bs_check();

    // The library calls back with plain functions, so what they call is static: there is one MacBluetooth.
    private static Action<ulong, bool>? _linkChanged;
    private static Action<bool>? _radioChanged;
    private bool _started;

#if DEBUG
    /// <summary>The library's own check, for machines without Bluetooth: 0 when what the system would deliver reaches a reader.</summary>
    internal static int SelfCheck() => bs_check();
#endif

    public void Start(Action<ulong, bool> linkChanged, Action<bool> radioChanged)
    {
        (_linkChanged, _radioChanged) = (linkChanged, radioChanged);
        try
        {
            int decided = bs_start(&OnLink, &OnRadio);
            _started = true;
            // Until the user allows it there is no radio for this program; the radio "arrives" when they do.
            Log.Write(decided == ALLOWED ? "Bluetooth: macOS, allowed"
                : decided == NOT_ASKED ? "Bluetooth: macOS, not allowed yet; macOS asks now"
                : "Bluetooth: macOS, NOT allowed; turn BudsSwitch on in System Settings, Privacy & Security, Bluetooth");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write($"ERROR: Bluetooth: macOS, libbudsbt.dylib is not beside the program ({ex.GetType().Name})");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnLink(ulong address, int connected) => _linkChanged?.Invoke(address, connected != 0);

    [UnmanagedCallersOnly]
    private static void OnRadio(int present)
    {
        Log.Write(present != 0 ? "Bluetooth: macOS, radio on" : "Bluetooth: macOS, radio off or missing");
        _radioChanged?.Invoke(present != 0);
    }

    public ulong? RadioAddress
    {
        get
        {
            ulong address;
            if (!_started || bs_radio(&address) == 0) return null;
            // The earbuds name each connected device by the end of its address; without ours their reports about this Mac go unread.
            if (address == 0) Log.Write("ERROR: Bluetooth: macOS did not tell this Mac's address");
            return address;
        }
    }

    public (ulong Address, string Name, bool Connected)[] PairedDevices()
    {
        if (!_started) return [];
        Device* devices = stackalloc Device[MOST_DEVICES];
        int count = bs_paired(devices, MOST_DEVICES);
        var paired = new (ulong Address, string Name, bool Connected)[count];
        for (int i = 0; i < count; i++)
            paired[i] = (devices[i].Address, Marshal.PtrToStringUTF8((nint)devices[i].Name) ?? "", devices[i].Connected != 0);
        return paired;
    }

    public IBluetoothChannel? Open(ulong address, Guid service, out int error)
    {
        error = ENODEV;
        if (!_started) return null;
        // The UUID as it is written, first byte first, which is the order SDP uses.
        byte* uuid = stackalloc byte[16];
        service.TryWriteBytes(new Span<byte>(uuid, 16), bigEndian: true, out _);
        int why, status;
        nint channel = bs_open(address, uuid, OPEN_TIMEOUT_MS, &why, &status);
        error = why;
        if (channel != 0) return new Channel(channel);
        // What IOBluetooth returned (an IOReturn value); it holds nothing of the device.
        Log.Write($"{Log.DIAGNOSTIC}macOS did not open the channel: error {why}, status 0x{status:X8}");
        return null;
    }

    public bool Connect(string deviceName)
    {
        foreach (var device in PairedDevices())
        {
            if (device.Name == deviceName) return bs_connect(device.Address) != 0;
        }
        return false;
    }

    /// <summary>A channel the library holds open; what arrives waits in the library until it is read.</summary>
    private sealed class Channel(nint channel) : IBluetoothChannel
    {
        public int Receive(byte* buffer, int length) => bs_receive(channel, buffer, length);

        public int Send(byte* buffer, int length) => bs_send(channel, buffer, length);

        public int WaitReadable(int milliseconds) => bs_wait(channel, milliseconds);

        public void Close() => bs_close(channel);

        // Close may come while another thread still reads; the memory goes when nobody can reach the channel any more.
        ~Channel() => bs_release(channel);
    }
}
