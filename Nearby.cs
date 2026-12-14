#if WINDOWS
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;
#endif
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// Hears the advertisement Galaxy Buds broadcast so that a Samsung phone can offer to connect them, and
/// tells the window when the user's own pair turns up near this PC. It only listens: nothing is sent,
/// not even the request for more detail that the advertisement invites. See "Nearby" in docs/PROTOCOL.md.
/// </summary>
internal sealed class Nearby
{
    /// <summary>
    /// Posted to the window for each advertisement of the user's own earbuds, and when Windows ends
    /// the listening; wParam is one of the values below.
    /// </summary>
    public const uint MSG_HEARD = WM_APP + 5;
    private const nint IN_USE = 0, INVITING = 1, ENDED = 2;

    private const ushort SAMSUNG = 0x0075;
    private const int LENGTH = 24;
    private const byte KIND_0 = 0x42, KIND_1 = 0x09;
    private const int POPUP_OFFSET = 15;
    private const int OWNER_ID_OFFSET = 16;
    private const byte POPUP_OFF = 0x80;
    // Weaker than this is another room: on the desk, in the case and in the ears the earbuds came in at -40 to -74 dBm (12-11).
    private const short MIN_SIGNAL_DBM = -80;
    // In the closed case the earbuds are silent; while they could be heard the longest gap was 11 seconds (12-11).
    private const long QUIET_MS = 20_000;

#if WINDOWS
    private readonly nint _window;
    private BluetoothLEAdvertisementWatcher? _watcher;
    private int _ownerId;
    private bool? _inviting;
#endif
    private bool _offered;
    private long _heardAt = -QUIET_MS;

    /// <param name="window">The window that receives <see cref="MSG_HEARD"/>.</param>
#if WINDOWS
    public Nearby(nint window) => _window = window;
#else
    // ponytail: the Linux and macOS program does not listen yet, so it shows no Connect card. A BlueZ or
    // CoreBluetooth scan that posts MSG_HEARD the way OnReceived does is all that is missing.
    public Nearby(nint window) { }
#endif

    /// <summary>
    /// Reads the manufacturer part of an advertisement (what follows the company id).
    /// </summary>
    /// <returns>
    /// Whose earbuds they are and whether they invite a popup; null for any other advertisement. The id
    /// is the one a phone's record carries in a state frame, see <see cref="HostState.OwnerId"/>.
    /// </returns>
    public static (int OwnerId, bool Inviting)? Read(ReadOnlySpan<byte> data) =>
        data.Length == LENGTH && data[0] == KIND_0 && data[1] == KIND_1
            ? ((data[OWNER_ID_OFFSET + 1] << 8) | data[OWNER_ID_OFFSET], (data[POPUP_OFFSET] & POPUP_OFF) == 0)
            : null;

    /// <summary>Starts listening for the earbuds of an owner; does nothing while listening or when the owner is not known.</summary>
    /// <param name="afterDisconnect">The earbuds have just left this PC: what they broadcast now is not a new appearance.</param>
    public void Listen(int ownerId, bool afterDisconnect)
    {
        if (afterDisconnect) (_offered, _heardAt) = (true, Environment.TickCount64);
#if WINDOWS
        if (ownerId == 0 || _watcher is not null) return;

        Volatile.Write(ref _ownerId, ownerId);
        try
        {
            var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            // Windows matches the data as a prefix, so only this one kind of Samsung advertisement wakes the app.
            using var kind = new DataWriter();
            kind.WriteBytes([KIND_0, KIND_1]);
            watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData(SAMSUNG, kind.DetachBuffer()));
            watcher.Received += OnReceived;
            watcher.Stopped += OnStopped;
            watcher.Start();
            _watcher = watcher;
            Log.Write($"{Log.DIAGNOSTIC}listening for the earbuds' advertisement");
        }
        catch (Exception ex)
        {
            Log.Write($"could not listen for the earbuds' advertisement: {ex.Message}");
        }
#endif
    }

    public void Stop()
    {
#if WINDOWS
        if (_watcher is not { } watcher) return;
        _watcher = null;
        _inviting = null;
        watcher.Received -= OnReceived;
        watcher.Stopped -= OnStopped;
        try { watcher.Stop(); }
        catch (Exception ex) { Log.Write($"listening did not stop cleanly: {ex.Message}"); }
        Log.Write($"{Log.DIAGNOSTIC}listening stopped");
#endif
    }

    /// <summary>Handles <see cref="MSG_HEARD"/> on the window's thread.</summary>
    /// <returns>Whether the earbuds have just turned up and invite a connection.</returns>
    public bool OnHeard(nint what, long now)
    {
#if WINDOWS
        if (what == ENDED)
        {
            // The end of a watcher that has been replaced since.
            if (_watcher?.Status == BluetoothLEAdvertisementWatcherStatus.Started) return false;
            // ponytail: listening resumes with the next resync (radio arrival, wake, a link change). A timer if that proves too rare.
            _watcher = null;
            _inviting = null;
            return false;
        }
        if (_watcher is null) return false;

        bool inviting = what == INVITING;
        bool changed = inviting != _inviting;
        _inviting = inviting;
        bool news = IsNews(inviting, now);
        if (changed || news)
            Log.Write($"{Log.DIAGNOSTIC}earbuds heard nearby, {(!inviting ? "in use" : news ? "inviting a connection" : "inviting, but not newly turned up")}");
        return news;
#else
        return false;
#endif
    }

    /// <summary>
    /// Whether an advertisement just heard starts a new appearance of the earbuds. They invite a popup
    /// for about a minute after they come out of the case (57 seconds on 12-11) and stop once in use;
    /// that, or a stretch of silence, ends an appearance.
    /// </summary>
    // ponytail: a PC the earbuds have just left hears nothing of a case that is closed for less than QUIET_MS,
    // so it offers nothing when they come back out. Listening while connected would tell, at the radio's cost.
    internal bool IsNews(bool inviting, long now)
    {
        bool quietBefore = now - _heardAt > QUIET_MS;
        _heardAt = now;
        if (!inviting)
        {
            _offered = false;
            return false;
        }
        bool news = !_offered || quietBefore;
        _offered = true;
        return news;
    }

#if WINDOWS
    // Called on a thread of Windows' own; an exception here would end the process.
    private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        try
        {
            if (e.RawSignalStrengthInDBm < MIN_SIGNAL_DBM) return;
            foreach (BluetoothLEManufacturerData part in e.Advertisement.ManufacturerData)
            {
                if (part.CompanyId != SAMSUNG || part.Data.Length != LENGTH) continue;
                byte[] data = new byte[LENGTH];
                using (DataReader reader = DataReader.FromBuffer(part.Data)) reader.ReadBytes(data);
                if (Read(data) is var (ownerId, inviting) && ownerId == Volatile.Read(ref _ownerId))
                    PostMessageW(_window, MSG_HEARD, inviting ? INVITING : IN_USE, 0);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"ERROR (advertisement): {ex.Message}");
        }
    }

    private void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs e)
    {
        Log.Write($"listening for the earbuds' advertisement ended: {e.Error}");
        PostMessageW(_window, MSG_HEARD, ENDED, 0);
    }
#endif
}
