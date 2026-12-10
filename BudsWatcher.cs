using System.Runtime.InteropServices;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>Why a popup is shown.</summary>
internal enum BudsEvent
{
    Connected,
    SwitchedToThisPc,
    /// <summary>An earbud's battery fell below <see cref="Scene.CRITICAL_BATTERY_PERCENT"/>.</summary>
    LowBattery,
}

/// <summary>What is known about the connected earbuds; values are null until the earbuds report them.</summary>
/// <param name="PlaceLeft">Where the left earbud is, a <see cref="BudsProperties"/> PLACE value.</param>
internal sealed record BudsStatus(string Name, int? BatteryLeft, int? BatteryRight, bool? OwnsAudio,
    int? PlaceLeft = null, int? PlaceRight = null, NoiseControl? Noise = null, BudsSettings? Settings = null);

/// <summary>
/// Waits for paired Galaxy Buds to connect to this PC, enables auto switch for it on every connection
/// (the earbuds forget the flag) and reports battery levels and audio switches.
/// Nothing here polls: Windows tells the app window when a Bluetooth device connects or disconnects,
/// and one thread sleeps in a read on the earbuds' channel. All state lives on the window's thread.
/// </summary>
internal sealed unsafe class BudsWatcher
{
    /// <summary>Posted by the channel thread; wParam is the session id.</summary>
    public const uint MSG_OPENED = WM_APP + 1, MSG_STATUS = WM_APP + 2, MSG_CLOSED = WM_APP + 3;
    /// <summary>From the settings thread: what the session knows of the earbuds' settings has changed.</summary>
    public const uint MSG_SETTINGS = WM_APP + 4;

    public const nuint CONNECT_TIMER = 10, RESYNC_TIMER = 11, ANSWER_TIMER = 12;
    // On 12-10 each of 32 answers came within the second after its message, the second copy of one within two.
    private const uint ANSWER_TIMEOUT_MS = 3000;

    private const string NAME_HINT = "Buds";
    // The earbuds push a state frame shortly after the channel opens; wait for it before writing.
    private const int SETTLE_MS = 4000;
    // The channel is not always ready the moment the Bluetooth link comes up.
    private const uint CONNECT_DELAY_MS = 1500;
    private const uint RETRY_BASE_MS = 2000;
    private const int MAX_ATTEMPTS = 5;
    private const long STABLE_MS = 60_000;
    // After the radio reappears or the PC wakes, Windows needs a moment before the radio answers.
    private const uint RESYNC_DELAY_MS = 3000;
    private const int READ_CHUNK_BYTES = 1024;
    private const int LOGGED_PAYLOAD_BYTES = 8;
    private const int UNKNOWN = 0xFF;
    private const int FLAG_SWITCHED_HERE = 1, FLAG_SETTLED = 2;
    // The service and the first byte of a frame of Buds2 and later, as GalaxyBudsClient's device list has them.

    private sealed class Session(int id, ulong address, string name, bool announce)
    {
        public readonly int Id = id;
        public readonly ulong Address = address;
        public readonly string Name = name;
        public bool Announce = announce;
        /// <summary>Set once the user has been told that a battery is low; one warning per connection.</summary>
        public bool LowKnown;
        public long OpenedAt;
        /// <summary>Closed by whichever thread swaps it for INVALID_SOCKET first.</summary>
        public nint Socket = INVALID_SOCKET;
        /// <summary>The settings channel; stays INVALID_SOCKET when another program has it.</summary>
        public nint SettingsSocket = INVALID_SOCKET;
        /// <summary>What the settings thread last read; null while that channel is not open.</summary>
        public BudsSettings? Settings;
    }

    private readonly nint _window;
    private readonly Dictionary<ulong, string> _candidates = [];
    private nint _radio, _radioNotification, _arrivalNotification;
    private ushort _hostTail;
    private Session? _session;
    private int _lastSessionId;
    private int _attempt;
    private ulong _pendingAddress;
    // A connect popup is shown only after the earbuds were seen disconnected, so starting the
    // app with earbuds already in use, or retrying after an error, stays silent.
    private bool _sawDisconnected;
    private bool _radioMissingLogged;

    /// <summary>The connected earbuds, or null.</summary>
    public BudsStatus? Status { get; private set; }

    /// <summary>Raised on the window's thread when <see cref="Status"/> changes.</summary>
    public event Action? StatusChanged;

    /// <summary>Raised on the window's thread when something worth a popup happens.</summary>
    public event Action<BudsEvent, BudsStatus>? Notify;

    /// <param name="window">The window that receives device notifications, timers and the channel thread's messages.</param>
    public BudsWatcher(nint window) => _window = window;

    public void Start()
    {
        byte* wsaData = stackalloc byte[512];
        int error = WSAStartup(0x0202, wsaData);
        if (error != 0) Log.Write($"ERROR: Winsock did not start, error {error}");

        // Tells us when a Bluetooth radio (re)appears, for example after the adapter dropped off USB.
        var filter = new DEV_BROADCAST_DEVICEINTERFACE_W
        {
            Size = (uint)sizeof(DEV_BROADCAST_DEVICEINTERFACE_W), DeviceType = DBT_DEVTYP_DEVICEINTERFACE,
            ClassGuid = GUID_BTHPORT_DEVICE_INTERFACE,
        };
        _arrivalNotification = RegisterDeviceNotificationW(_window, &filter, DEVICE_NOTIFY_WINDOW_HANDLE);
        if (_arrivalNotification == 0) Log.Write($"ERROR: no radio arrival notifications, error {Marshal.GetLastPInvokeError()}");

        Resync();
    }

    /// <summary>
    /// Sends the earbuds one message on their settings channel, if it is one this app sends at all,
    /// and shows what it sets at once; see <see cref="SettingsChannel.Sent"/>.
    /// </summary>
    public void SendSetting(byte message, ReadOnlySpan<byte> payload)
    {
        string what = $"settings message {message} {Convert.ToHexString(payload)}";
        Session? session = _session;
        nint socket = session is null ? INVALID_SOCKET : Volatile.Read(ref session.SettingsSocket);
        if (!SettingsChannel.MaySend(message, payload)) Log.Write($"{what} NOT sent: not a message this app sends");
        else if (message == SettingsChannel.MSG_FIND_START && !MayRing(Status)) Log.Write($"{what} NOT sent: an earbud may be in an ear");
        else if (socket == INVALID_SOCKET) Log.Write($"{what} NOT sent: settings channel not open");
        else if (Send(session!.Name, socket, SettingsChannel.Frame(message, payload), $"{what} sent", $"{what} NOT sent"))
        {
            // The settings thread changes the same value as the earbuds' messages come in.
            lock (session)
                if (session.Settings is { } known) session.Settings = SettingsChannel.Sent(known, message, payload);
            if (Status is { } shown) SetStatus(shown with { Settings = session.Settings });
            // ponytail: one timer for everything sent; a setting sent just before another waits that much longer.
            if (session.Settings is { Pending.Length: > 0 }) SetTimer(_window, ANSWER_TIMER, ANSWER_TIMEOUT_MS, 0);
        }
    }

    /// <summary>Whether the search sound may play: the earbuds have said where both are, and neither is in an ear.</summary>
    public static bool MayRing(BudsStatus? status) =>
        status is { PlaceLeft: not (null or BudsProperties.PLACE_IN_EAR), PlaceRight: not (null or BudsProperties.PLACE_IN_EAR) };

    private static string NameOf(NoiseControl? mode) =>
        mode switch { NoiseControl.Ambient => "ambient sound", NoiseControl.NoiseCancelling => "noise cancelling", _ => "off" };

    // The one place this app sends anything to the earbuds.
    private static bool Send(string name, nint socket, ReadOnlySpan<byte> frame, string done, string failed)
    {
        int sent;
        fixed (byte* p = frame) sent = send(socket, p, frame.Length, 0);
        Log.Write(sent == frame.Length ? $"{name}: {done}" : $"{name}: {failed}, error {Marshal.GetLastPInvokeError()}");
        return sent == frame.Length;
    }

    public void Stop()
    {
        KillTimer(_window, CONNECT_TIMER);
        KillTimer(_window, RESYNC_TIMER);
        KillTimer(_window, ANSWER_TIMER);
        if (_session is { } session) CloseSocket(session);
        CloseRadio("exit");
        if (_arrivalNotification != 0) UnregisterDeviceNotification(_arrivalNotification);
        _arrivalNotification = 0;
    }

    /// <summary>
    /// Opens the earbuds' other serial channel, the one their settings (noise control, touch lock) are
    /// changed on, for a few seconds and logs how much arrives. It sends nothing. Run next to the app
    /// ("--listen"), it shows whether the earbuds keep both channels open for one PC.
    /// </summary>
    /// <returns>0 when the channel opened.</returns>
    public static int Listen(int seconds)
    {
        byte* wsaData = stackalloc byte[512];
        WSAStartup(0x0202, wsaData);
        // Without a radio handle the search covers every radio of the PC.
        ulong address = new BudsWatcher(0).RefreshCandidates();
        nint socket = address == 0 ? INVALID_SOCKET : Native.socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
        var target = new SOCKADDR_BTH { AddressFamily = AF_BTH, Address = address, ServiceClassId = SettingsChannel.SERVICE_UUID };
        if (socket == INVALID_SOCKET || connect(socket, &target, sizeof(SOCKADDR_BTH)) != 0)
        {
            Log.Write(address == 0 ? "listen: no connected earbuds" : $"listen: second channel did not open, error {Marshal.GetLastPInvokeError()}");
            if (socket != INVALID_SOCKET) closesocket(socket);
            return 1;
        }
        Log.Write("listen: second channel open");

        byte* chunk = stackalloc byte[READ_CHUNK_BYTES];
        long until = Environment.TickCount64 + seconds * 1000L;
        int total = 0;
        string end = $"after {seconds} s";
        for (long wait; (wait = until - Environment.TickCount64) > 0;)
        {
            var read = new FD_SET_ONE { Count = 1, Socket = socket };
            var timeout = new TIMEVAL { Seconds = (int)(wait / 1000), Microseconds = (int)(wait % 1000) * 1000 };
            if (select(0, &read, null, null, &timeout) == 0) break;
            int count = recv(socket, chunk, READ_CHUNK_BYTES, 0);
            if (count <= 0)
            {
                end = count == 0 ? "by the earbuds" : $"with error {Marshal.GetLastPInvokeError()}";
                break;
            }
            total += count;
            // Only the message numbers are logged: the messages themselves hold serial numbers and addresses.
            var messages = new List<string>();
            for (int i = 0; i + 4 <= count && chunk[i] == SettingsChannel.FRAME_START; i += ((chunk[i + 1] | (chunk[i + 2] << 8)) & 0x3FF) + 4)
                messages.Add(chunk[i + 3].ToString("X2"));
            Log.Write($"{Log.DIAGNOSTIC}listen: {count} bytes, messages {string.Join(' ', messages)}");
        }
        closesocket(socket);
        Log.Write($"listen: second channel closed {end}, {total} bytes received");
        return 0;
    }

    /// <summary>Looks at what is connected right now. Called at start and after events that can hide a connection from us.</summary>
    public void Resync()
    {
        if (!OpenRadio())
        {
            SetStatus(null);
            return;
        }
        // A session that is running or about to be retried already covers the connection.
        if (_session is not null || _pendingAddress != 0) return;

        ulong connected = RefreshCandidates();
        if (connected == 0)
        {
            _sawDisconnected = true;
            return;
        }
        _attempt = 0;
        StartSession(connected);
    }

    /// <summary>Resyncs shortly, once the radio has had time to settle.</summary>
    public void ResyncSoon() => SetTimer(_window, RESYNC_TIMER, RESYNC_DELAY_MS, 0);

    public void OnTimer(nuint id)
    {
        KillTimer(_window, id);
        if (id == RESYNC_TIMER)
        {
            Resync();
        }
        else if (id == ANSWER_TIMER && _session is { } session)
        {
            BudsSettings? known, expired;
            lock (session) session.Settings = expired = (known = session.Settings) is null ? null : SettingsChannel.Expired(known);
            if (expired == known) return;
            Log.Write($"{session.Name}: settings message {string.Join(", ", known!.Pending.Select(sent => sent.Message))} not answered");
            if (Status is { } shown) SetStatus(shown with { Settings = expired });
        }
        else if (id == CONNECT_TIMER)
        {
            ulong address = _pendingAddress;
            _pendingAddress = 0;
            if (_session is null && address != 0 && _candidates.ContainsKey(address)) StartSession(address);
        }
    }

    /// <summary>Handles WM_DEVICECHANGE.</summary>
    public void OnDeviceChange(uint change, nint data)
    {
        if (data == 0) return;
        var header = (DEV_BROADCAST_HDR*)data;
        if (header->DeviceType == DBT_DEVTYP_DEVICEINTERFACE)
        {
            if (change == DBT_DEVICEARRIVAL)
            {
                Log.Write("Bluetooth radio arrived");
                ResyncSoon();
            }
            else if (change == DBT_DEVICEREMOVECOMPLETE)
            {
                CloseRadio("radio removed");
            }
            return;
        }
        if (header->DeviceType != DBT_DEVTYP_HANDLE) return;

        var handle = (DEV_BROADCAST_HANDLE*)data;
        switch (change)
        {
            // An open handle would keep a departing radio from being removed; let go at the first sign.
            case DBT_DEVICEQUERYREMOVE:
            case DBT_DEVICEREMOVEPENDING:
            case DBT_DEVICEREMOVECOMPLETE:
                CloseRadio($"radio is going away (0x{change:X})");
                break;
            case DBT_DEVICEQUERYREMOVEFAILED:
                ResyncSoon();
                break;
            case DBT_CUSTOMEVENT when handle->EventGuid == GUID_BLUETOOTH_HCI_EVENT:
                var info = (BTH_HCI_EVENT_INFO*)&handle->Data;
                // Every reported link change is logged; it is the first thing to look at when the
                // earbuds misbehave. Other devices' links are kept out of the history: an unpaired one
                // has been seen connecting (type 3) every few seconds for an hour.
                bool earbuds = _candidates.TryGetValue(info->Address, out string? known);
                Log.Write($"{(earbuds ? "" : Log.DIAGNOSTIC)}link type {info->ConnectionType} {(info->Connected != 0 ? "up" : "down")}: "
                    + (earbuds ? known : $"device ending in {info->Address & 0xFFFF:X4}"));
                if (info->ConnectionType == HCI_CONNECTION_TYPE_ACL) OnLink(info->Address, info->Connected != 0);
                break;
        }
    }

    /// <summary>What the channel thread knows, in the one number a window message carries: a byte per value, 0xFF for "not known".</summary>
    internal static nint Pack(BudsProperties properties, bool? ownsAudio, int flags) =>
        (nint)(properties.BatteryLeft ?? UNKNOWN)
        | ((nint)(properties.BatteryRight ?? UNKNOWN) << 8)
        | ((nint)(ownsAudio is bool owns ? (owns ? 1 : 0) : UNKNOWN) << 16)
        | ((nint)flags << 24)
        | ((nint)(properties.PlaceLeft ?? UNKNOWN) << 32)
        | ((nint)(properties.PlaceRight ?? UNKNOWN) << 40)
        | ((nint)(properties.Noise is { } noise ? (int)noise : UNKNOWN) << 48);

    internal static BudsStatus Unpack(string name, nint value)
    {
        int? At(int shift) => (int)((value >> shift) & 0xFF) is var part && part == UNKNOWN ? null : part;
        return new BudsStatus(name, At(0), At(8), At(16) is int owner ? owner != 0 : null, At(32), At(40), (NoiseControl?)At(48));
    }

    /// <summary>Handles the channel thread's messages.</summary>
    public void OnSessionMessage(uint message, int sessionId, nint value)
    {
        if (_session is not { } session || session.Id != sessionId) return;
        switch (message)
        {
            case MSG_OPENED:
                _sawDisconnected = false;
                session.OpenedAt = Environment.TickCount64;
                SetStatus(new BudsStatus(session.Name, null, null, null));
                break;

            case MSG_SETTINGS:
                if (Status is { } shown) SetStatus(shown with { Settings = Volatile.Read(ref session.Settings) });
                break;

            case MSG_STATUS:
                int flags = (int)((value >> 24) & 0xFF);
                BudsStatus status = Unpack(session.Name, value) with { Settings = Volatile.Read(ref session.Settings) };
                SetStatus(status);
                // The search sound is loud; it ends the moment an earbud goes into an ear.
                if (status.Settings is { Finding: true } && !MayRing(status)) SendSetting(SettingsChannel.MSG_FIND_STOP, []);
                bool batteriesKnown = status is { BatteryLeft: not null, BatteryRight: not null };
                bool low = status.BatteryLeft < Scene.CRITICAL_BATTERY_PERCENT || status.BatteryRight < Scene.CRITICAL_BATTERY_PERCENT;
                if (session.Announce && (batteriesKnown || (flags & FLAG_SETTLED) != 0))
                {
                    session.Announce = false;
                    // The connect card says so itself when a battery is low.
                    session.LowKnown = low;
                    Notify?.Invoke(BudsEvent.Connected, status);
                }
                if ((flags & FLAG_SWITCHED_HERE) != 0) Notify?.Invoke(BudsEvent.SwitchedToThisPc, status);
                if (low && !session.LowKnown && !session.Announce)
                {
                    session.LowKnown = true;
                    Log.Write($"{session.Name}: battery low ({Texts.Levels(status)})");
                    Notify?.Invoke(BudsEvent.LowBattery, status);
                }
                break;

            case MSG_CLOSED:
                _session = null;
                SetStatus(null);
                if (!IsConnected(session.Address))
                {
                    _sawDisconnected = true;
                    break;
                }
                // Still connected but the channel is gone: try again a few times, then wait for the next event.
                if (value != 0 && Environment.TickCount64 - session.OpenedAt >= STABLE_MS) _attempt = 0;
                if (_attempt >= MAX_ATTEMPTS)
                {
                    Log.Write($"{session.Name}: channel keeps failing; waiting for the next Bluetooth event");
                    break;
                }
                ConnectSoon(session.Address, RETRY_BASE_MS << _attempt++);
                break;
        }
    }

    private void OnLink(ulong address, bool connected)
    {
        if (connected)
        {
            if (_session is not null) return;
            // Earbuds paired after the app started are not in the list yet.
            if (!_candidates.ContainsKey(address)) RefreshCandidates();
            if (!_candidates.ContainsKey(address)) return;
            _attempt = 0;
            ConnectSoon(address, CONNECT_DELAY_MS);
            return;
        }

        if (!_candidates.ContainsKey(address)) return;
        _sawDisconnected = true;
        if (_pendingAddress == address)
        {
            _pendingAddress = 0;
            KillTimer(_window, CONNECT_TIMER);
        }
        // Wake the channel thread now instead of waiting for its read to notice.
        if (_session is { } session && session.Address == address) CloseSocket(session);
    }

    private void ConnectSoon(ulong address, uint delay)
    {
        _pendingAddress = address;
        SetTimer(_window, CONNECT_TIMER, delay, 0);
    }

    private void StartSession(ulong address)
    {
        _pendingAddress = 0;
        var session = new Session(++_lastSessionId, address, _candidates[address], _sawDisconnected);
        _session = session;
        nint window = _window;
        ushort hostTail = _hostTail;
        new Thread(() => RunSession(session, window, hostTail)) { IsBackground = true, Name = "earbuds channel" }.Start();
    }

    private void SetStatus(BudsStatus? status)
    {
        if (status == Status) return;
        Status = status;
        StatusChanged?.Invoke();
    }

    private bool OpenRadio()
    {
        if (_radio != 0) return true;

        uint parameters = sizeof(uint);
        nint radio;
        nint find = BluetoothFindFirstRadio(&parameters, &radio);
        if (find == 0)
        {
            if (!_radioMissingLogged) Log.Write($"no Bluetooth radio, error {Marshal.GetLastPInvokeError()}");
            _radioMissingLogged = true;
            return false;
        }
        BluetoothFindRadioClose(find);
        _radioMissingLogged = false;

        var info = new BLUETOOTH_RADIO_INFO { Size = (uint)sizeof(BLUETOOTH_RADIO_INFO) };
        uint error = BluetoothGetRadioInfo(radio, &info);
        if (error != 0)
        {
            Log.Write($"ERROR: radio did not answer, error {error}");
            CloseHandle(radio);
            return false;
        }
        _hostTail = (ushort)(info.Address & 0xFFFF);

        // Asks Windows to tell the window when a Bluetooth device connects or disconnects.
        var filter = new DEV_BROADCAST_HANDLE
        {
            Size = (uint)sizeof(DEV_BROADCAST_HANDLE), DeviceType = DBT_DEVTYP_HANDLE, Handle = radio,
            EventGuid = GUID_BLUETOOTH_HCI_EVENT,
        };
        _radioNotification = RegisterDeviceNotificationW(_window, &filter, DEVICE_NOTIFY_WINDOW_HANDLE);
        if (_radioNotification == 0) Log.Write($"ERROR: no connection notifications, error {Marshal.GetLastPInvokeError()}");
        _radio = radio;
        Log.Write($"radio open, address ends in {_hostTail:X4}");
        return true;
    }

    private void CloseRadio(string reason)
    {
        if (_radio == 0) return;
        if (_radioNotification != 0) UnregisterDeviceNotification(_radioNotification);
        CloseHandle(_radio);
        _radio = _radioNotification = 0;
        Log.Write($"radio closed: {reason}");
    }

    /// <summary>Rebuilds the list of paired earbuds from what Windows remembers; nothing goes over the air.</summary>
    /// <returns>The address of a connected one, or 0.</returns>
    private ulong RefreshCandidates()
    {
        int before = _candidates.Count;
        _candidates.Clear();
        ulong connected = 0;
        var search = new BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            Size = (uint)sizeof(BLUETOOTH_DEVICE_SEARCH_PARAMS), ReturnAuthenticated = 1, ReturnRemembered = 1, ReturnConnected = 1,
            Radio = _radio,
        };
        var device = new BLUETOOTH_DEVICE_INFO { Size = (uint)sizeof(BLUETOOTH_DEVICE_INFO) };
        nint find = BluetoothFindFirstDevice(&search, &device);
        if (find != 0)
        {
            do
            {
                string name = new(device.Name);
                if (!name.Contains(NAME_HINT, StringComparison.OrdinalIgnoreCase)) continue;
                _candidates[device.Address] = name;
                if (device.Connected != 0 && connected == 0) connected = device.Address;
            }
            while (BluetoothFindNextDevice(find, &device) != 0);
            BluetoothFindDeviceClose(find);
        }
        if (_candidates.Count != before) Log.Write($"paired earbuds found: {_candidates.Count}");
        return connected;
    }

    private bool IsConnected(ulong address)
    {
        if (_radio == 0) return false;
        var device = new BLUETOOTH_DEVICE_INFO { Size = (uint)sizeof(BLUETOOTH_DEVICE_INFO), Address = address };
        return BluetoothGetDeviceInfo(_radio, &device) == 0 && device.Connected != 0;
    }

    private static void CloseSocket(Session session)
    {
        nint socket = Interlocked.Exchange(ref session.Socket, INVALID_SOCKET);
        if (socket != INVALID_SOCKET) closesocket(socket);
        CloseSettings(session);
    }

    private static void CloseSettings(Session session)
    {
        nint socket = Interlocked.Exchange(ref session.SettingsSocket, INVALID_SOCKET);
        if (socket != INVALID_SOCKET) closesocket(socket);
    }

    /// <summary>
    /// The settings thread: holds the earbuds' other channel for as long as the first one is open,
    /// reads the earbuds' settings from it and lets <see cref="SendSetting"/> send on it.
    /// </summary>
    private static void RunSettings(Session session, nint window)
    {
        try
        {
            nint socket = Native.socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
            var address = new SOCKADDR_BTH { AddressFamily = AF_BTH, Address = session.Address, ServiceClassId = SettingsChannel.SERVICE_UUID };
            if (socket == INVALID_SOCKET || connect(socket, &address, sizeof(SOCKADDR_BTH)) != 0)
            {
                // ponytail: no second try; 10048 means another program, such as the earbuds' own app, has the channel.
                Log.Write($"{session.Name}: settings channel did not open, error {Marshal.GetLastPInvokeError()}");
                if (socket != INVALID_SOCKET) closesocket(socket);
                return;
            }
            Volatile.Write(ref session.SettingsSocket, socket);
            // The first channel may have gone while this one was opening; nobody else would close it then.
            if (Volatile.Read(ref session.Socket) == INVALID_SOCKET) return;
            Log.Write($"{session.Name}: settings channel open");

            Publish(new BudsSettings());
            byte* chunk = stackalloc byte[READ_CHUNK_BYTES];
            var buffer = new List<byte>();
            for (int count; (count = recv(socket, chunk, READ_CHUNK_BYTES, 0)) > 0;)
            {
                buffer.AddRange(new ReadOnlySpan<byte>(chunk, count));
                foreach (byte[] frame in Smep.TakeFrames(buffer, SettingsChannel.FRAME_START, SettingsChannel.FRAME_END))
                {
                    byte message = SettingsChannel.Message(frame);
                    ReadOnlySpan<byte> payload = SettingsChannel.Payload(frame);
                    BudsSettings known, read;
                    // SendSetting changes the same value from the app's own thread.
                    lock (session) session.Settings = read = SettingsChannel.Read(known = session.Settings!, message, payload);
                    // The short ones are the earbuds' answers; the long ones carry serial numbers and sensor data.
                    if (message is not (SettingsChannel.MSG_STATUS or SettingsChannel.MSG_EXTENDED_STATUS) && payload.Length <= LOGGED_PAYLOAD_BYTES)
                        Log.Write($"{Log.DIAGNOSTIC}settings message {message}: {Convert.ToHexString(payload)}");
                    // GalaxyBudsClient ends the test once its result is in.
                    if (message == SettingsChannel.MSG_FIT_RESULT)
                        Send(session.Name, socket, SettingsChannel.Frame(SettingsChannel.MSG_FIT_TEST, [0]), "fit test ended", "fit test NOT ended");
                    if (read == known) continue;
                    if (message == SettingsChannel.MSG_EXTENDED_STATUS && read.Extended != known.Extended)
                        Log.Write($"{Log.DIAGNOSTIC}settings status 97: {Convert.ToHexString(payload)}");
                    if ((read.CaseBattery, read.ChargingLeft, read.ChargingRight, read.ChargingCase) != (known.CaseBattery, known.ChargingLeft, known.ChargingRight, known.ChargingCase))
                        Log.Write($"{session.Name}: case battery {read.CaseBattery?.ToString() ?? "-"}, charging {(read.ChargingLeft ? "L" : "")}{(read.ChargingRight ? "R" : "")}{(read.ChargingCase ? "C" : "")}");
                    PostMessageW(window, MSG_SETTINGS, session.Id, 0);
                }
            }
            Log.Write($"{session.Name}: settings channel closed");
        }
        catch (Exception ex)
        {
            Log.Write($"ERROR (settings): {ex}");
        }
        finally
        {
            CloseSettings(session);
            Publish(null);
        }

        void Publish(BudsSettings? settings)
        {
            lock (session) session.Settings = settings;
            PostMessageW(window, MSG_SETTINGS, session.Id, 0);
        }
    }

    /// <summary>The channel thread: opens the earbuds' channel and sleeps in a read until they say something.</summary>
    private static void RunSession(Session session, nint window, ushort hostTail)
    {
        bool opened = false;
        try
        {
            nint socket = Native.socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
            if (socket == INVALID_SOCKET)
            {
                Log.Write($"{session.Name}: no socket, error {Marshal.GetLastPInvokeError()}");
                return;
            }
            Volatile.Write(ref session.Socket, socket);

            // Windows looks the channel number up from the service id itself.
            var address = new SOCKADDR_BTH { AddressFamily = AF_BTH, Address = session.Address, ServiceClassId = Smep.SERVICE_UUID };
            if (connect(socket, &address, sizeof(SOCKADDR_BTH)) != 0)
            {
                Log.Write($"{session.Name}: channel did not open, error {Marshal.GetLastPInvokeError()}");
                return;
            }
            opened = true;
            Log.Write($"{session.Name}: channel open");
            PostMessageW(window, MSG_OPENED, session.Id, 0);
            ReadChannel(session, socket, window, hostTail);
        }
        catch (Exception ex)
        {
            Log.Write($"ERROR (channel): {ex}");
        }
        finally
        {
            CloseSocket(session);
            PostMessageW(window, MSG_CLOSED, session.Id, opened ? 1 : 0);
        }
    }

    private static void ReadChannel(Session session, nint socket, nint window, ushort hostTail)
    {
        byte* chunk = stackalloc byte[READ_CHUNK_BYTES];
        var buffer = new List<byte>();
        var properties = new BudsProperties();
        int? flag = null;
        bool? ownsAudio = null;
        bool written = false;
        long writeAt = Environment.TickCount64 + SETTLE_MS;

        while (true)
        {
            if (!written)
            {
                long wait = writeAt - Environment.TickCount64;
                if (wait > 0)
                {
                    var read = new FD_SET_ONE { Count = 1, Socket = socket };
                    var timeout = new TIMEVAL { Seconds = (int)(wait / 1000), Microseconds = (int)(wait % 1000) * 1000 };
                    int ready = select(0, &read, null, null, &timeout);
                    if (ready < 0)
                    {
                        Log.Write($"{session.Name}: channel closed, error {Marshal.GetLastPInvokeError()}");
                        return;
                    }
                    if (ready == 0) continue;
                }
                else
                {
                    written = true;
                    if (flag != Smep.AUTO_SWITCH_ENABLED)
                        Send(Smep.EnableAutoSwitchFrame, $"auto-switch flag written (was: {flag?.ToString() ?? "unknown"})", "auto-switch flag NOT written");
                    // Earbuds that were already connected when the app started say nothing until something
                    // changes. Asked after the flag, so that the flag never depends on how they take the question.
                    Send(Smep.ReadStatesFrame, "state read requested", "state read NOT requested");
                    Post(FLAG_SETTLED);
                    // Opened only now, so that auto switch never waits for the second channel.
                    new Thread(() => RunSettings(session, window)) { IsBackground = true, Name = "earbuds settings" }.Start();
                    continue;
                }
            }

            int count = recv(socket, chunk, READ_CHUNK_BYTES, 0);
            if (count <= 0)
            {
                Log.Write(count == 0
                    ? $"{session.Name}: channel closed by earbuds"
                    : $"{session.Name}: channel closed, error {Marshal.GetLastPInvokeError()}");
                return;
            }
            buffer.AddRange(new ReadOnlySpan<byte>(chunk, count));

            bool changed = false;
            int flags = 0;
            foreach (byte[] frame in Smep.TakeFrames(buffer))
            {
                if (Smep.TryReadHostState(frame, hostTail, out HostState state))
                {
                    if (state.AutoSwitchVersion != flag)
                    {
                        flag = state.AutoSwitchVersion;
                        Log.Write($"{session.Name}: auto-switch flag: {flag}");
                    }
                    if (state.OwnsAudio != ownsAudio)
                    {
                        Log.Write($"{session.Name}: audio owner: {(state.OwnsAudio ? "this PC" : "other device")}");
                        if (state.OwnsAudio && ownsAudio == false) flags |= FLAG_SWITCHED_HERE;
                        ownsAudio = state.OwnsAudio;
                        changed = true;
                    }
                }
                else
                {
                    int? devices = properties.ConnectedDevices;
                    var levels = (properties.BatteryLeft, properties.BatteryRight);
                    var places = (properties.PlaceLeft, properties.PlaceRight);
                    NoiseControl? noise = properties.Noise;
                    bool propertyChanged = Smep.ReadProperties(frame, properties);
                    // ponytail: every frame is listed until it is known which values the earbuds send and what they mean; drop this line then.
                    Log.Write($"{Log.DIAGNOSTIC}{Smep.Describe(frame)}");
                    if (properties.ConnectedDevices != devices)
                        Log.Write($"{session.Name}: connected devices: {properties.ConnectedDevices}");
                    if ((properties.BatteryLeft, properties.BatteryRight) != levels)
                        Log.Write($"{session.Name}: battery left {properties.BatteryLeft?.ToString() ?? "-"}, right {properties.BatteryRight?.ToString() ?? "-"}");
                    // The history reads this line to tell earbuds put away from a link that dropped.
                    if ((properties.PlaceLeft, properties.PlaceRight) != places)
                        Log.Write($"{session.Name}: left {Place(properties.PlaceLeft)}, right {Place(properties.PlaceRight)}");
                    if (properties.Noise != noise)
                        Log.Write($"{session.Name}: noise control: {NameOf(properties.Noise)}");
                    // The device count is only logged; the window cares about batteries.
                    changed |= propertyChanged;
                }
            }
            if (changed) Post(flags | (written ? FLAG_SETTLED : 0));
        }

        void Send(ReadOnlySpan<byte> frame, string done, string failed) => BudsWatcher.Send(session.Name, socket, frame, done, failed);

        static string Place(int? place) => place switch
        {
            BudsProperties.PLACE_IN_EAR => "in ear",
            BudsProperties.PLACE_OUT => "out",
            BudsProperties.PLACE_IN_OPEN_CASE => "in open case",
            BudsProperties.PLACE_IN_CASE => "in case",
            null => "-",
            _ => $"state {place}",
        };

        void Post(int flags) => PostMessageW(window, MSG_STATUS, session.Id, Pack(properties, ownsAudio, flags));
    }
}
