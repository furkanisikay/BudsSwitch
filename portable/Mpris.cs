using Tmds.DBus.Protocol;

namespace BudsSwitch;

/// <summary>
/// Linux: whether a media player on this computer plays, from what players tell the desktop over D-Bus
/// (MPRIS, the interface behind a desktop's media keys and its volume popup). It is told and does not
/// poll: a player sends a signal when its state changes, and the bus says when a player goes away.
/// It learns that one plays, not what. Source: the MPRIS D-Bus Interface Specification, 2.2
/// (org.mpris.MediaPlayer2.Player, PlaybackStatus) and the D-Bus specification's NameOwnerChanged.
/// </summary>
internal sealed class Mpris : IDisposable
{
    private const string BUS = "org.freedesktop.DBus", PROPERTIES = "org.freedesktop.DBus.Properties";
    private const string PLAYER_PATH = "/org/mpris/MediaPlayer2", PLAYER = "org.mpris.MediaPlayer2.Player", PLAYER_NAMES = "org.mpris.MediaPlayer2.";

    private readonly Lock _gate = new();
    // By the name the bus gave each player's connection: that name is what goes away with the player.
    private readonly Dictionary<string, bool> _players = [];
    private readonly Action<bool> _changed;
    private DBusConnection? _connection;
    private bool _playing;

    private Mpris(Action<bool> changed) => _changed = changed;

    /// <summary>Begins to watch; nothing waits for the bus. Null where there is no session bus to ask.</summary>
    /// <param name="changed">Called on a thread of the bus's when the first player starts to play and when the last one stops.</param>
    public static Mpris? Start(Action<bool> changed)
    {
        if (!OperatingSystem.IsLinux() || DBusAddress.Session is not { } address) return null;
        var watch = new Mpris(changed);
        _ = Task.Run(async () =>
        {
            try
            {
                var connection = new DBusConnection(address);
                await connection.ConnectAsync().ConfigureAwait(false);
                lock (watch._gate) watch._connection = connection;
                await watch.Watch(connection).ConfigureAwait(false);
                foreach (string name in await connection.ListServicesAsync().ConfigureAwait(false))
                    if (name.StartsWith(PLAYER_NAMES, StringComparison.Ordinal)) await watch.Ask(connection, name).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is DBusExceptionBase or IOException or InvalidOperationException or System.Net.Sockets.SocketException)
            {
                Log.Write($"could not watch this computer's media players: {ex.Message}");
            }
        });
        return watch;
    }

    public void Dispose()
    {
        DBusConnection? connection;
        lock (_gate)
        {
            (connection, _connection) = (_connection, null);
            _players.Clear();
        }
        connection?.Dispose();
    }

    private async Task Watch(DBusConnection connection)
    {
        await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = PROPERTIES, Member = "PropertiesChanged", Path = PLAYER_PATH, Arg0 = PLAYER },
            static (Message message, object? _) =>
            {
                Reader reader = message.GetBodyReader();
                reader.ReadString();
                return (Sender: message.SenderAsString ?? "", Status: ReadStatus(ref reader));
            },
            notification =>
            {
                if (notification.HasValue && notification.Value.Status is { } status) Set(notification.Value.Sender, status == "Playing");
            }, false, ObserverFlags.None, null).ConfigureAwait(false);

        await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Sender = BUS, Interface = BUS, Member = "NameOwnerChanged" },
            static (Message message, object? _) =>
            {
                Reader reader = message.GetBodyReader();
                string name = reader.ReadString();
                reader.ReadString();
                return (Name: name, Gone: reader.ReadString().Length == 0);
            },
            notification =>
            {
                // A player that goes away without a word, by a crash for one, plays no more.
                if (notification.HasValue && notification.Value.Gone) Set(notification.Value.Name, null);
            }, false, ObserverFlags.None, null).ConfigureAwait(false);
    }

    /// <summary>Asks a player that was there before this program how it is.</summary>
    private async Task Ask(DBusConnection connection, string name)
    {
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(name, PLAYER_PATH, PROPERTIES, "Get", "ss");
            writer.WriteString(PLAYER);
            writer.WriteString("PlaybackStatus");
            request = writer.CreateMessage();
        }
        try
        {
            (string sender, string? status) = await connection.CallMethodAsync(request, static (Message message, object? _) =>
            {
                Reader reader = message.GetBodyReader();
                VariantValue value = reader.ReadVariantValue();
                return (message.SenderAsString ?? "", value.Type == VariantValueType.String ? value.GetString() : null);
            }, null).ConfigureAwait(false);
            if (status is not null) Set(sender, status == "Playing");
        }
        // A player that does not answer is not counted.
        catch (DBusExceptionBase) { }
    }

    /// <summary>The PlaybackStatus among the properties a signal names as changed, or null when it is not among them.</summary>
    private static string? ReadStatus(ref Reader reader)
    {
        string? status = null;
        ArrayEnd end = reader.ReadDictionaryStart();
        while (reader.HasNext(end))
        {
            string name = reader.ReadString();
            VariantValue value = reader.ReadVariantValue();
            if (name == "PlaybackStatus" && value.Type == VariantValueType.String) status = value.GetString();
        }
        return status;
    }

    /// <param name="playing">Null when the connection of that name has gone.</param>
    private void Set(string connectionName, bool? playing)
    {
        bool now;
        lock (_gate)
        {
            if (_connection is null) return;
            if (playing is bool plays) _players[connectionName] = plays;
            else if (!_players.Remove(connectionName)) return;
            now = _players.ContainsValue(true);
            if (now == _playing) return;
            _playing = now;
        }
        _changed(now);
    }
}
