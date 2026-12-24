using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace BudsSwitch;

/// <summary>What BudsWatcher needs of a system's Bluetooth: who is paired and connected, and a serial channel to a service.</summary>
internal interface IBluetooth
{
    /// <summary>Starts watching. The callbacks come on a thread of the system's: a link to a device came up or went down, the radio came or went.</summary>
    void Start(Action<ulong, bool> linkChanged, Action<bool> radioChanged);

    /// <summary>The address of the radio that is switched on, or null when there is none.</summary>
    ulong? RadioAddress { get; }

    /// <summary>The paired devices as the system remembers them; nothing goes over the air.</summary>
    (ulong Address, string Name, bool Connected)[] PairedDevices();

    /// <summary>Opens the serial (RFCOMM) channel of a service on a connected device; blocks until it is open or refused.</summary>
    /// <param name="error">Why it did not open, as an errno value.</param>
    IBluetoothChannel? Open(ulong address, Guid service, out int error);

    /// <summary>Asks the system to connect a paired device, the way its own Bluetooth settings do.</summary>
    /// <returns>Whether the request went out.</returns>
    bool Connect(string deviceName);

    /// <summary>The paired devices that name Apple as their maker and are headsets, with their product numbers; nothing goes over the air.</summary>
    Dictionary<ulong, ushort> AppleHeadsets() => [];

    /// <summary>
    /// Opens an L2CAP channel to a connected device by its number (PSM), where the system lets a program
    /// do that; blocks until it is open or refused. Each read of such a channel is one packet.
    /// </summary>
    /// <param name="error">Why it did not open, as an errno value.</param>
    IBluetoothChannel? OpenL2cap(ulong address, ushort psm, out int error)
    {
        error = EOPNOTSUPP;
        return null;
    }

    private const int EOPNOTSUPP = 95;

    /// <summary>Whether the system can listen for advertisements for this program.</summary>
    bool CanListen => false;

    /// <summary>
    /// Begins to listen for what Apple's devices broadcast, or ends it with null. Each advertisement comes
    /// on a thread of the system's: the sender's address, its signal in dBm, the data after the maker's number.
    /// </summary>
    /// <param name="steady">Until it is ended. Otherwise in short stretches with pauses between them, for listening that goes on for hours.</param>
    /// <returns>Whether the system was asked.</returns>
    bool ListenForApple(Action<ulong, int, byte[]>? heard, bool steady = false) => false;
}

/// <summary>An open serial channel; one thread reads while another may send or close.</summary>
internal unsafe interface IBluetoothChannel
{
    /// <returns>The bytes read, 0 when the other side closed, -1 on an error.</returns>
    int Receive(byte* buffer, int length);

    /// <returns>The bytes sent, or -1.</returns>
    int Send(byte* buffer, int length);

    /// <returns>1 when there is something to read, 0 when the time ran out, -1 on an error.</returns>
    int WaitReadable(int milliseconds);

    /// <summary>Closes the channel and wakes a thread that waits in <see cref="Receive"/>.</summary>
    void Close();
}

/// <summary>
/// The Bluetooth and socket calls BudsWatcher makes on Windows (BluetoothAPIs.h, Winsock), carried out
/// by the system's own Bluetooth service: BlueZ on Linux (Bluez.cs), IOBluetooth on macOS
/// (MacBluetooth.cs). BudsWatcher itself is the Windows program's source, unchanged.
/// </summary>
internal static unsafe partial class Native
{
    private const nint RADIO = 1, RADIO_NOTIFICATION = 1, LINK_NOTIFICATION = 2;
    private const int ERROR_NO_MORE_ITEMS = 259, ERROR_NOT_FOUND = 1168;
    private const int EBADF = 9, ENODEV = 19;
    private const int NAME_CAPACITY = 248;

    private static readonly Lock _bluetoothGate = new();
    private static readonly Dictionary<nint, IBluetoothChannel?> _sockets = [];
    private static readonly Dictionary<nint, ((ulong Address, string Name, bool Connected)[] Devices, int Next)> _searches = [];
    private static IBluetooth? _bluetooth;
    private static bool _bluetoothAsked;
#if DEBUG
    /// <summary>A stand-in to use in place of the system's Bluetooth; set by a check before anything asks.</summary>
    internal static IBluetooth? CheckBluetooth;
#endif
    private static nint _lastBluetoothHandle = 0x2000;
    private static nint _radioWindow, _linkWindow;

    private static IBluetooth? Bluetooth()
    {
        lock (_bluetoothGate)
        {
            if (_bluetoothAsked) return _bluetooth;
            _bluetoothAsked = true;
            _bluetooth = OperatingSystem.IsLinux() ? new Bluez() : OperatingSystem.IsMacOS() ? new MacBluetooth() : null;
#if DEBUG
            _bluetooth = CheckBluetooth ?? _bluetooth;
#endif
        }
        _bluetooth?.Start(OnLink, OnRadio);
        return _bluetooth;
    }

    /// <summary>Asks the system to connect a paired device; false when there is no Bluetooth or no such device.</summary>
    internal static bool ConnectDevice(string deviceName) => Bluetooth()?.Connect(deviceName) ?? false;

    /// <summary>The paired Apple headsets with their product numbers, as the system's Bluetooth knows them.</summary>
    internal static Dictionary<ulong, ushort> AppleHeadsets() => Bluetooth()?.AppleHeadsets() ?? [];

    /// <summary>Whether the system's Bluetooth, once something has started it, can listen for advertisements. Asking does not start it.</summary>
    internal static bool CanHearApple
    {
        get
        {
            lock (_bluetoothGate) return _bluetooth?.CanListen ?? false;
        }
    }

    /// <summary>Has the system listen for what Apple's devices broadcast, or stop with null; see <see cref="IBluetooth.ListenForApple"/>.</summary>
    internal static bool ListenForApple(Action<ulong, int, byte[]>? heard, bool steady = false) => Bluetooth()?.ListenForApple(heard, steady) ?? false;

    /// <summary>Tells the window what Windows tells it with a Bluetooth HCI event: a link came up or went down.</summary>
    private static void OnLink(ulong address, bool connected) => Dispatcher.UIThread.Post(() =>
    {
        if (_linkWindow == 0) return;
        nuint size = (nuint)(sizeof(DEV_BROADCAST_HANDLE) + sizeof(BTH_HCI_EVENT_INFO));
        var notice = (DEV_BROADCAST_HANDLE*)NativeMemory.AllocZeroed(size);
        (notice->Size, notice->DeviceType, notice->EventGuid) = ((uint)size, DBT_DEVTYP_HANDLE, GUID_BLUETOOTH_HCI_EVENT);
        *(BTH_HCI_EVENT_INFO*)&notice->Data = new BTH_HCI_EVENT_INFO { Address = address, ConnectionType = HCI_CONNECTION_TYPE_ACL, Connected = (byte)(connected ? 1 : 0) };
        Dispatch(_linkWindow, WM_DEVICECHANGE, (nint)DBT_CUSTOMEVENT, (nint)notice);
        NativeMemory.Free(notice);
    });

    /// <summary>Tells the window that a radio arrived or was removed.</summary>
    private static void OnRadio(bool present) => Dispatcher.UIThread.Post(() =>
    {
        if (_radioWindow == 0) return;
        var notice = new DEV_BROADCAST_DEVICEINTERFACE_W { Size = (uint)sizeof(DEV_BROADCAST_DEVICEINTERFACE_W), DeviceType = DBT_DEVTYP_DEVICEINTERFACE, ClassGuid = GUID_BTHPORT_DEVICE_INTERFACE };
        Dispatch(_radioWindow, WM_DEVICECHANGE, (nint)(present ? DBT_DEVICEARRIVAL : DBT_DEVICEREMOVECOMPLETE), (nint)(&notice));
    });

    // ---- bthprops.cpl ----
    public static nint BluetoothFindFirstRadio(uint* parameters, nint* radio)
    {
        if (Bluetooth()?.RadioAddress is null)
        {
            Marshal.SetLastPInvokeError(ERROR_NO_MORE_ITEMS);
            return 0;
        }
        *radio = RADIO;
        return RADIO;
    }

    public static int BluetoothFindRadioClose(nint find) => 1;

    public static uint BluetoothGetRadioInfo(nint radio, BLUETOOTH_RADIO_INFO* info)
    {
        if (Bluetooth()?.RadioAddress is not { } address) return ERROR_NOT_FOUND;
        info->Address = address;
        return 0;
    }

    public static nint BluetoothFindFirstDevice(BLUETOOTH_DEVICE_SEARCH_PARAMS* parameters, BLUETOOTH_DEVICE_INFO* info)
    {
        var devices = Bluetooth()?.PairedDevices() ?? [];
        if (devices.Length == 0)
        {
            Marshal.SetLastPInvokeError(ERROR_NO_MORE_ITEMS);
            return 0;
        }
        Fill(info, devices[0]);
        lock (_bluetoothGate)
        {
            _searches[++_lastBluetoothHandle] = (devices, 1);
            return _lastBluetoothHandle;
        }
    }

    public static int BluetoothFindNextDevice(nint find, BLUETOOTH_DEVICE_INFO* info)
    {
        lock (_bluetoothGate)
        {
            if (!_searches.TryGetValue(find, out var search) || search.Next >= search.Devices.Length) return 0;
            Fill(info, search.Devices[search.Next]);
            _searches[find] = (search.Devices, search.Next + 1);
            return 1;
        }
    }

    public static int BluetoothFindDeviceClose(nint find)
    {
        lock (_bluetoothGate) return _searches.Remove(find) ? 1 : 0;
    }

    public static uint BluetoothGetDeviceInfo(nint radio, BLUETOOTH_DEVICE_INFO* info)
    {
        ulong address = info->Address;
        foreach (var device in Bluetooth()?.PairedDevices() ?? [])
        {
            if (device.Address != address) continue;
            Fill(info, device);
            return 0;
        }
        return ERROR_NOT_FOUND;
    }

    private static void Fill(BLUETOOTH_DEVICE_INFO* info, (ulong Address, string Name, bool Connected) device)
    {
        (info->Address, info->Connected, info->Remembered, info->Authenticated) = (device.Address, device.Connected ? 1 : 0, 1, 1);
        var name = new Span<char>(info->Name, NAME_CAPACITY);
        name.Clear();
        device.Name.AsSpan(0, Math.Min(device.Name.Length, NAME_CAPACITY - 1)).CopyTo(name);
    }

    /// <summary>The window is told of radios with one registration and of links with another, as on Windows.</summary>
    public static nint RegisterDeviceNotificationW(nint recipient, void* filter, uint flags)
    {
        if (((DEV_BROADCAST_HDR*)filter)->DeviceType == DBT_DEVTYP_HANDLE)
        {
            _linkWindow = recipient;
            return LINK_NOTIFICATION;
        }
        _radioWindow = recipient;
        return RADIO_NOTIFICATION;
    }

    public static int UnregisterDeviceNotification(nint handle)
    {
        if (handle == LINK_NOTIFICATION) _linkWindow = 0;
        else _radioWindow = 0;
        return 1;
    }

    // ---- ws2_32 ----
    public static int WSAStartup(ushort version, void* data) => 0;

    public static nint socket(int family, int type, int protocol)
    {
        lock (_bluetoothGate)
        {
            _sockets[++_lastBluetoothHandle] = null;
            return _lastBluetoothHandle;
        }
    }

    /// <summary>
    /// Opens the channel of the service the address names; the system looks the channel number up, as
    /// Windows does. An address with a port and no service names an L2CAP channel by its number.
    /// </summary>
    public static int connect(nint socket, SOCKADDR_BTH* address, int length)
    {
        int error = ENODEV;
        IBluetoothChannel? channel = address->Port != 0 && address->ServiceClassId == Guid.Empty
            ? Bluetooth()?.OpenL2cap(address->Address, (ushort)address->Port, out error)
            : Bluetooth()?.Open(address->Address, address->ServiceClassId, out error);
        if (channel is not null)
        {
            lock (_bluetoothGate)
            {
                if (_sockets.ContainsKey(socket))
                {
                    _sockets[socket] = channel;
                    return 0;
                }
            }
            // Closed while it was opening.
            channel.Close();
            error = EBADF;
        }
        Marshal.SetLastPInvokeError(error);
        return -1;
    }

    private static IBluetoothChannel? ChannelOf(nint socket)
    {
        lock (_bluetoothGate) return _sockets.GetValueOrDefault(socket);
    }

    public static int recv(nint socket, byte* buffer, int length, int flags)
    {
        if (ChannelOf(socket) is { } channel) return channel.Receive(buffer, length);
        Marshal.SetLastPInvokeError(EBADF);
        return -1;
    }

    public static int send(nint socket, byte* buffer, int length, int flags)
    {
        if (ChannelOf(socket) is { } channel) return channel.Send(buffer, length);
        Marshal.SetLastPInvokeError(EBADF);
        return -1;
    }

    /// <summary>Waits for one socket to have something to read, which is the only way BudsWatcher uses select.</summary>
    public static int select(int ignored, FD_SET_ONE* read, void* write, void* except, TIMEVAL* timeout)
    {
        if (ChannelOf(read->Socket) is { } channel) return channel.WaitReadable(timeout->Seconds * 1000 + timeout->Microseconds / 1000);
        Marshal.SetLastPInvokeError(EBADF);
        return -1;
    }

    public static int closesocket(nint socket)
    {
        IBluetoothChannel? channel;
        lock (_bluetoothGate)
        {
            if (!_sockets.Remove(socket, out channel)) return -1;
        }
        channel?.Close();
        return 0;
    }
}

/// <summary>Asks the system to connect the earbuds; on Windows this goes to the audio drivers.</summary>
internal static class BtAudio
{
    /// <returns>1 when the request went out, 0 when the system has no such device or no Bluetooth.</returns>
    public static int RequestConnect(string deviceName) => Native.ConnectDevice(deviceName) ? 1 : 0;
}
