using Player2000.Music;
using Tmds.DBus.Protocol;

namespace Player2000.Playback;

/// <summary>The running Spotify app on this computer.</summary>
public interface ISpotifyApp
{
    /// <returns>Null when the Spotify app is not running.</returns>
    Task<PlayerStatus?> GetStatusAsync();

    /// <param name="command">Play, Pause, Next or Previous.</param>
    Task CallAsync(string command);

    Task SeekAsync(string trackUri, TimeSpan position);

    Task SetAsync(string property, VariantValue value);
}

/// <summary>Controls the Spotify app through MPRIS, the Linux media player interface.</summary>
public sealed class MprisClient(DBusConnection connection, string service = MprisClient.SpotifyService) : ISpotifyApp
{
    public const string SpotifyService = "org.mpris.MediaPlayer2.spotify";

    private const string ObjectPath = "/org/mpris/MediaPlayer2";
    private const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    public async Task<PlayerStatus?> GetStatusAsync()
    {
        try
        {
            return ReadStatus(await connection.CallMethodAsync(
                GetAllMessage(), static (message, _) => message.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null));
        }
        catch (DBusErrorReplyException e) when (IsNotRunning(e))
        {
            return null;
        }
    }

    public Task CallAsync(string command)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(service, ObjectPath, PlayerInterface, command);
        return SendAsync(writer.CreateMessage());
    }

    public Task SeekAsync(string trackUri, TimeSpan position)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(service, ObjectPath, PlayerInterface, "SetPosition", "ox");
        writer.WriteObjectPath(ToObjectPath(trackUri));
        writer.WriteInt64(position.Ticks / TimeSpan.TicksPerMicrosecond);
        return SendAsync(writer.CreateMessage());
    }

    public Task SetAsync(string property, VariantValue value)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(service, ObjectPath, PropertiesInterface, "Set", "ssv");
        writer.WriteString(PlayerInterface);
        writer.WriteString(property);
        writer.WriteVariant(value);
        return SendAsync(writer.CreateMessage());
    }

    internal static PlayerStatus ReadStatus(Dictionary<string, VariantValue> properties)
    {
        var metadata = properties.TryGetValue("Metadata", out var value) && value.Type == VariantValueType.Dictionary
            ? value.GetDictionary<string, VariantValue>()
            : [];
        return new PlayerStatus(
            IsPlaying: Text(properties, "PlaybackStatus") == "Playing",
            TrackUri: ToTrackUri(Text(metadata, "mpris:trackid")),
            Title: Text(metadata, "xesam:title"),
            Artists: metadata.TryGetValue("xesam:artist", out var artists) && artists.Type == VariantValueType.Array
                ? string.Join(", ", artists.GetArray<string>())
                : "",
            Duration: Microseconds(metadata, "mpris:length"),
            Position: Microseconds(properties, "Position"),
            Volume: properties.TryGetValue("Volume", out var volume) && volume.Type == VariantValueType.Double
                ? Math.Clamp(volume.GetDouble(), 0, 1)
                : 1,
            Shuffle: properties.TryGetValue("Shuffle", out var shuffle)
                && shuffle.Type == VariantValueType.Bool && shuffle.GetBool(),
            Repeat: Text(properties, "LoopStatus") switch
            {
                "Playlist" => RepeatMode.All,
                "Track" => RepeatMode.One,
                _ => RepeatMode.Off,
            });
    }

    /// <summary>"/com/spotify/track/ID" is how Spotify writes "spotify:track:ID" on D-Bus.</summary>
    internal static string? ToTrackUri(string trackId) => trackId.StartsWith("/com/spotify/", StringComparison.Ordinal)
        ? "spotify:" + trackId["/com/spotify/".Length..].Replace('/', ':')
        : trackId.StartsWith("spotify:", StringComparison.Ordinal) ? trackId : null;

    internal static string ToObjectPath(string trackUri) => "/com/" + trackUri.Replace(':', '/');

    private MessageBuffer GetAllMessage()
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(service, ObjectPath, PropertiesInterface, "GetAll", "s", MessageFlags.NoAutoStart);
        writer.WriteString(PlayerInterface);
        return writer.CreateMessage();
    }

    private async Task SendAsync(MessageBuffer message)
    {
        try
        {
            await connection.CallMethodAsync(message);
        }
        catch (DBusErrorReplyException e)
        {
            throw new PlayerException(
                IsNotRunning(e) ? "The Spotify app is not running" : "The Spotify app refused that", e);
        }
    }

    private static bool IsNotRunning(DBusErrorReplyException e) => e.ErrorName
        is "org.freedesktop.DBus.Error.ServiceUnknown" or "org.freedesktop.DBus.Error.NameHasNoOwner";

    private static string Text(Dictionary<string, VariantValue> values, string key) =>
        values.TryGetValue(key, out var value) ? value.Type switch
        {
            VariantValueType.String => value.GetString(),
            VariantValueType.ObjectPath => value.GetObjectPathAsString(),
            _ => "",
        }
        : "";

    // The MPRIS standard says signed; Spotify sends the length unsigned.
    private static TimeSpan Microseconds(Dictionary<string, VariantValue> values, string key) =>
        TimeSpan.FromMicroseconds(values.TryGetValue(key, out var value) ? value.Type switch
        {
            VariantValueType.Int64 => value.GetInt64(),
            VariantValueType.UInt64 => value.GetUInt64(),
            _ => 0,
        }
        : 0);
}
