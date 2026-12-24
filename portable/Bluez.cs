using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Tmds.DBus.Protocol;

namespace BudsSwitch;

/// <summary>
/// Linux: the earbuds as BlueZ, the system's Bluetooth service, knows them, over D-Bus. Which devices
/// are paired and connected comes from BlueZ's object tree and its change signals, so nothing polls.
/// A serial channel comes from BlueZ's profile interface: the app registers the service's UUID as a
/// client profile, asks BlueZ to connect it, and BlueZ hands over the connected socket.
/// Sources: BlueZ's doc/org.bluez.Adapter.rst, Device.rst, ProfileManager.rst and Profile.rst, and
/// the D-Bus specification's ObjectManager and Properties interfaces.
/// Not run against real earbuds yet; see "What was not measured" in docs/PROTOCOL.md.
/// </summary>
internal sealed partial class Bluez : IBluetooth
{
    private const string SERVICE = "org.bluez", ROOT = "/", MANAGER_PATH = "/org/bluez";
    private const string ADAPTER = "org.bluez.Adapter1", DEVICE = "org.bluez.Device1";
    private const string PROFILE_MANAGER = "org.bluez.ProfileManager1", PROFILE = "org.bluez.Profile1";
    private const string OBJECT_MANAGER = "org.freedesktop.DBus.ObjectManager", PROPERTIES = "org.freedesktop.DBus.Properties";
    private const string PROFILE_PATH = "/budsswitch/profile";
    // The link is up before this is asked; BlueZ then looks the channel up and connects. Windows took about 2 seconds for the same (12-11).
    private const int OPEN_TIMEOUT_MS = 15_000;
    private const int ENODEV = 19, EADDRINUSE = 98, ENOTCONN = 107, ETIMEDOUT = 110, ECONNREFUSED = 111;

    private sealed class Device
    {
        public ulong Address;
        public string Name = "";
        public bool Paired, Connected;
        /// <summary>The product number of one of Apple's headsets, from the device's Modalias; 0 for anything else.</summary>
        public ushort AppleHeadset;
        /// <summary>How loud the device was last heard while BlueZ was looking for devices, in dBm.</summary>
        public short Signal = short.MinValue;
    }

    private const ushort APPLE = 0x004C;
    // Looking for devices is an active scan the whole system takes part in, so while it goes on for hours it
    // runs this long and then rests this long. Neither time was measured with AirPods.
    private const int LISTEN_MS = 4000, PAUSE_MS = 11_000;

    private Action<ulong, int, byte[]>? _heard;
    private bool _steady, _discovering;
    private Timer? _turn;

    /// <summary>sockaddr_l2 of the kernel's include/net/bluetooth/l2cap.h; the address has its lowest byte first.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal unsafe struct L2capAddress
    {
        public ushort Family, Psm;
        public fixed byte Address[6];
        public ushort ChannelId;
        public byte AddressType, Padding;

        public L2capAddress(ulong address, ushort psm)
        {
            (Family, Psm) = (AF_BLUETOOTH, psm);
            for (int i = 0; i < 6; i++) Address[i] = (byte)(address >> (8 * i));
        }
    }

    private const ushort AF_BLUETOOTH = 31;
    private const int SOCK_SEQPACKET = 5, SOCK_CLOEXEC = 0x80000, BTPROTO_L2CAP = 0;

    [LibraryImport("libc", SetLastError = true)] private static partial int socket(int family, int type, int protocol);
    [LibraryImport("libc", SetLastError = true)] private static unsafe partial int connect(int socket, L2capAddress* address, uint length);
    [LibraryImport("libc")] private static partial int close(int socket);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Device> _devices = [];
    private readonly Dictionary<string, (ulong Address, bool Powered)> _adapters = [];
    private readonly Dictionary<Guid, Profile> _profiles = [];
    private DBusConnection? _connection;
    private Action<ulong, bool>? _linkChanged;
    private Action<bool>? _radioChanged;

    public void Start(Action<ulong, bool> linkChanged, Action<bool> radioChanged)
    {
        (_linkChanged, _radioChanged) = (linkChanged, radioChanged);
        try
        {
            // Asked from the interface thread, which waits for the answer; the conversation itself runs on
            // another thread, so that none of its steps waits for the interface thread in turn.
            _connection = Task.Run(async () =>
            {
                var connection = new DBusConnection(DBusAddress.System!);
                await connection.ConnectAsync().ConfigureAwait(false);
                await Watch(connection).ConfigureAwait(false);
                foreach ((string path, var interfaces) in await ManagedObjects(connection).ConfigureAwait(false)) Apply(path, interfaces, tell: false);
                return connection;
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is DBusExceptionBase or IOException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            Log.Write($"no connection to the system's Bluetooth service: {ex.Message}");
        }
    }

    public ulong? RadioAddress
    {
        get
        {
            lock (_gate)
            {
                foreach ((ulong address, bool powered) in _adapters.Values)
                    if (powered) return address;
                return null;
            }
        }
    }

    public (ulong Address, string Name, bool Connected)[] PairedDevices()
    {
        lock (_gate) return [.. _devices.Values.Where(device => device.Paired).Select(device => (device.Address, device.Name, device.Connected))];
    }

    public IBluetoothChannel? Open(ulong address, Guid service, out int error)
    {
        DBusConnection? connection = _connection;
        string? path;
        lock (_gate) path = _devices.FirstOrDefault(device => device.Value.Address == address).Key;
        if (connection is null || path is null)
        {
            error = ENODEV;
            return null;
        }
        Profile? profile = null;
        Task<SafeFileHandle>? arrival = null;
        try
        {
            profile = ProfileFor(connection, service);
            arrival = profile.Expect(path);
            Task asked = Call(connection, path, DEVICE, "ConnectProfile", service.ToString("D"));
            // BlueZ answers once the channel is connected or refused; the socket comes in a call of its own.
            if (asked.Wait(OPEN_TIMEOUT_MS) && arrival.Wait(OPEN_TIMEOUT_MS))
            {
                error = 0;
                return new Channel(arrival.Result);
            }
            error = ETIMEDOUT;
        }
        catch (DBusErrorReplyException ex)
        {
            // The error's name says what BlueZ refused; it holds nothing of the device.
            Log.Write($"{Log.DIAGNOSTIC}BlueZ did not open the channel: {ex.ErrorName}");
            error = ex.ErrorName.EndsWith("AlreadyExists", StringComparison.Ordinal) || ex.ErrorName.EndsWith("InProgress", StringComparison.Ordinal) ? EADDRINUSE : ECONNREFUSED;
        }
        catch (AggregateException ex) when (ex.InnerException is DBusErrorReplyException refused)
        {
            // The error's name says what BlueZ refused; it holds nothing of the device.
            Log.Write($"{Log.DIAGNOSTIC}BlueZ did not open the channel: {refused.ErrorName}");
            error = refused.ErrorName.EndsWith("AlreadyExists", StringComparison.Ordinal) || refused.ErrorName.EndsWith("InProgress", StringComparison.Ordinal) ? EADDRINUSE : ECONNREFUSED;
        }
        catch (Exception ex) when (ex is DBusExceptionBase or IOException or AggregateException)
        {
            error = ENOTCONN;
        }
        // Nobody waits for this socket any more; should BlueZ still bring it, it is closed again.
        if (profile is not null && arrival is not null) profile.GiveUp(path, arrival);
        return null;
    }

    public Dictionary<ulong, ushort> AppleHeadsets()
    {
        lock (_gate) return _devices.Values.Where(device => device is { Paired: true, AppleHeadset: not 0 }).ToDictionary(device => device.Address, device => device.AppleHeadset);
    }

    /// <summary>
    /// A socket of the kernel's own, which a program may open to a device that is connected: BlueZ's
    /// profile interface hands out serial channels only. The link is the one BlueZ holds, already encrypted.
    /// </summary>
    public unsafe IBluetoothChannel? OpenL2cap(ulong address, ushort psm, out int error)
    {
        int fd = socket(AF_BLUETOOTH, SOCK_SEQPACKET | SOCK_CLOEXEC, BTPROTO_L2CAP);
        if (fd < 0)
        {
            error = Marshal.GetLastPInvokeError();
            return null;
        }
        var target = new L2capAddress(address, psm);
        // Waits until the headset has answered; the kernel gives up by itself after 40 seconds.
        if (connect(fd, &target, (uint)sizeof(L2capAddress)) != 0)
        {
            error = Marshal.GetLastPInvokeError();
            close(fd);
            return null;
        }
        error = 0;
        return new Channel(new SafeFileHandle(fd, ownsHandle: true));
    }

    public bool CanListen => _connection is not null;

    /// <summary>
    /// Has BlueZ look for Bluetooth LE devices and report every advertisement (Adapter1.SetDiscoveryFilter
    /// with DuplicateData, then StartDiscovery): what a device broadcasts then shows as its ManufacturerData.
    /// </summary>
    // ponytail: an active scan. BlueZ's AdvertisementMonitor1 listens passively for a pattern, as Windows
    // does for this app, but is marked experimental and off on a system as installed; use it once it is not.
    public bool ListenForApple(Action<ulong, int, byte[]>? heard, bool steady)
    {
        if (_connection is null) return false;
        lock (_gate)
        {
            (_heard, _steady) = (heard, steady);
            _turn?.Dispose();
            _turn = heard is null || steady ? null : new Timer(_ => Turn(), null, LISTEN_MS, Timeout.Infinite);
        }
        Discover(heard is not null);
        return true;
    }

    /// <summary>Ends a stretch of looking, or begins the next one.</summary>
    private void Turn()
    {
        bool look;
        lock (_gate)
        {
            if (_heard is null || _steady || _turn is null) return;
            look = !_discovering;
            _turn.Change(look ? LISTEN_MS : PAUSE_MS, Timeout.Infinite);
        }
        Discover(look);
    }

    private void Discover(bool look)
    {
        DBusConnection? connection = _connection;
        string? adapter;
        lock (_gate)
        {
            if (_discovering == look) return;
            _discovering = look;
            adapter = _adapters.FirstOrDefault(known => known.Value.Powered).Key;
        }
        if (connection is null || adapter is null) return;
        // One after the other: a stop that overtook the start before it would leave BlueZ looking.
        lock (_asking) _asked = _asked.ContinueWith(_ => Ask(connection, adapter, look), TaskScheduler.Default).Unwrap();
    }

    private readonly Lock _asking = new();
    private Task _asked = Task.CompletedTask;

    private static async Task Ask(DBusConnection connection, string adapter, bool look)
    {
        try
        {
            if (look)
            {
                MessageBuffer filter;
                using (MessageWriter writer = connection.GetMessageWriter())
                {
                    writer.WriteMethodCallHeader(SERVICE, adapter, ADAPTER, "SetDiscoveryFilter", "a{sv}");
                    ArrayStart options = writer.WriteDictionaryStart();
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString("Transport");
                    writer.WriteVariant(VariantValue.String("le"));
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString("DuplicateData");
                    writer.WriteVariant(VariantValue.Bool(true));
                    writer.WriteDictionaryEnd(options);
                    filter = writer.CreateMessage();
                }
                await connection.CallMethodAsync(filter).ConfigureAwait(false);
            }
            await Call(connection, adapter, ADAPTER, look ? "StartDiscovery" : "StopDiscovery", null).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DBusExceptionBase or IOException or InvalidOperationException)
        {
            // The error's name says what BlueZ refused; it holds nothing of a device.
            Log.Write($"{Log.DIAGNOSTIC}BlueZ did not {(look ? "start" : "stop")} looking for devices: {(ex as DBusErrorReplyException)?.ErrorName ?? ex.GetType().Name}");
        }
    }

    /// <summary>What a device broadcasts under Apple's number, from its ManufacturerData (a dictionary of maker numbers to bytes); null when there is none.</summary>
    private static byte[]? AppleData(VariantValue made)
    {
        if (made.Type != VariantValueType.Dictionary) return null;
        for (int i = 0; i < made.Count; i++)
        {
            (VariantValue maker, VariantValue data) = made.GetDictionaryEntry(i);
            if (data.Type == VariantValueType.Variant) data = data.GetVariantValue();
            if (maker.Type == VariantValueType.UInt16 && maker.GetUInt16() == APPLE && data.Type == VariantValueType.Array) return data.GetArray<byte>();
        }
        return null;
    }

    public bool Connect(string deviceName)
    {
        DBusConnection? connection = _connection;
        string? path;
        lock (_gate) path = _devices.FirstOrDefault(device => device.Value.Paired && device.Value.Name == deviceName).Key;
        if (connection is null || path is null) return false;
        // The answer comes when the link is up or the attempt has failed; the link change is what the app acts on.
        Call(connection, path, DEVICE, "Connect", null).ContinueWith(
            call => Log.Write($"{Log.DIAGNOSTIC}BlueZ did not connect the earbuds: {(call.Exception?.InnerException as DBusErrorReplyException)?.ErrorName ?? "no answer"}"),
            TaskContinuationOptions.OnlyOnFaulted);
        return true;
    }

    /// <summary>The profile object BlueZ calls for a service; registered with BlueZ the first time the service is opened.</summary>
    private Profile ProfileFor(DBusConnection connection, Guid service)
    {
        lock (_profiles)
        {
            if (_profiles.TryGetValue(service, out Profile? known)) return known;
            var profile = new Profile($"{PROFILE_PATH}/{_profiles.Count}");
            connection.AddMethodHandler(profile);
            try
            {
                MessageBuffer request;
                using (MessageWriter writer = connection.GetMessageWriter())
                {
                    writer.WriteMethodCallHeader(SERVICE, MANAGER_PATH, PROFILE_MANAGER, "RegisterProfile", "osa{sv}");
                    writer.WriteObjectPath(profile.Path);
                    writer.WriteString(service.ToString("D"));
                    ArrayStart options = writer.WriteDictionaryStart();
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString("Role");
                    writer.WriteVariant(VariantValue.String("client"));
                    // The app decides when to open the channel: a moment after the link comes up, as on Windows.
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString("AutoConnect");
                    writer.WriteVariant(VariantValue.Bool(false));
                    writer.WriteDictionaryEnd(options);
                    request = writer.CreateMessage();
                }
                connection.CallMethodAsync(request).GetAwaiter().GetResult();
            }
            catch
            {
                connection.RemoveMethodHandler(profile.Path);
                throw;
            }
            return _profiles[service] = profile;
        }
    }

    private static Task Call(DBusConnection connection, string path, string @interface, string member, string? argument)
    {
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(SERVICE, path, @interface, member, argument is null ? null : "s");
            if (argument is not null) writer.WriteString(argument);
            request = writer.CreateMessage();
        }
        return connection.CallMethodAsync(request);
    }

    private static Task<Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>>> ManagedObjects(DBusConnection connection)
    {
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(SERVICE, ROOT, OBJECT_MANAGER, "GetManagedObjects", null);
            request = writer.CreateMessage();
        }
        return connection.CallMethodAsync(request, static (Message message, object? _) =>
        {
            var objects = new Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>>();
            Reader reader = message.GetBodyReader();
            ArrayEnd end = reader.ReadDictionaryStart();
            while (reader.HasNext(end))
            {
                string path = reader.ReadObjectPathAsString();
                objects[path] = ReadInterfaces(ref reader);
            }
            return objects;
        }, null);
    }

    private static Dictionary<string, Dictionary<string, VariantValue>> ReadInterfaces(ref Reader reader)
    {
        var interfaces = new Dictionary<string, Dictionary<string, VariantValue>>();
        ArrayEnd end = reader.ReadDictionaryStart();
        while (reader.HasNext(end))
        {
            string name = reader.ReadString();
            interfaces[name] = ReadProperties(ref reader);
        }
        return interfaces;
    }

    private static Dictionary<string, VariantValue> ReadProperties(ref Reader reader)
    {
        var properties = new Dictionary<string, VariantValue>();
        ArrayEnd end = reader.ReadDictionaryStart();
        while (reader.HasNext(end))
        {
            string name = reader.ReadString();
            properties[name] = reader.ReadVariantValue();
        }
        return properties;
    }

    /// <summary>Asks to be told when BlueZ gains or loses an adapter or a device, and when one of their properties changes.</summary>
    private async Task Watch(DBusConnection connection)
    {
        await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Sender = SERVICE, Interface = OBJECT_MANAGER, Member = "InterfacesAdded" },
            static (Message message, object? _) =>
            {
                Reader reader = message.GetBodyReader();
                string path = reader.ReadObjectPathAsString();
                return (Path: path, Interfaces: ReadInterfaces(ref reader));
            },
            notification =>
            {
                if (notification.HasValue) Apply(notification.Value.Path, notification.Value.Interfaces, tell: true);
            }, false, ObserverFlags.None, null).ConfigureAwait(false);

        await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Sender = SERVICE, Interface = OBJECT_MANAGER, Member = "InterfacesRemoved" },
            static (Message message, object? _) =>
            {
                Reader reader = message.GetBodyReader();
                string path = reader.ReadObjectPathAsString();
                var names = new List<string>();
                ArrayEnd end = reader.ReadArrayStart(DBusType.String);
                while (reader.HasNext(end)) names.Add(reader.ReadString());
                return (Path: path, Names: names);
            },
            notification =>
            {
                if (notification.HasValue) Remove(notification.Value.Path, notification.Value.Names);
            }, false, ObserverFlags.None, null).ConfigureAwait(false);

        await connection.AddMatchAsync(
            // Every object of BlueZ's, told apart by the interface the change names. Narrowing the rule to
            // a part of the tree was refused by the bus (the library, 0.94.1, sends that key under a name of its own).
            new MatchRule { Type = MessageType.Signal, Sender = SERVICE, Interface = PROPERTIES, Member = "PropertiesChanged" },
            static (Message message, object? _) =>
            {
                Reader reader = message.GetBodyReader();
                string name = reader.ReadString();
                return (Path: message.PathAsString ?? "", Interface: name, Changed: ReadProperties(ref reader));
            },
            notification =>
            {
                if (notification.HasValue)
                    Apply(notification.Value.Path, new() { [notification.Value.Interface] = notification.Value.Changed }, tell: true);
            }, false, ObserverFlags.None, null).ConfigureAwait(false);
    }

    /// <summary>Takes in what BlueZ says of an adapter or a device and passes on what changed for the app.</summary>
    /// <param name="tell">False while the first list is read: the app asks for that state itself.</param>
    private void Apply(string path, Dictionary<string, Dictionary<string, VariantValue>> interfaces, bool tell)
    {
        (ulong Address, bool Connected)? link = null;
        bool? radio = null;
        (ulong Sender, int Signal, byte[] Data)? said = null;
        Action<ulong, int, byte[]>? heard;
        lock (_gate)
        {
            heard = _heard;
            if (interfaces.TryGetValue(ADAPTER, out var adapter))
            {
                bool before = _adapters.Values.Any(known => known.Powered);
                (ulong address, bool powered) = _adapters.GetValueOrDefault(path);
                if (adapter.TryGetValue("Address", out VariantValue addressValue) && addressValue.Type == VariantValueType.String) address = ParseAddress(addressValue.GetString());
                if (adapter.TryGetValue("Powered", out VariantValue poweredValue) && poweredValue.Type == VariantValueType.Bool) powered = poweredValue.GetBool();
                _adapters[path] = (address, powered);
                if (_adapters.Values.Any(known => known.Powered) != before) radio = !before;
            }
            if (interfaces.TryGetValue(DEVICE, out var properties))
            {
                if (!_devices.TryGetValue(path, out Device? device)) _devices[path] = device = new Device();
                bool before = device.Connected;
                if (properties.TryGetValue("Address", out VariantValue addressValue) && addressValue.Type == VariantValueType.String) device.Address = ParseAddress(addressValue.GetString());
                // The name the user gave the device, when there is one; that is the name Windows shows too.
                if (properties.TryGetValue("Name", out VariantValue name) && name.Type == VariantValueType.String && device.Name.Length == 0) device.Name = name.GetString();
                if (properties.TryGetValue("Alias", out VariantValue alias) && alias.Type == VariantValueType.String) device.Name = alias.GetString();
                if (properties.TryGetValue("Paired", out VariantValue paired) && paired.Type == VariantValueType.Bool) device.Paired = paired.GetBool();
                if (properties.TryGetValue("Connected", out VariantValue connected) && connected.Type == VariantValueType.Bool) device.Connected = connected.GetBool();
                if (properties.TryGetValue("Modalias", out VariantValue modalias) && modalias.Type == VariantValueType.String) device.AppleHeadset = PodsEar.ReadModalias(modalias.GetString()) ?? 0;
                if (device.Connected != before) link = (device.Address, device.Connected);
                // While BlueZ looks for devices, each advertisement comes as a change of these two.
                if (properties.TryGetValue("RSSI", out VariantValue signal) && signal.Type == VariantValueType.Int16) device.Signal = signal.GetInt16();
                if (heard is not null && properties.TryGetValue("ManufacturerData", out VariantValue made) && AppleData(made) is { } data)
                    said = (device.Address, device.Signal, data);
            }
        }
        if (said is var (sender, loud, bytes)) heard!(sender, loud, bytes);
        if (!tell) return;
        if (radio is bool present) _radioChanged?.Invoke(present);
        if (link is var (linkAddress, linkConnected)) _linkChanged?.Invoke(linkAddress, linkConnected);
    }

    private void Remove(string path, List<string> names)
    {
        ulong? dropped = null;
        bool? radio = null;
        lock (_gate)
        {
            if (names.Contains(DEVICE) && _devices.Remove(path, out Device? device) && device.Connected) dropped = device.Address;
            if (names.Contains(ADAPTER))
            {
                bool before = _adapters.Values.Any(known => known.Powered);
                _adapters.Remove(path);
                if (before && !_adapters.Values.Any(known => known.Powered)) radio = false;
            }
        }
        if (dropped is ulong address) _linkChanged?.Invoke(address, false);
        if (radio is not null) _radioChanged?.Invoke(false);
    }

    /// <summary>"AA:BB:CC:DD:EE:FF" as the number Windows uses: the last pair is the lowest byte.</summary>
    private static ulong ParseAddress(string text) =>
        ulong.TryParse(text.Replace(":", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong address) ? address : 0;

    /// <summary>The object BlueZ calls when a channel of the service is connected: it brings the socket.</summary>
    private sealed class Profile(string path) : IPathMethodHandler
    {
        private readonly Dictionary<string, TaskCompletionSource<SafeFileHandle>> _expected = [];

        public string Path => path;

        public bool HandlesChildPaths => false;

        /// <summary>The socket BlueZ will bring for a device, asked for just before BlueZ is told to connect.</summary>
        public Task<SafeFileHandle> Expect(string device)
        {
            var arrival = new TaskCompletionSource<SafeFileHandle>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_expected) _expected[device] = arrival;
            return arrival.Task;
        }

        /// <summary>Ends the wait that <see cref="Expect"/> started; a socket that arrives after all is closed.</summary>
        public void GiveUp(string device, Task<SafeFileHandle> arrival)
        {
            lock (_expected)
            {
                if (_expected.TryGetValue(device, out var waiting) && waiting.Task == arrival) _expected.Remove(device);
            }
            arrival.ContinueWith(late => late.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
        }

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            Message request = context.Request;
            if (request.InterfaceAsString != PROFILE)
            {
                context.ReplyUnknownMethodError();
                return default;
            }
            if (request.MemberAsString == "NewConnection")
            {
                Reader reader = request.GetBodyReader();
                string device = reader.ReadObjectPathAsString();
                SafeFileHandle? socket = reader.ReadHandle<SafeFileHandle>();
                TaskCompletionSource<SafeFileHandle>? arrival;
                lock (_expected) _expected.Remove(device, out arrival);
                // A socket nobody asked for is closed again: the app opens channels itself.
                if (socket is null || arrival is null || !arrival.TrySetResult(socket)) socket?.Dispose();
            }
            if (!context.NoReplyExpected)
            {
                using MessageWriter writer = context.CreateReplyWriter(null!);
                context.Reply(writer.CreateMessage());
            }
            return default;
        }
    }

    /// <summary>The connected socket BlueZ handed over; read and written with the C library's own calls.</summary>
    private sealed unsafe partial class Channel(SafeFileHandle socket) : IBluetoothChannel
    {
        private const short POLLIN = 0x001, POLLOUT = 0x004, POLLERR = 0x008, POLLNVAL = 0x020;
        private const int EINTR = 4, EAGAIN = 11, SHUT_RDWR = 2, MSG_NOSIGNAL = 0x4000;
        private const int SEND_WAIT_MS = 1000;

        [StructLayout(LayoutKind.Sequential)]
        private struct PollFd
        {
            public int Fd;
            public short Events, Returned;
        }

        [LibraryImport("libc", SetLastError = true)] private static partial nint recv(int socket, byte* buffer, nuint length, int flags);
        [LibraryImport("libc", SetLastError = true)] private static partial nint send(int socket, byte* buffer, nuint length, int flags);
        [LibraryImport("libc", SetLastError = true)] private static partial int poll(PollFd* sockets, nuint count, int milliseconds);
        [LibraryImport("libc", SetLastError = true)] private static partial int shutdown(int socket, int how);

        private int _closed;

        public int Receive(byte* buffer, int length)
        {
            if (!Hold()) return -1;
            try
            {
                // The socket may be a non-blocking one, as BlueZ uses them; waiting first makes the read behave either way.
                while (true)
                {
                    if (Wait(Fd, POLLIN, -1) < 0) return -1;
                    nint count = recv(Fd, buffer, (nuint)length, 0);
                    if (count >= 0 || Marshal.GetLastPInvokeError() is not (EAGAIN or EINTR)) return (int)count;
                }
            }
            finally { socket.DangerousRelease(); }
        }

        public int Send(byte* buffer, int length)
        {
            if (!Hold()) return -1;
            try
            {
                int sent = 0;
                while (sent < length)
                {
                    nint count = send(Fd, buffer + sent, (nuint)(length - sent), MSG_NOSIGNAL);
                    if (count > 0) sent += (int)count;
                    else if (Marshal.GetLastPInvokeError() is EAGAIN or EINTR && Wait(Fd, POLLOUT, SEND_WAIT_MS) > 0) continue;
                    else return -1;
                }
                return sent;
            }
            finally { socket.DangerousRelease(); }
        }

        public int WaitReadable(int milliseconds)
        {
            if (!Hold()) return -1;
            try { return Wait(Fd, POLLIN, milliseconds); }
            finally { socket.DangerousRelease(); }
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            // Wakes a read that is waiting; the socket itself goes once that read has returned.
            if (Hold())
            {
                shutdown(Fd, SHUT_RDWR);
                socket.DangerousRelease();
            }
            socket.Dispose();
        }

        private int Fd => (int)socket.DangerousGetHandle();

        /// <summary>Keeps the socket open until the matching release, also when another thread closes it meanwhile; false once it is closed.</summary>
        private bool Hold()
        {
            bool held = false;
            try { socket.DangerousAddRef(ref held); }
            catch (ObjectDisposedException) { }
            return held;
        }

        private static int Wait(int fd, short events, int milliseconds)
        {
            while (true)
            {
                var one = new PollFd { Fd = fd, Events = events };
                int ready = poll(&one, 1, milliseconds);
                if (ready < 0 && Marshal.GetLastPInvokeError() == EINTR) continue;
                if (ready > 0 && (one.Returned & (POLLERR | POLLNVAL)) != 0 && (one.Returned & events) == 0) return -1;
                return ready < 0 ? -1 : Math.Min(ready, 1);
            }
        }
    }
}
