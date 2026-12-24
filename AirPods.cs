using System.Globalization;
#if WINDOWS
using Microsoft.Win32;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Media.Control;
using Windows.Storage.Streams;
#endif
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// What AirPods and Beats say about themselves in the advertisement they broadcast for Apple devices
/// nearby ("proximity pairing"). It is only read: nothing is sent, and the sixteen encrypted bytes at
/// its end are left alone. The layout is the work of others, see "AirPods" in docs/PROTOCOL.md, and
/// nothing here has met real AirPods. An advertisement does not say whose earbuds they are.
/// </summary>
/// <param name="Model">The product number, 0x200E for AirPods Pro; the same number the headset gives a computer it pairs with.</param>
/// <param name="Left">Percent in steps of ten, null when the earbuds do not say. A headset in one piece (<see cref="OnePiece"/>) has its level here.</param>
/// <param name="LidOpen">Null when the earbud that spoke is out of the case: what it says about the lid then is stale.</param>
/// <param name="Connection">0 not connected, 4 idle, 5 music, 6 call, 7 ringing; other values have been seen and are not known.</param>
internal readonly record struct AirPodsAdvert(ushort Model, int? Left, int? Right, int? Case,
    bool ChargingLeft, bool ChargingRight, bool ChargingCase, bool InEarLeft, bool InEarRight,
    bool InCaseLeft, bool InCaseRight, bool? LidOpen, byte Connection)
{
    public const ushort APPLE = 0x004C;
    public const int LENGTH = 27;
    public const byte KIND = 0x07, REST_LENGTH = 25;
    /// <summary>Any other value in its place is a frame of another layout: AirPods 4 send one with 0x07 while they connect.</summary>
    public const byte STATUS_FRAME = 0x01;
    private const int MODEL_OFFSET = 3, STATUS_OFFSET = 5, PODS_OFFSET = 6, CASE_OFFSET = 7, LID_OFFSET = 8, CONNECTION_OFFSET = 10;
    private const int THIS_IN_EAR = 1 << 1, BOTH_IN_CASE = 1 << 2, OTHER_IN_EAR = 1 << 3, ONE_IN_CASE = 1 << 4, LEFT_SPEAKS = 1 << 5, THIS_IN_CASE = 1 << 6;
    private const int LID_CLOSED = 1 << 3;

    /// <summary>Headsets with one battery: AirPods Max and the Beats that are not two separate earbuds.</summary>
    public bool OnePiece => Model is 0x200A or 0x201F or 0x202D or 0x2003 or 0x2005 or 0x2006 or 0x200C or 0x200D or 0x2010 or 0x2017 or 0x2025
        || (Model & 0xFF) == 0x09;

    /// <summary>Reads the manufacturer part of an Apple advertisement (what follows the company id).</summary>
    /// <returns>Null for any other advertisement of Apple's, and for the frames AirPods send that are not a status.</returns>
    public static AirPodsAdvert? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length != LENGTH || data[0] != KIND || data[1] != REST_LENGTH || data[2] != STATUS_FRAME) return null;

        int status = data[STATUS_OFFSET];
        // The earbud that speaks puts itself in the low half; which side it is changes when the other one takes over.
        bool leftSpeaks = (status & LEFT_SPEAKS) != 0;
        int speaker = data[PODS_OFFSET] & 0x0F, other = data[PODS_OFFSET] >> 4;
        int flags = data[CASE_OFFSET] >> 4;
        bool speakerCharging = (flags & 1) != 0, otherCharging = (flags & 2) != 0;

        bool bothInCase = (status & BOTH_IN_CASE) != 0;
        bool speakerInCase = (status & THIS_IN_CASE) != 0;
        bool speakerCased = bothInCase || ((status & ONE_IN_CASE) != 0 && speakerInCase);
        bool otherCased = bothInCase || ((status & ONE_IN_CASE) != 0 && !speakerInCase);
        // In the case the two "in ear" bits change places.
        bool speakerInEar = (status & (speakerInCase ? OTHER_IN_EAR : THIS_IN_EAR)) != 0 && !speakerCased;
        bool otherInEar = (status & (speakerInCase ? THIS_IN_EAR : OTHER_IN_EAR)) != 0 && !otherCased;

        return new AirPodsAdvert((ushort)(data[MODEL_OFFSET] | (data[MODEL_OFFSET + 1] << 8)),
            Level(leftSpeaks ? speaker : other), Level(leftSpeaks ? other : speaker), Level(data[CASE_OFFSET] & 0x0F),
            leftSpeaks ? speakerCharging : otherCharging, leftSpeaks ? otherCharging : speakerCharging, (flags & 4) != 0,
            leftSpeaks ? speakerInEar : otherInEar, leftSpeaks ? otherInEar : speakerInEar,
            leftSpeaks ? speakerCased : otherCased, leftSpeaks ? otherCased : speakerCased,
            speakerInCase || bothInCase ? (data[LID_OFFSET] & LID_CLOSED) == 0 : null, data[CONNECTION_OFFSET]);
    }

    /// <summary>The advertisement as the status the windows draw. Its settings are marked as heard: there is nothing to set.</summary>
    // ponytail: a headset in one piece is shown as two earbuds with the same level. Its own drawing when someone has one.
    public BudsStatus ToStatus(string name) => new(name, Left, OnePiece ? Left : Right, null,
        Place(InEarLeft, InCaseLeft), OnePiece ? Place(InEarLeft, InCaseLeft) : Place(InEarRight, InCaseRight), null,
        new BudsSettings(null, OnePiece ? null : Case, ChargingLeft, OnePiece ? ChargingLeft : ChargingRight, !OnePiece && ChargingCase) { Heard = true })
        { Model = Model };

    private int Place(bool inEar, bool inCase) => inEar ? BudsProperties.PLACE_IN_EAR
        : !inCase ? BudsProperties.PLACE_OUT : LidOpen == false ? BudsProperties.PLACE_IN_CASE : BudsProperties.PLACE_IN_OPEN_CASE;

    // 11 to 14 have been seen and the programs that read them disagree on their meaning: not shown.
    private static int? Level(int tenths) => tenths <= 10 ? tenths * 10 : null;
}

/// <summary>
/// Knows which paired devices are Apple's headsets, and hears the advertisement of the one that is
/// connected. The advertisement carries no name: of those of the connected headset's model that are
/// heard in one stretch of listening, the loudest is taken to be its own. Someone else's pair of the
/// same model that lies nearer to the computer is mistaken for it.
/// </summary>
internal sealed class PodsEar
{
    /// <summary>
    /// Posted to the window at the first advertisement of a stretch that fits (wParam 0), when Windows ends
    /// the listening (wParam 1), and for what a headset that is not connected says (wParam has <see cref="AWAY"/>).
    /// </summary>
    public const uint MSG_HEARD = WM_APP + 6;
    public const nint FIRST = 0, ENDED = 1;
    /// <summary>
    /// What a headset that is away says, as bits of wParam: an earbud is in an ear, the lid is open, it is
    /// connected to nothing, it is close, it is connected to a device that plays nothing.
    /// </summary>
    public const nint AWAY = 0x100, IN_EAR = 1, LID_OPEN = 2, FREE = 4, NEAR = 8, IDLE = 16;
    private const byte CONNECTION_IDLE = 4;
    // Not measured with AirPods: the signal Galaxy Buds had on the same desk, see Nearby.
    private const short MIN_SIGNAL_DBM = -80;
    // Close enough to connect without asking. Not measured: Galaxy Buds on the desk came in at -40 to -74 dBm.
    private const short NEAR_SIGNAL_DBM = -65;
    // The same word of a headset that is away is passed on again after this long, so that its being there stays known.
    private const long REPEAT_MS = 5000;
    private const string APPLE_KEY = "_VID&0001004C_PID&";
    // Apple's headsets have product numbers 0x2002 and up to 0x20FF; its phones, tablets and computers have others.
    private const int HEADSET_PRODUCTS = 0x2000;

    private readonly nint _window;
    private readonly Lock _gate = new();
    private AirPodsAdvert? _heard;
    private ulong _sender;
    private int _senderSignal;
    private int _model;
    private bool _away;
    private nint _said = -1;
    private long _saidAt;
    private (AirPodsAdvert Advert, long At)? _last;
    private nint _lastSaid;
#if WINDOWS
    private bool _failed;
    private BluetoothLEAdvertisementWatcher? _watcher;
#endif

    public PodsEar(nint window) => _window = window;

#if DEBUG && !WINDOWS
    /// <summary>
    /// A stand-in the host check of the Linux and macOS program sets before the watcher starts: what plays
    /// the air when listening begins. Called with whether it is for a headset that is away.
    /// </summary>
    internal static Action<PodsEar, bool>? CheckListen;
    private bool _checkListening;

    /// <summary>An advertisement as a check's stand-in sends it, taken the way Windows' own would be.</summary>
    internal void CheckHear(ReadOnlySpan<byte> data, ulong sender, int signal)
    {
        if (AirPodsAdvert.Read(data) is { } advert) Hear(advert, sender, signal, Environment.TickCount64);
    }
#endif

    /// <summary>
    /// Whether this program can hear advertisements at all: on Windows, on Linux once BlueZ is reached, and
    /// in a check that plays the air; not on macOS. Without it nothing is offered that hangs on hearing:
    /// no card, no asking over, no stretches.
    /// </summary>
    public static bool CanListen =>
#if WINDOWS
        true;
#elif DEBUG
        CheckListen is not null || CanHearApple;
#else
        CanHearApple;
#endif

    /// <summary>What a headset that is away says, as the bits of <see cref="AWAY"/>.</summary>
    internal static nint Said(AirPodsAdvert advert, int signal) => AWAY | (advert.InEarLeft || advert.InEarRight ? IN_EAR : 0)
        | (advert.LidOpen == true ? LID_OPEN : 0) | (advert.Connection == 0 ? FREE : 0) | (signal >= NEAR_SIGNAL_DBM ? NEAR : 0)
        | (advert.Connection == CONNECTION_IDLE ? IDLE : 0);

    /// <summary>What was last heard of the headset while it was away, when that is no older than a time.</summary>
    public AirPodsAdvert? Last(long now, long longestMs)
    {
        lock (_gate) return _last is var (advert, at) && now - at <= longestMs ? advert : null;
    }

    /// <summary>The bits of what the headset last said while away, when that is no older than a time; 0 when nothing was.</summary>
    public nint LastSaid(long now, long longestMs)
    {
        lock (_gate) return _last is var (_, at) && now - at <= longestMs ? _lastSaid : 0;
    }

    // On a thread of Windows' own, or of a check.
    private void Hear(AirPodsAdvert advert, ulong sender, int signal, long now)
    {
        if (!Volatile.Read(ref _away))
        {
            if (Accept(advert, sender, signal)) PostMessageW(_window, MSG_HEARD, FIRST, 0);
            return;
        }
        if (advert.Model != Volatile.Read(ref _model) || signal < MIN_SIGNAL_DBM) return;
        nint said = Said(advert, signal);
        lock (_gate)
        {
            (_last, _lastSaid) = ((advert, now), said);
            if (said == _said && now - _saidAt < REPEAT_MS) return;
            (_said, _saidAt) = (said, now);
        }
        PostMessageW(_window, MSG_HEARD, said, 0);
    }

    /// <summary>
    /// The paired devices that name Apple as their maker, with the product number each gave the system.
    /// Windows keeps both in the names of a device's keys, BlueZ in a device's Modalias; nothing goes over the air.
    /// </summary>
    public static Dictionary<ulong, ushort> Paired()
    {
#if !WINDOWS
        return Native.AppleHeadsets();
#else
        var found = new Dictionary<ulong, ushort>();
        try
        {
            using RegistryKey? devices = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\BTHENUM");
            foreach (string service in devices?.GetSubKeyNames() ?? [])
            {
                if (!service.Contains(APPLE_KEY, StringComparison.OrdinalIgnoreCase)) continue;
                using RegistryKey? instances = devices!.OpenSubKey(service);
                foreach (string instance in instances?.GetSubKeyNames() ?? [])
                    if (ReadKey(service, instance) is var (address, product)) found[address] = product;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Write($"could not look for paired Apple headsets: {ex.Message}");
        }
        return found;
#endif
    }

    /// <summary>
    /// Reads the maker and product a device gave BlueZ, which writes them the way the kernel names devices:
    /// "bluetooth:v004Cp200Ed0C68" (BlueZ's doc/org.bluez.Device.rst, Modalias).
    /// </summary>
    /// <returns>The product number when the maker is Apple, by its Bluetooth number, and the product one of its headsets, else null.</returns>
    internal static ushort? ReadModalias(string modalias) =>
        modalias.StartsWith("bluetooth:v004Cp", StringComparison.OrdinalIgnoreCase) && modalias.Length >= 20
        && ushort.TryParse(modalias.AsSpan(16, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort product)
        && (product & 0xFF00) == HEADSET_PRODUCTS ? product : null;

    /// <summary>
    /// Reads the two key names Windows gives a service of a paired device, as seen for Galaxy Buds on 12-15:
    /// "{0000110b-0000-1000-8000-00805f9b34fb}_VID&amp;00010075_PID&amp;a013" and "7&amp;1fe5dbbf&amp;0&amp;AABBCCDDEEFF_C00000000".
    /// </summary>
    /// <returns>The device's address and product number when the maker is Apple (0001 004C) and the product one of its headsets, else null.</returns>
    internal static (ulong Address, ushort Product)? ReadKey(string service, string instance)
    {
        int at = service.IndexOf(APPLE_KEY, StringComparison.OrdinalIgnoreCase);
        int end = instance.LastIndexOf('_');
        return at >= 0 && service.Length >= at + APPLE_KEY.Length + 4 && end >= 12
            && ushort.TryParse(service.AsSpan(at + APPLE_KEY.Length, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort product)
            && (product & 0xFF00) == HEADSET_PRODUCTS
            && ulong.TryParse(instance.AsSpan(end - 12, 12), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong address)
            ? (address, product) : null;
    }

    /// <summary>Begins a stretch: forgets what was heard and sets the model whose advertisements are believed.</summary>
    internal void Expect(ushort model)
    {
        lock (_gate) (_heard, _sender, _senderSignal, _said) = (null, 0, 0, -1);
        Volatile.Write(ref _model, model);
    }

    /// <summary>Starts listening for headsets of one model; does nothing while listening.</summary>
    /// <param name="away">The headset is not connected: every change in what it says is passed on, until <see cref="Stop"/>. Otherwise a stretch begins.</param>
    public void Listen(ushort model, bool away = false)
    {
#if DEBUG && !WINDOWS
        if (CheckListen is { } play)
        {
            if (_checkListening) return;
            _checkListening = true;
            Expect(model);
            Volatile.Write(ref _away, away);
            play(this, away);
            return;
        }
#endif
#if WINDOWS
        if (_watcher is not null) return;
        Expect(model);
        Volatile.Write(ref _away, away);
        try
        {
            var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            // Windows matches the data as a prefix, so of all that Apple devices broadcast only this model's status wakes the app.
            using var kind = new DataWriter();
            kind.WriteBytes([AirPodsAdvert.KIND, AirPodsAdvert.REST_LENGTH, AirPodsAdvert.STATUS_FRAME, (byte)model, (byte)(model >> 8)]);
            watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData(AirPodsAdvert.APPLE, kind.DetachBuffer()));
            watcher.Received += OnReceived;
            watcher.Stopped += OnStopped;
            watcher.Start();
            _watcher = watcher;
            _failed = false;
        }
        catch (Exception ex)
        {
            // Said once: the next stretch tries again.
            if (!_failed) Log.Write($"could not listen for the headset's advertisement: {ex.Message}");
            _failed = true;
        }
#else
        if (_listening) return;
        Expect(model);
        Volatile.Write(ref _away, away);
        // For a headset that is away the listening goes on for hours, so the system does it in stretches.
        _listening = ListenForApple(OnApple, steady: !away);
#endif
    }

#if !WINDOWS
    private bool _listening;

    // On a thread of the system's Bluetooth.
    private void OnApple(ulong sender, int signal, byte[] data)
    {
        if (AirPodsAdvert.Read(data) is { } advert) Hear(advert, sender, signal, Environment.TickCount64);
    }
#endif

    public void Stop()
    {
#if DEBUG && !WINDOWS
        _checkListening = false;
#endif
#if !WINDOWS
        if (!_listening) return;
        _listening = false;
        ListenForApple(null);
#else
        if (_watcher is not { } watcher) return;
        _watcher = null;
        watcher.Received -= OnReceived;
        watcher.Stopped -= OnStopped;
        try { watcher.Stop(); }
        catch (Exception ex) { Log.Write($"listening did not stop cleanly: {ex.Message}"); }
#endif
    }

    /// <summary>Windows ended the listening (<see cref="ENDED"/>): what was heard so far stays for <see cref="Close"/>.</summary>
    public void OnEnded()
    {
#if WINDOWS
        if (_watcher?.Status != BluetoothLEAdvertisementWatcherStatus.Started) _watcher = null;
#endif
    }

    /// <summary>Ends a stretch.</summary>
    /// <returns>What the loudest sender of the stretch said last, or null when nothing that fits was heard.</returns>
    public AirPodsAdvert? Close()
    {
        Stop();
        lock (_gate) return _heard;
    }

    /// <summary>Takes in an advertisement: of the expected model and close enough, it is kept when its sender is the loudest of the stretch so far.</summary>
    /// <returns>Whether it is the first of the stretch that fits.</returns>
    internal bool Accept(AirPodsAdvert advert, ulong sender, int signal)
    {
        if (advert.Model != Volatile.Read(ref _model) || signal < MIN_SIGNAL_DBM) return false;
        lock (_gate)
        {
            bool first = _heard is null;
            if (first || sender == _sender || signal > _senderSignal)
                (_sender, _senderSignal, _heard) = (sender, first || sender != _sender ? signal : Math.Max(signal, _senderSignal), advert);
            return first;
        }
    }

#if WINDOWS
    // Called on a thread of Windows' own; an exception here would end the process.
    private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        try
        {
            foreach (BluetoothLEManufacturerData part in e.Advertisement.ManufacturerData)
            {
                if (part.CompanyId != AirPodsAdvert.APPLE || part.Data.Length != AirPodsAdvert.LENGTH) continue;
                byte[] data = new byte[AirPodsAdvert.LENGTH];
                using (DataReader reader = DataReader.FromBuffer(part.Data)) reader.ReadBytes(data);
                if (AirPodsAdvert.Read(data) is { } advert) Hear(advert, e.BluetoothAddress, e.RawSignalStrengthInDBm, Environment.TickCount64);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"ERROR (headset advertisement): {ex.Message}");
        }
    }

    private void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs e)
    {
        Log.Write($"listening for the headset's advertisement ended: {e.Error}");
        PostMessageW(_window, MSG_HEARD, ENDED, 0);
    }
#endif
}

/// <summary>
/// Knows whether this computer plays media, from Windows' media controls: what browsers and players
/// report there, the same that the volume flyout shows. It is told and does not ask: Windows raises an
/// event when a session appears, goes or changes its state. A notification's sound is not media, which
/// is the point: other programs' earbuds were pulled off a phone by one.
/// </summary>
// ponytail: sound that is not reported to the media controls (games, calls) is not noticed. Core Audio's
// session events when someone needs that.
internal sealed class PcMedia(nint window)
{
    /// <summary>Posted to the window when media starts to play on this computer (wParam 1) and when the last of it stops (wParam 0).</summary>
    public const uint MSG_PLAYING = WM_APP + 7;

#if WINDOWS
    private readonly Lock _gate = new();
    private readonly List<GlobalSystemMediaTransportControlsSession> _sessions = [];
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private bool _started;
    private int _playing;

    public bool Playing => Volatile.Read(ref _playing) == 1;
#else
    // On Linux the players themselves tell (see Mpris); macOS has nobody to ask, and nothing plays for this program there.
    private Mpris? _players;
    private int _playing;
#if DEBUG
    /// <summary>What a check of the Linux and macOS program says is playing, in place of a system's answer.</summary>
    internal static bool CheckPlaying;

    public bool Playing => CheckPlaying || Volatile.Read(ref _playing) == 1;
#else
    public bool Playing => Volatile.Read(ref _playing) == 1;
#endif
#endif

    /// <summary>Begins to watch; does nothing when it already does. Windows may take a moment to answer, and nothing waits for it.</summary>
    public void Start()
    {
#if WINDOWS
        if (_started) return;
        _started = true;
        _ = Task.Run(async () =>
        {
            try
            {
                GlobalSystemMediaTransportControlsSessionManager manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                lock (_gate)
                {
                    // Stopped while Windows was answering.
                    if (!_started) return;
                    _manager = manager;
                }
                manager.SessionsChanged += OnSessionsChanged;
                Look();
            }
            catch (Exception ex)
            {
                Log.Write($"could not watch this PC's media: {ex.Message}");
            }
        });
#else
        _players ??= Mpris.Start(playing =>
        {
            Volatile.Write(ref _playing, playing ? 1 : 0);
            PostMessageW(window, MSG_PLAYING, playing ? 1 : 0, 0);
        });
#endif
    }

    /// <summary>Ends the watching: Windows is no longer asked to tell, and nothing counts as playing.</summary>
    public void Stop()
    {
#if WINDOWS
        lock (_gate)
        {
            if (!_started) return;
            _started = false;
            foreach (GlobalSystemMediaTransportControlsSession session in _sessions) session.PlaybackInfoChanged -= OnChanged;
            _sessions.Clear();
            if (_manager is { } manager) manager.SessionsChanged -= OnSessionsChanged;
            _manager = null;
        }
        Volatile.Write(ref _playing, 0);
#else
        _players?.Dispose();
        _players = null;
        Volatile.Write(ref _playing, 0);
#endif
    }

#if WINDOWS
    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs e) => Look();

    // On a thread of Windows' own; an exception here would end the process.
    private void Look()
    {
        try
        {
            lock (_gate)
            {
                if (_manager is null) return;
                foreach (GlobalSystemMediaTransportControlsSession old in _sessions) old.PlaybackInfoChanged -= OnChanged;
                _sessions.Clear();
                foreach (GlobalSystemMediaTransportControlsSession session in _manager.GetSessions())
                {
                    session.PlaybackInfoChanged += OnChanged;
                    _sessions.Add(session);
                }
            }
            Tell();
        }
        catch (Exception ex)
        {
            Log.Write($"ERROR (media sessions): {ex.Message}");
        }
    }

    private void OnChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs e)
    {
        try { Tell(); }
        catch (Exception ex) { Log.Write($"ERROR (media state): {ex.Message}"); }
    }

    private void Tell()
    {
        bool playing;
        lock (_gate)
            playing = _sessions.Exists(session => session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        if (Interlocked.Exchange(ref _playing, playing ? 1 : 0) != (playing ? 1 : 0))
            PostMessageW(window, MSG_PLAYING, playing ? 1 : 0, 0);
    }
#endif
}
