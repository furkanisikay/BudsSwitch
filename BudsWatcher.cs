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
    int? PlaceLeft = null, int? PlaceRight = null, NoiseControl? Noise = null, BudsSettings? Settings = null)
{
    /// <summary>The product number of an Apple headset, by which it is drawn; 0 for Galaxy Buds.</summary>
    public ushort Model { get; init; }
}

/// <summary>
/// Waits for paired Galaxy Buds to connect to this PC, enables auto switch for it whenever a connection does
/// not report the flag, and reports battery levels and audio switches.
/// Nothing here polls Galaxy Buds: Windows tells the app window when a Bluetooth device connects or
/// disconnects, and one thread sleeps in a read on the earbuds' channel. An Apple headset has a channel
/// to sleep on only where the system lets a program open it (see <see cref="Aap"/>; Windows does not):
/// without it, a timer has the system listen for the headset's advertisement now and then while it is
/// connected (see <see cref="PodsEar"/>). All state lives on the window's thread.
/// </summary>
internal sealed unsafe class BudsWatcher
{
    /// <summary>Posted by the channel thread; wParam is the session id.</summary>
    public const uint MSG_OPENED = WM_APP + 1, MSG_STATUS = WM_APP + 2, MSG_CLOSED = WM_APP + 3;
    /// <summary>From the settings thread: what the session knows of the earbuds' settings has changed.</summary>
    public const uint MSG_SETTINGS = WM_APP + 4;
    /// <summary>From the thread of an Apple headset's channel; wParam is the session id, lParam one of the PODS values.</summary>
    public const uint MSG_PODS = WM_APP + 8;
    private const nint PODS_CLOSED = 0, PODS_OPENED = 1, PODS_STATUS = 2, PODS_SETTLED = 4;
    // LibrePods asks again when no battery level has come two seconds after its request.
    private const int PODS_ANSWER_MS = 2000;
    private const int PODS_CHANNEL_ATTEMPTS = 3;

    public const nuint CONNECT_TIMER = 10, RESYNC_TIMER = 11, ANSWER_TIMER = 12, TAKE_TIMER = 13, PODS_TIMER = 14;
    // An Apple headset is listened for this long, then left alone this long: scanning shares the radio with
    // the sound that is playing. Neither time was measured with AirPods.
    private const uint PODS_LISTEN_MS = 20_000, PODS_PAUSE_MS = 120_000;
    // After the first advertisement that fits, the others in reach get this long to be heard too: the loudest is believed.
    private const uint PODS_SETTLE_MS = 4000;
    // Levels nobody has confirmed for this long are no longer shown.
    private const long PODS_STALE_MS = 600_000;
    // What a headset said this long before it connected still counts as its levels at the start.
    private const long PODS_CARRY_MS = 30_000;
    // For this PC's media a headset is asked over when it was heard this recently, at most this often, and
    // not in the first seconds after it left: a phone that took it to play needs that long to say so.
    // NTPods, which runs on real AirPods, asks eight times in 39 seconds and found a phone's chime to take them.
    private const long PODS_RECENT_MS = 15_000, PODS_LEFT_MS = 5000;
    private const int PODS_MEDIA_ASKS = 3;
    // Media that starts again within this time of the last asking does not begin a new count; NTPods waits as long.
    private const long PODS_MEDIA_COOL_MS = 60_000;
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
        /// <summary>The product number of an Apple headset; 0 for Galaxy Buds.</summary>
        public ushort Model;
        public long HeardAt;
        /// <summary>
        /// An Apple headset's own channel (see <see cref="Aap"/>) is open, or being opened; kept by the
        /// window's thread. While it is not open the headset is only heard (see <see cref="PodsEar"/>).
        /// </summary>
        public bool Channel, Opening;
        public int ChannelAttempts;
        /// <summary>What the headset last said on its channel; written by the channel's thread.</summary>
        public BudsStatus? Reported;
        /// <summary>Set when the session is over, for a channel thread that has not opened its socket yet.</summary>
        public volatile bool Ended;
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

    private static readonly string ACCOUNT_FILE = Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "account");
    private static readonly string OWNER_ID_FILE = Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "owner-id");
    private static readonly string PODS_AUTO_FILE = Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "pods-auto");
    private static int? _account, _ownerId, _podsAuto;

    /// <summary>
    /// The account value last seen on a device connected alongside (a phone, or a PC that copied a
    /// phone's), kept in a file next to the log for connections without that device; 0 when none was seen.
    /// </summary>
    private static int KnownAccount => _account ??= Kept(ACCOUNT_FILE);

    /// <summary>
    /// The id by which the earbuds' advertisement is told from other people's (see <see cref="Nearby"/>),
    /// last seen on a phone connected alongside and kept like the account value; 0 when none was seen.
    /// </summary>
    private static int KnownOwnerId => _ownerId ??= Kept(OWNER_ID_FILE);

    private static int Kept(string file) => File.Exists(file) && int.TryParse(File.ReadAllText(file), out int kept) ? kept : 0;

    private static void Keep(ref int? known, string file, int value)
    {
        known = value;
        try
        {
            File.WriteAllText(file, value.ToString());
            Log.Write($"{Log.DIAGNOSTIC}{Path.GetFileName(file)} kept");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"{Path.GetFileName(file)} NOT kept: {ex.Message}"); }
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
    private readonly PodsEar _pods;
    /// <summary>A stretch of listening for the connected Apple headset is under way, whether or not Windows could start it.</summary>
    private bool _podsStretch;
    // Whether a headset that is away has newly come out, and has newly been put into an ear: the same
    // reckoning as for Galaxy Buds that turn up nearby, of which only Nearby.IsNews is used here.
    private readonly Nearby _podsOut = new(0), _podsWorn = new(0);
    /// <summary>The pair the card that is up offers.</summary>
    private string? _offered;
    private readonly PcMedia _media;
    /// <summary>How often the Apple headset was asked over for this PC's media since that began to play or the headset was last put away.</summary>
    private int _mediaAsks;
    private long _mediaAskedAt = -PODS_MEDIA_COOL_MS;
    private long _podsLeftAt = -PODS_LEFT_MS;
    private readonly Dictionary<ulong, string> _candidates = [];
    /// <summary>The candidates that are Apple headsets, with their product numbers.</summary>
    private Dictionary<ulong, ushort> _apple = [];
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
    public TakeState Take => Status is not null || _candidates.Count == 0 ? TakeState.Unavailable : _take;

    /// <summary>Raised on the window's thread when <see cref="Status"/> or <see cref="Take"/> changes.</summary>
    public event Action? StatusChanged;

    /// <summary>Raised on the window's thread when something worth a popup happens.</summary>
    public event Action<BudsEvent, BudsStatus>? Notify;

    /// <param name="window">The window that receives device notifications, timers and the channel thread's messages.</param>
    public BudsWatcher(nint window)
    {
        _window = window;
        _nearby = new Nearby(window);
        _pods = new PodsEar(window);
        _media = new PcMedia(window);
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
        mode switch { NoiseControl.Ambient => "ambient sound", NoiseControl.NoiseCancelling => "noise cancelling", NoiseControl.Adaptive => "adaptive", _ => "off" };

    /// <summary>
    /// Asks the connected Apple headset for a listening mode, on its own channel. What is shown changes
    /// when the headset reports the mode it took, which need not be the one asked for.
    /// </summary>
    public void SetPodsNoise(NoiseControl mode)
    {
        string what = $"listening mode {NameOf(mode)}";
        if (_session is { Model: not 0, Channel: true } session && Volatile.Read(ref session.Socket) is var socket && socket != INVALID_SOCKET)
            SendPods(session.Name, socket, Aap.NoiseFrame(mode), $"{what} asked", $"{what} NOT asked");
        else Log.Write($"{what} NOT asked: the headset's channel is not open");
    }

    /// <summary>Sends an Apple headset one of the four messages this app sends it; see <see cref="Aap.MaySend"/>.</summary>
    private static bool SendPods(string name, nint socket, ReadOnlySpan<byte> frame, string done, string failed)
    {
        if (Aap.MaySend(frame)) return Send(name, socket, frame, done, failed);
        Log.Write($"{name}: {failed}: not a message this app sends");
        return false;
    }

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
        KillTimer(_window, PODS_TIMER);
        if (_session is { } session) CloseSocket(session);
        _nearby.Stop();
        _pods.Stop();
        _media.Stop();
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
        if (_session is { Model: not 0 } pods)
        {
            // No channel ends when an Apple headset goes without a word, after sleep for one.
            if (!IsConnected(pods.Address)) EndPods();
            else
            {
                if (!_podsStretch && !pods.Channel) ListenForPods(pods);
                // A channel that did not open, or closed while the headset stayed, gets another try.
                OpenPodsChannel(pods);
            }
        }
        // A session that is running or about to be retried already covers the connection.
        if (_session is not null || _pendingAddress != 0) return;

        ulong connected = RefreshCandidates();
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
        bool away = _radio != 0 && _session is null && _pendingAddress == 0;
        if (away && Candidate(galaxyOnly: true) is not null) _nearby.Listen(KnownOwnerId, afterDisconnect);
        else _nearby.Stop();

        if (away && ApplePair() is var (_, model))
        {
            // A headset that has just left went to another device: nothing is offered and nothing is asked
            // of it until it has been silent for a while, or was put away and taken out again.
            if (afterDisconnect)
            {
                _podsOut.Listen(0, afterDisconnect: true);
                _podsWorn.Listen(0, afterDisconnect: true);
            }
            _pods.Listen(model, away: true);
            // What this PC plays matters only for asking the headset over by itself.
            if (PodsAuto) _media.Start();
        }
        // A session with an Apple headset listens in stretches of its own.
        else if (_session is not { Model: not 0 }) _pods.Stop();
    }

    /// <summary>The paired Apple headset that is listened for and offered: its address and product number.</summary>
    // ponytail: the first one. A choice when someone has two pairs of AirPods.
    private (ulong Address, ushort Model)? ApplePair() =>
        _apple.FirstOrDefault(pair => _candidates.ContainsKey(pair.Key)) is { Key: not 0 } pair ? (pair.Key, pair.Value) : null;

    /// <summary>Whether an Apple headset is paired.</summary>
    public bool HasPods => ApplePair() is not null;

    /// <summary>Whether <see cref="PodsAuto"/> means something: an Apple headset is paired, and this program can hear what it broadcasts.</summary>
    public bool CanAskPods => HasPods && PodsEar.CanListen;

    /// <summary>
    /// Whether a paired Apple headset is asked over without a card when it is put into an ear close by
    /// and says it is connected to nothing. Kept in a file next to the log; off until the user turns it on.
    /// </summary>
    public static bool PodsAuto
    {
        get => (_podsAuto ??= Kept(PODS_AUTO_FILE)) == 1;
        set => Keep(ref _podsAuto, PODS_AUTO_FILE, value ? 1 : 0);
    }

    /// <summary>Handles <see cref="Nearby.MSG_HEARD"/>.</summary>
    public void OnHeard(nint what)
    {
        if (!_nearby.OnHeard(what, Environment.TickCount64)) return;
        if (Take is (TakeState.Ready or TakeState.NoAnswer) && Candidate(galaxyOnly: true) is { } galaxy) Offer(new BudsStatus(galaxy, null, null, null));
        else Log.Write($"{Log.DIAGNOSTIC}no card for the earbuds nearby: {Take}");
    }

    /// <summary>Shows the card that offers a pair that is near, and remembers which pair its button is for.</summary>
    private void Offer(BudsStatus pair)
    {
        _offered = pair.Name;
        Notify?.Invoke(BudsEvent.Nearby, pair);
    }

    /// <summary>
    /// What a paired Apple headset that is not connected said (the bits of <see cref="PodsEar.AWAY"/>).
    /// Out of its case or in an ear, and connected to nothing, it is offered on a card once; with
    /// <see cref="PodsAuto"/> on, it is asked over without a card when it is in an ear close by.
    /// Any other state of its connection counts as busy: it may be playing on a phone.
    /// </summary>
    private void OnPodsAway(nint said)
    {
        if (_session is not null || _pendingAddress != 0 || ApplePair() is not var (address, model)) return;
        long now = Environment.TickCount64;
        bool free = (said & PodsEar.FREE) != 0, inEar = (said & PodsEar.IN_EAR) != 0;
        bool worn = _podsWorn.IsNews(free && inEar && (said & PodsEar.NEAR) != 0, now);
        bool appeared = _podsOut.IsNews(free && (inEar || (said & PodsEar.LID_OPEN) != 0), now);
        // Out of the ears ends the asking for this PC's media; back in, it may be asked anew.
        if (!inEar) _mediaAsks = 0;
        if (Take is not (TakeState.Ready or TakeState.NoAnswer)) return;
        string name = _candidates[address];
        if (worn && PodsAuto)
        {
            Log.Write($"{name}: put into an ear near this PC and connected to nothing; asking it over");
            TakeHere(name);
        }
        else if (BringForMedia("this PC is playing")) { }
        else if (appeared)
        {
            Log.Write($"{Log.DIAGNOSTIC}{name}: heard nearby, connected to nothing");
            Offer(new BudsStatus(name, null, null, null) { Model = model });
        }
    }

    /// <summary>Begins or ends watching what this PC plays; called when <see cref="PodsAuto"/> is turned on or off.</summary>
    public void WatchMedia(bool watch)
    {
        if (watch) _media.Start();
        else _media.Stop();
    }

    /// <summary>Handles <see cref="PcMedia.MSG_PLAYING"/>: media began to play on this PC, or the last of it stopped.</summary>
    public void OnPcMedia(bool playing)
    {
        if (!playing) return;
        // Media that starts anew is a new reason to ask, unless the asking has only just stopped: a player
        // that pauses when its sound goes away and plays on by itself must not start the pulling again.
        if (Environment.TickCount64 - _mediaAskedAt > PODS_MEDIA_COOL_MS) _mediaAsks = 0;
        BringForMedia("this PC started to play");
    }

    /// <summary>
    /// The rule for media, after the order Apple's own devices keep and NTPods found on real AirPods: a
    /// call comes before media someone started, and that before a sound in the background. While this PC
    /// plays media, a paired Apple headset that is worn close by and says it is connected to nothing, or
    /// to a device that plays nothing, is asked over. One that says it plays or is in a call is left alone.
    /// </summary>
    /// <returns>Whether it was asked.</returns>
    private bool BringForMedia(string why)
    {
        if (!PodsAuto || !_media.Playing || _session is not null || _pendingAddress != 0 || ApplePair() is not var (address, _)) return false;
        if (Take is not (TakeState.Ready or TakeState.NoAnswer) || _mediaAsks >= PODS_MEDIA_ASKS) return false;
        long now = Environment.TickCount64;
        nint said = _pods.LastSaid(now, PODS_RECENT_MS);
        bool worn = (said & PodsEar.IN_EAR) != 0 && (said & PodsEar.NEAR) != 0, unused = (said & (PodsEar.FREE | PodsEar.IDLE)) != 0;
        if (!worn || !unused || now - _podsLeftAt < PODS_LEFT_MS) return false;
        // Counted whether or not the pair comes: one that came and was taken again counts as well, so a
        // phone and this PC cannot go on pulling it from each other.
        _mediaAsks++;
        _mediaAskedAt = now;
        string name = _candidates[address];
        Log.Write($"{name}: worn near this PC and not in use; asking it over because {why} ({_mediaAsks} of {PODS_MEDIA_ASKS})");
        TakeHere(name);
        return true;
    }

    /// <summary>
    /// Asks Windows to connect the paired earbuds to this PC. Whether a device that has them stays
    /// connected is the earbuds' decision; see "Two PCs" in docs/PROTOCOL.md.
    /// </summary>
    /// <param name="name">The pair to ask; without one, Galaxy Buds before an Apple headset.</param>
    public void TakeHere(string? name = null)
    {
        if (Take is not (TakeState.Ready or TakeState.NoAnswer)) return;
        name ??= Candidate(galaxyOnly: false)!;
        _take = TakeState.Asking;
        // Activating the audio drivers can take a moment; the window's thread does not wait for it.
        new Thread(() => Log.Write($"{name}: asked over to this PC, {BtAudio.RequestConnect(name)} audio driver(s) took the request"))
            { IsBackground = true, Name = "earbuds connect" }.Start();
        SetTimer(_window, TAKE_TIMER, TAKE_TIMEOUT_MS, 0);
        StatusChanged?.Invoke();
    }

    /// <summary>The button of the card that offered a pair: asks that pair over.</summary>
    public void TakeOffered() => TakeHere(_offered is { } name && _candidates.ContainsValue(name) ? name : null);

    /// <summary>Resyncs shortly, once the radio has had time to settle.</summary>
    public void ResyncSoon() => SetTimer(_window, RESYNC_TIMER, RESYNC_DELAY_MS, 0);

    public void OnTimer(nuint id)
    {
        KillTimer(_window, id);
        if (id == RESYNC_TIMER)
        {
            Resync();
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
        else if (id == PODS_TIMER && _session is { Model: not 0, Channel: false } pods)
        {
            if (!_podsStretch)
            {
                ListenForPods(pods);
                return;
            }
            // The stretch is over, with the loudest pair that was heard or with nothing: in the closed case
            // and out of reach a headset is silent, and listening may not have started at all.
            _podsStretch = false;
            BudsStatus bare = new(pods.Name, null, null, null) { Model = pods.Model };
            if (_pods.Close() is { } advert)
            {
                BudsStatus status = advert.ToStatus(pods.Name);
                if (status != Status) Log.Write($"{pods.Name}: heard, {Texts.Levels(status) ?? "no levels"}");
                pods.HeardAt = Environment.TickCount64;
                SetStatus(status);
            }
            else if (Environment.TickCount64 - pods.HeardAt > PODS_STALE_MS) SetStatus(bare);
            Tell(pods, Status ?? bare, settled: true, switchedHere: false);
            SetTimer(_window, PODS_TIMER, PODS_PAUSE_MS, 0);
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
                Tell(session, status, (flags & FLAG_SETTLED) != 0, (flags & FLAG_SWITCHED_HERE) != 0);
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

    /// <summary>Raises what a new status is worth a popup for: the connection once, sound that moved here, a battery that ran low.</summary>
    /// <param name="settled">Nothing more is expected soon, so the connection is announced even without both levels.</param>
    private void Tell(Session session, BudsStatus status, bool settled, bool switchedHere)
    {
        bool batteriesKnown = status is { BatteryLeft: not null, BatteryRight: not null };
        bool low = status.BatteryLeft < Scene.CRITICAL_BATTERY_PERCENT || status.BatteryRight < Scene.CRITICAL_BATTERY_PERCENT;
        if (session.Announce && (batteriesKnown || settled))
        {
            session.Announce = false;
            // The connect card says so itself when a battery is low.
            session.LowKnown = low;
            Notify?.Invoke(BudsEvent.Connected, status);
        }
        if (switchedHere) Notify?.Invoke(BudsEvent.SwitchedToThisPc, status);
        if (low && !session.LowKnown && !session.Announce)
        {
            session.LowKnown = true;
            Log.Write($"{session.Name}: battery low ({Texts.Levels(status)})");
            Notify?.Invoke(BudsEvent.LowBattery, status);
        }
    }

    /// <summary>Begins a stretch of listening for the connected Apple headset; <see cref="PODS_TIMER"/> ends it.</summary>
    private void ListenForPods(Session session)
    {
        if (!PodsEar.CanListen) return;
        _podsStretch = true;
        _pods.Listen(session.Model);
        SetTimer(_window, PODS_TIMER, PODS_LISTEN_MS, 0);
    }

    /// <summary>Handles <see cref="PodsEar.MSG_HEARD"/>.</summary>
    public void OnPodsHeard(nint what)
    {
        if (what == PodsEar.ENDED) _pods.OnEnded();
        else if ((what & PodsEar.AWAY) != 0) OnPodsAway(what);
        // A pair of the model was heard: the stretch goes on a little for a louder one, then ends.
        else if (_podsStretch && _session is { Model: not 0 }) SetTimer(_window, PODS_TIMER, PODS_SETTLE_MS, 0);
    }

    private void EndPods()
    {
        KillTimer(_window, PODS_TIMER);
        _podsStretch = false;
        _pods.Stop();
        if (_session is { } session)
        {
            session.Ended = true;
            CloseSocket(session);
        }
        _session = null;
        SetStatus(null);
    }

    /// <summary>
    /// Opens the headset's own channel on another thread, where the system lets a program do that. Windows
    /// does not: a program gets no L2CAP there (tried on 12-15, see "AirPods" in docs/PROTOCOL.md), and
    /// nothing is asked of it.
    /// </summary>
    private void OpenPodsChannel(Session session)
    {
        if (!_opensHeadsetChannel || session.Channel || session.Opening || session.ChannelAttempts >= PODS_CHANNEL_ATTEMPTS) return;
        session.Opening = true;
        session.ChannelAttempts++;
        nint window = _window;
        new Thread(() => RunPods(session, window)) { IsBackground = true, Name = "headset channel" }.Start();
    }

#if WINDOWS
    private static readonly bool _opensHeadsetChannel = false;
#else
    private static readonly bool _opensHeadsetChannel = true;
#endif

    /// <summary>Handles <see cref="MSG_PODS"/>, the messages of the thread that holds an Apple headset's channel.</summary>
    public void OnPodsMessage(int sessionId, nint what)
    {
        if (_session is not { Model: not 0 } session || session.Id != sessionId) return;
        if (what == PODS_OPENED)
        {
            (session.Channel, session.Opening) = (true, false);
            // The channel says more than the advertisement does, and listening shares the radio with the sound.
            KillTimer(_window, PODS_TIMER);
            _podsStretch = false;
            _pods.Stop();
        }
        else if (what == PODS_CLOSED)
        {
            bool open = session.Channel;
            (session.Channel, session.Opening) = (false, false);
            if (!open) return;
            // What the channel said is no longer kept up to date, and its noise row would ask into nothing.
            SetStatus(new BudsStatus(session.Name, null, null, null) { Model = session.Model });
            // The headset is still connected, or its link would have ended the session: it is heard again.
            if (!_podsStretch) ListenForPods(session);
        }
        else if (Volatile.Read(ref session.Reported) is { } status)
        {
            SetStatus(status);
            Tell(session, status, settled: (what & PODS_SETTLED) != 0, switchedHere: false);
        }
    }

    /// <summary>The headset's channel thread: opens the channel, greets, and sleeps in a read until the headset says something.</summary>
    private static void RunPods(Session session, nint window)
    {
        try
        {
            nint socket = Native.socket(AF_BTH, SOCK_STREAM, BTHPROTO_L2CAP);
            if (socket == INVALID_SOCKET)
            {
                Log.Write($"{session.Name}: no socket for the headset's channel, error {Marshal.GetLastPInvokeError()}");
                return;
            }
            Volatile.Write(ref session.Socket, socket);
            var address = new SOCKADDR_BTH { AddressFamily = AF_BTH, Address = session.Address, Port = Aap.PSM };
            if (connect(socket, &address, sizeof(SOCKADDR_BTH)) != 0)
            {
                Log.Write($"{session.Name}: the headset's own channel did not open, error {Marshal.GetLastPInvokeError()}; it is only heard");
                return;
            }
            // The session ended while the channel was opening, and nobody else knows of this socket.
            if (session.Ended) return;
            Log.Write($"{session.Name}: the headset's own channel is open");
            PostMessageW(window, MSG_PODS, session.Id, PODS_OPENED);
            ReadPods(session, socket, window);
        }
        catch (Exception ex)
        {
            Log.Write($"ERROR (headset channel): {ex}");
        }
        finally
        {
            CloseSocket(session);
            PostMessageW(window, MSG_PODS, session.Id, PODS_CLOSED);
        }
    }

    private static void ReadPods(Session session, nint socket, nint window)
    {
        if (!SendPods(session.Name, socket, Aap.Handshake, "greeted", "NOT greeted")) return;
        SendPods(session.Name, socket, Aap.Features, "told what this computer can do", "NOT told what this computer can do");
        SendPods(session.Name, socket, Aap.Notifications, "asked to be told of changes", "NOT asked to be told of changes");

        // One read is one message: the channel keeps their borders.
        byte* packet = stackalloc byte[READ_CHUNK_BYTES];
        var state = new PodsState();
        bool settled = false;
        long settleAt = Environment.TickCount64 + PODS_ANSWER_MS;
        while (true)
        {
            if (!settled)
            {
                long wait = settleAt - Environment.TickCount64;
                if (wait > 0)
                {
                    var read = new FD_SET_ONE { Count = 1, Socket = socket };
                    var timeout = new TIMEVAL { Seconds = (int)(wait / 1000), Microseconds = (int)(wait % 1000) * 1000 };
                    int ready = select(0, &read, null, null, &timeout);
                    if (ready < 0)
                    {
                        Log.Write($"{session.Name}: the headset's channel closed, error {Marshal.GetLastPInvokeError()}");
                        return;
                    }
                    if (ready == 0) continue;
                }
                else
                {
                    settled = true;
                    if (state is { Left: null, Right: null })
                        SendPods(session.Name, socket, Aap.Notifications, "asked again to be told of changes", "NOT asked again to be told of changes");
                    Post();
                    continue;
                }
            }

            int count = recv(socket, packet, READ_CHUNK_BYTES, 0);
            if (count <= 0)
            {
                Log.Write(count == 0
                    ? $"{session.Name}: the headset's channel was closed by the headset"
                    : $"{session.Name}: the headset's channel closed, error {Marshal.GetLastPInvokeError()}");
                return;
            }
            var message = new ReadOnlySpan<byte>(packet, count);
            var levels = (state.Left, state.Right, state.Case);
            var places = (state.PlaceLeft, state.PlaceRight);
            NoiseControl? noise = state.Noise;
            bool changed = state.Read(message);
            Log.Write($"{Log.DIAGNOSTIC}{Aap.Describe(message)}");
            if ((state.Left, state.Right, state.Case) != levels)
                Log.Write($"{session.Name}: battery left {state.Left?.ToString() ?? "-"}, right {state.Right?.ToString() ?? "-"}, case {state.Case?.ToString() ?? "-"}");
            // The history reads this line to tell earbuds put away from a link that dropped.
            if ((state.PlaceLeft, state.PlaceRight) != places)
                Log.Write($"{session.Name}: left {Place(state.PlaceLeft)}, right {Place(state.PlaceRight)}");
            if (state.Noise != noise) Log.Write($"{session.Name}: noise control: {NameOf(state.Noise)}");
            if (changed) Post();
        }

        void Post()
        {
            Volatile.Write(ref session.Reported, state.ToStatus(session.Name, session.Model));
            PostMessageW(window, MSG_PODS, session.Id, PODS_STATUS | (settled ? PODS_SETTLED : 0));
        }
    }

    private static string Place(int? place) => place switch
    {
        BudsProperties.PLACE_IN_EAR => "in ear",
        BudsProperties.PLACE_OUT => "out",
        BudsProperties.PLACE_IN_OPEN_CASE => "in open case",
        BudsProperties.PLACE_IN_CASE => "in case",
        null => "-",
        _ => $"state {place}",
    };

    /// <summary>The name of a paired pair to offer or to ask over: Galaxy Buds before an Apple headset.</summary>
    /// <param name="galaxyOnly">For what only Galaxy Buds do; null when none is paired.</param>
    // ponytail: the first paired pair of its kind. A choice between pairs when someone has two.
    private string? Candidate(bool galaxyOnly) =>
        _candidates.FirstOrDefault(pair => !_apple.ContainsKey(pair.Key)).Value ?? (galaxyOnly ? null : _candidates.Values.FirstOrDefault());

    private void OnLink(ulong address, bool connected)
    {
        if (connected)
        {
            // Earbuds paired after the app started are not in the list yet.
            if (!_candidates.ContainsKey(address)) RefreshCandidates();
            if (!_candidates.ContainsKey(address)) return;
            // Galaxy Buds have a flag to be given; an Apple headset that is only heard makes room for them.
            if (_session is { Model: not 0 } && !_apple.ContainsKey(address)) EndPods();
            if (_session is not null) return;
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
        if (_session is { } session && session.Address == address)
        {
            if (session.Model != 0)
            {
                _podsLeftAt = Environment.TickCount64;
                EndPods();
            }
            else CloseSocket(session);
        }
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
        if (_apple.TryGetValue(address, out ushort model))
        {
            // An Apple headset is heard; where the system can open its own channel, it is read there as well.
            session.Model = model;
            session.OpenedAt = Environment.TickCount64;
            _sawDisconnected = false;
            // A request for it is answered, and the next one need not wait for that request's time to run out.
            KillTimer(_window, TAKE_TIMER);
            _take = TakeState.Ready;
            Log.Write($"{session.Name}: connected, an Apple headset (product {model:X4}){(PodsEar.CanListen ? "; listening for what it broadcasts" : "")}");
            // What it said a moment ago, while it was away, is shown until it is heard again.
            long now = Environment.TickCount64;
            BudsStatus? carried = _pods.Last(now, PODS_CARRY_MS)?.ToStatus(session.Name);
            if (carried is not null) session.HeardAt = now;
            SetStatus(carried ?? new BudsStatus(session.Name, null, null, null) { Model = model });
            ListenForPods(session);
            OpenPodsChannel(session);
            return;
        }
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
        if (_session is { Model: not 0 }) EndPods();
        Log.Write($"radio closed: {reason}");
    }

    /// <summary>Rebuilds the list of paired earbuds from what Windows remembers; nothing goes over the air.</summary>
    /// <returns>The address of a connected one, or 0.</returns>
    private ulong RefreshCandidates()
    {
        int before = _candidates.Count;
        _candidates.Clear();
        _apple = PodsEar.Paired();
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
                // Galaxy Buds by their name, Apple's headsets by the maker they gave Windows: those are named after their owner.
                if (!name.Contains(NAME_HINT, StringComparison.OrdinalIgnoreCase) && !_apple.ContainsKey(device.Address)) continue;
                _candidates[device.Address] = name;
                // Of two that are connected, Galaxy Buds come before an Apple headset.
                if (device.Connected != 0 && (connected == 0 || (_apple.ContainsKey(connected) && !_apple.ContainsKey(device.Address)))) connected = device.Address;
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
        bool written = false, accountWritten = false;
        int? reported = null;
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
                    {
                        Send(Smep.EnableAutoSwitchFrame, $"auto-switch flag written (was: {flag?.ToString() ?? "unknown"})", "auto-switch flag NOT written");
                        // The short frame that sets the flag clears the value (seen on 12-11).
                        session.Account = 0;
                    }
                    // Not left to the next state frame: earbuds taken out of the case sent none after this
                    // point, and the other PC joined 5 seconds later (12-11).
                    WriteAccount();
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
                    if (state.OtherAccount != 0 && state.OtherAccount != KnownAccount) Keep(ref _account, ACCOUNT_FILE, state.OtherAccount);
                    if (state.OwnerId != 0 && state.OwnerId != KnownOwnerId) Keep(ref _ownerId, OWNER_ID_FILE, state.OwnerId);
                    if (state.Account != reported)
                    {
                        reported = state.Account;
                        Log.Write($"{session.Name}: account value: {(reported != 0 ? "held" : "none")}");
                    }
                    // A report of none after this PC wrote the value may be older than the write.
                    if (state.Account != 0 || !accountWritten) session.Account = state.Account;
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
            if (accountWritten || KnownAccount == 0 || session.Account == KnownAccount) return;
            accountWritten = true;
            if (Send(Smep.AccountFrame(KnownAccount), "account value written", "account value NOT written")) session.Account = KnownAccount;
        }

        void Post(int flags) => PostMessageW(window, MSG_STATUS, session.Id, Pack(properties, ownsAudio, flags));
    }
}
