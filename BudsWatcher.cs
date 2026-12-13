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
    /// <summary>The earbuds turned up near this PC without connecting to it.</summary>
    Nearby,
}

/// <summary>Whether the earbuds can be asked over to this PC, and how the last request stands.</summary>
internal enum TakeState { Unavailable, Ready, Asking, NoAnswer }

/// <summary>What is known about the connected earbuds; values are null until the earbuds report them.</summary>
/// <param name="PlaceLeft">Where the left earbud is, a <see cref="BudsProperties"/> PLACE value.</param>
internal sealed record BudsStatus(string Name, int? BatteryLeft, int? BatteryRight, bool? OwnsAudio,
    int? PlaceLeft = null, int? PlaceRight = null, NoiseControl? Noise = null, BudsSettings? Settings = null, bool Generic = false, int? Battery = null);

/// <summary>
/// Waits for paired Galaxy Buds to connect to this PC, enables auto switch for it whenever a connection does
/// not report the flag, and reports battery levels and audio switches.
/// Nothing here polls: Windows tells the app window when a Bluetooth device connects or disconnects,
/// and one thread sleeps in a read on the earbuds' channel. All state lives on the window's thread.
/// </summary>
internal sealed unsafe class BudsWatcher
{
    /// <summary>Posted by the channel thread; wParam is the session id.</summary>
    public const uint MSG_OPENED = WM_APP + 1, MSG_STATUS = WM_APP + 2, MSG_CLOSED = WM_APP + 3;
    /// <summary>From the settings thread: what the session knows of the earbuds' settings has changed.</summary>
    public const uint MSG_SETTINGS = WM_APP + 4;

    public const nuint CONNECT_TIMER = 10, RESYNC_TIMER = 11, ANSWER_TIMER = 12, TAKE_TIMER = 13, AUDIO_TIMER = 14, BATTERY_TIMER = 15;
    // On 12-11 the link came up within 5 seconds of each of 8 requests, and the channel opened about 2 seconds later.
    private const uint TAKE_TIMEOUT_MS = 15_000;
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
        /// <summary>The account value the earbuds hold for this PC, and how many devices they report connected.</summary>
        public int Account, Devices;
        /// <summary>Set once <see cref="SettingsChannel.MSG_DEVICE_CLASS"/> has gone out; once per connection.</summary>
        public bool ClassSent;
    }

    private static string DeviceFile(ulong address, string kind) =>
        Path.Combine(Path.GetDirectoryName(Log.FilePath)!, $"{kind}-{address:X12}");

    private static int Kept(ulong address, string kind)
    {
        try { return int.TryParse(File.ReadAllText(DeviceFile(address, kind)), out int value) && value is > 0 and <= 65535 ? value : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static void Keep(ulong address, string kind, int value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Log.FilePath)!);
            File.WriteAllText(DeviceFile(address, kind), value.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"{kind} NOT kept: {ex.Message}"); }
    }

    /// <summary>
    /// Tells the earbuds this PC is of the "phone" class, so that they keep it next to another PC.
    /// Waits until this PC holds an account value and is the only device connected.
    /// </summary>
    private static void SendClass(Session session)
    {
        nint socket = Volatile.Read(ref session.SettingsSocket);
        lock (session)
        {
            if (session.ClassSent || session.Account == 0 || session.Devices != 1 || socket == INVALID_SOCKET) return;
            session.ClassSent = true;
        }
        Send(session.Name, socket, SettingsChannel.Frame(SettingsChannel.MSG_DEVICE_CLASS, [SettingsChannel.CLASS_PHONE]), "device class sent: phone", "device class NOT sent");
    }

    private readonly nint _window;
    private readonly Nearby _nearby;
    private readonly Dictionary<ulong, string> _candidates = [];
    internal readonly record struct AudioDevice(string Name, bool Connected, int Id = 0, bool Busy = false, int? Battery = null);
    private readonly Dictionary<ulong, AudioDevice> _audioDevices = [];
    private readonly Dictionary<ulong, int> _audioIds = [];
    private int _nextAudioId;
    private ulong _audioPending, _audioFailed;
    public AudioDevice[] AudioDevices => [.. _audioDevices.Values];
    public BudsStatus? DisplayStatus => Display(Status, _audioDevices.Values);

    internal static BudsStatus? Display(BudsStatus? status, IEnumerable<AudioDevice> devices) =>
        status ?? (devices.FirstOrDefault(device => device.Connected) is { Connected: true } device
            ? new BudsStatus(device.Name, null, null, null, Generic: true, Battery: device.Battery) : null);

    public string AudioLabel(AudioDevice device) => device.Connected ? $"{device.Name}: {Texts.Connected}"
        : device.Busy ? $"{device.Name}: {Texts.Connecting}"
        : _audioDevices.Any(entry => entry.Key == _audioFailed && entry.Value.Id == device.Id) ? $"{device.Name}: {Texts.TakeAgain}"
        : $"{Texts.Connect}: {device.Name}";

    internal static ulong AudioAddress(IEnumerable<KeyValuePair<ulong, AudioDevice>> devices, int id) =>
        devices.FirstOrDefault(entry => entry.Value.Id == id && id != 0).Key;

    public void ConnectAudio(int id)
    {
        ulong address = AudioAddress(_audioDevices, id);
        if (address == 0 || _audioPending != 0 || !_audioDevices.TryGetValue(address, out AudioDevice device)) return;
        string name = device.Name;
        if (device.Connected || _audioDevices.Values.Count(value => value.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) != 1) return;
        _audioPending = address;
        _audioFailed = 0;
        _audioDevices[address] = device with { Busy = true };
        new Thread(() => Log.Write($"{name}: connect requested, {BtAudio.RequestConnect(name)} audio driver(s) took the request"))
            { IsBackground = true, Name = "audio connect" }.Start();
        SetTimer(_window, AUDIO_TIMER, TAKE_TIMEOUT_MS, 0);
        StatusChanged?.Invoke();
    }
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

    private TakeState _take = TakeState.Ready;

    /// <summary>Whether paired earbuds that are not connected here can be asked over, and how the last request stands.</summary>
    public TakeState Take => Status is not null || _candidates.Count != 1 || _audioDevices.Values.Count(device => device.Name.Equals(_candidates.Values.First(), StringComparison.OrdinalIgnoreCase)) > 1 ? TakeState.Unavailable : _take;

    /// <summary>Raised on the window's thread when <see cref="Status"/> or <see cref="Take"/> changes.</summary>
    public event Action? StatusChanged;

    /// <summary>Raised on the window's thread when something worth a popup happens.</summary>
    public event Action<BudsEvent, BudsStatus>? Notify;

    /// <param name="window">The window that receives device notifications, timers and the channel thread's messages.</param>
    public BudsWatcher(nint window)
    {
        _window = window;
        _nearby = new Nearby(window);
    }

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
        else if (!BudsSetting.Knows(Status?.Settings?.Confirmed)) Log.Write($"{what} NOT sent: model not confirmed");
        else if (message == SettingsChannel.MSG_FIND_START && !MayRing(Status)) Log.Write($"{what} NOT sent: an earbud may be in an ear");
        else if (socket == INVALID_SOCKET) Log.Write($"{what} NOT sent: settings channel not open");
        else if (Send(session!.Name, socket, SettingsChannel.Frame(message, payload), $"{what} sent", $"{what} NOT sent"))
        {
            // The settings thread changes the same value as the earbuds' messages come in.
            lock (session)
                if (session.Settings is { } known) session.Settings = SettingsChannel.Sent(known, message, payload);
            if (Status is { } shown) SetStatus(shown with { Settings = session.Settings });
            // One timer for everything sent; a setting sent just before another waits that much longer.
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
        KillTimer(_window, AUDIO_TIMER);
        KillTimer(_window, BATTERY_TIMER);
        if (_session is { } session) CloseSocket(session);
        _nearby.Stop();
        CloseRadio("exit");
        if (_arrivalNotification != 0) UnregisterDeviceNotification(_arrivalNotification);
        _arrivalNotification = 0;
    }

    /// <summary>Looks at what is connected right now. Called at start and after events that can hide a connection from us.</summary>
    public void Resync()
    {
        if (!OpenRadio())
        {
            SetStatus(null);
            ListenWhileAway();
            return;
        }
        // A session that is running or about to be retried already covers the connection.
        ulong connected = RefreshCandidates();
        if (_session is not null || _pendingAddress != 0) return;
        if (connected == 0)
        {
            _sawDisconnected = true;
            ListenWhileAway();
            return;
        }
        _attempt = 0;
        StartSession(connected);
    }

    /// <summary>
    /// Listens for the earbuds' advertisement exactly while paired earbuds are not connected to this PC:
    /// that is when a card can offer them, and listening then cannot disturb their audio here.
    /// </summary>
    private void ListenWhileAway(bool afterDisconnect = false)
    {
        if (_radio != 0 && _session is null && _pendingAddress == 0 && _candidates.Count == 1) _nearby.Listen(Kept(_candidates.Keys.First(), "owner-id"), afterDisconnect);
        else _nearby.Stop();
    }

    /// <summary>Handles <see cref="Nearby.MSG_HEARD"/>.</summary>
    public void OnHeard(nint what)
    {
        if (!_nearby.OnHeard(what, Environment.TickCount64)) return;
        if (Take is TakeState.Ready or TakeState.NoAnswer) Notify?.Invoke(BudsEvent.Nearby, new BudsStatus(_candidates.Values.First(), null, null, null));
        else Log.Write($"{Log.DIAGNOSTIC}no card for the earbuds nearby: {Take}");
    }

    /// <summary>
    /// Asks Windows to connect the paired earbuds to this PC. Whether a device that has them stays
    /// connected is the earbuds' decision; see "Two PCs" in docs/PROTOCOL.md.
    /// </summary>
    public void TakeHere()
    {
        if (Take is not (TakeState.Ready or TakeState.NoAnswer)) return;
        // ponytail: the first paired pair. A choice between pairs when someone has two.
        string name = _candidates.Values.First();
        _take = TakeState.Asking;
        // Activating the audio drivers can take a moment; the window's thread does not wait for it.
        new Thread(() => Log.Write($"{name}: asked over to this PC, {BtAudio.RequestConnect(name)} audio driver(s) took the request"))
            { IsBackground = true, Name = "earbuds connect" }.Start();
        SetTimer(_window, TAKE_TIMER, TAKE_TIMEOUT_MS, 0);
        StatusChanged?.Invoke();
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
        else if (id == BATTERY_TIMER)
        {
            RefreshCandidates();
            StatusChanged?.Invoke();
        }
        else if (id == AUDIO_TIMER)
        {
            ulong address = _audioPending;
            _audioPending = 0;
            if (address != 0 && !IsConnected(address))
            {
                _audioFailed = address;
                Log.Write("audio device did not connect before timeout");
            }
            RefreshCandidates();
            StatusChanged?.Invoke();
        }
        else if (id == TAKE_TIMER)
        {
            _take = Status is null ? TakeState.NoAnswer : TakeState.Ready;
            if (Status is null) Log.Write("the earbuds did not come over");
            StatusChanged?.Invoke();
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
                if (info->ConnectionType == HCI_CONNECTION_TYPE_ACL)
                {
                    if (_audioDevices.TryGetValue(info->Address, out AudioDevice audio))
                    {
                        bool connected = info->Connected != 0;
                        _audioDevices[info->Address] = audio with { Connected = connected, Busy = connected ? false : audio.Busy, Battery = connected ? audio.Battery : null };
                        if (connected) SetTimer(_window, BATTERY_TIMER, 5000, 0);
                        if (connected && _audioPending == info->Address)
                        {
                            _audioPending = _audioFailed = 0;
                            KillTimer(_window, AUDIO_TIMER);
                            Log.Write($"{audio.Name}: connected");
                        }
                        StatusChanged?.Invoke();
                    }
                    OnLink(info->Address, info->Connected != 0);
                }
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
                    ListenWhileAway(afterDisconnect: true);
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
        ListenWhileAway(afterDisconnect: true);
    }

    private void ConnectSoon(ulong address, uint delay)
    {
        _pendingAddress = address;
        SetTimer(_window, CONNECT_TIMER, delay, 0);
        ListenWhileAway();
    }

    private void StartSession(ulong address)
    {
        _pendingAddress = 0;
        var session = new Session(++_lastSessionId, address, _candidates[address], _sawDisconnected);
        _session = session;
        ListenWhileAway();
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
        _nearby.Stop();
        Log.Write($"radio closed: {reason}");
    }

    /// <summary>Rebuilds the list of paired earbuds from what Windows remembers; nothing goes over the air.</summary>
    /// <returns>The address of a connected one, or 0.</returns>
    private ulong RefreshCandidates()
    {
        int before = _candidates.Count;
        _candidates.Clear();
        _audioDevices.Clear();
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
                // Bluetooth class 0x04 is audio/video; include paired headphones, headsets and speakers.
                if (((device.ClassOfDevice >> 8) & 0x1F) == 4 && (device.Authenticated != 0 || device.Remembered != 0))
                {
                    if (!_audioIds.TryGetValue(device.Address, out int id)) _audioIds[device.Address] = id = ++_nextAudioId;
                    _audioDevices[device.Address] = new AudioDevice(name, device.Connected != 0, id, device.Address == _audioPending,
                        device.Connected != 0 ? BluetoothBattery.Read(device.Address) : null);
                }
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
                // No second try; 10048 means another program, such as the earbuds' own app, has the channel.
                Log.Write($"{session.Name}: settings channel did not open, error {Marshal.GetLastPInvokeError()}");
                if (socket != INVALID_SOCKET) closesocket(socket);
                return;
            }
            Volatile.Write(ref session.SettingsSocket, socket);
            // The first channel may have gone while this one was opening; nobody else would close it then.
            if (Volatile.Read(ref session.Socket) == INVALID_SOCKET) return;
            Log.Write($"{session.Name}: settings channel open");
            SendClass(session);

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
        bool written = false, accountWritten = false, flagWritten = false;
        int? reported = null;
        long writeAt = Environment.TickCount64 + SETTLE_MS;
        Send(Smep.ReadStatesFrame, "state read requested", "state read NOT requested");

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
                    if (flag is not null && flag != Smep.AUTO_SWITCH_ENABLED)
                    {
                        flagWritten = true;
                        Send(Smep.EnableAutoSwitchFrame, $"auto-switch flag written (was: {flag})", "auto-switch flag NOT written");
                        // The short frame that sets the flag clears the value (seen on 12-11).
                        session.Account = 0;
                    }
                    // Not left to the next state frame: earbuds taken out of the case sent none after this
                    // point, and the other PC joined 5 seconds later (12-11).
                    if (flag is not null) WriteAccount();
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
                    if (state.OtherAccount != 0 && state.OtherAccount != Kept(session.Address, "account")) Keep(session.Address, "account", state.OtherAccount);
                    if (state.OwnerId != 0 && state.OwnerId != Kept(session.Address, "owner-id")) Keep(session.Address, "owner-id", state.OwnerId);
                    if (state.Account != reported)
                    {
                        reported = state.Account;
                        Log.Write($"{session.Name}: account value: {(reported != 0 ? "held" : "none")}");
                    }
                    // A report of none after this PC wrote the value may be older than the write.
                    if (state.Account != 0 || !accountWritten) session.Account = state.Account;
                    if (written && !flagWritten && state.AutoSwitchVersion != Smep.AUTO_SWITCH_ENABLED)
                    {
                        flagWritten = true;
                        Send(Smep.EnableAutoSwitchFrame, $"auto-switch flag written (was: {state.AutoSwitchVersion})", "auto-switch flag NOT written");
                        session.Account = 0;
                    }
                    if (written) WriteAccount();
                    SendClass(session);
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
                    // Every frame is listed until it is known which values the earbuds send and what they mean; drop this line then.
                    Log.Write($"{Log.DIAGNOSTIC}{Smep.Describe(frame)}");
                    if (properties.ConnectedDevices != devices)
                    {
                        Log.Write($"{session.Name}: connected devices: {properties.ConnectedDevices}");
                        session.Devices = properties.ConnectedDevices ?? 0;
                        SendClass(session);
                    }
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

        bool Send(ReadOnlySpan<byte> frame, string done, string failed) => BudsWatcher.Send(session.Name, socket, frame, done, failed);

        // Once per connection, and only after the flag is settled. Taken as held from the write on,
        // so that the device class does not wait for the earbuds to report the value back.
        void WriteAccount()
        {
            int account = Kept(session.Address, "account");
            if (accountWritten || account == 0 || session.Account == account) return;
            accountWritten = true;
            if (Send(Smep.AccountFrame(account), "account value written", "account value NOT written")) session.Account = account;
        }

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
