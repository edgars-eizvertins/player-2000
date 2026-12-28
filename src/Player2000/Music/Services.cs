namespace Player2000.Music;

public interface IAccount
{
    Task<bool> IsConnectedAsync(CancellationToken cancel = default);

    Task ConnectAsync(CancellationToken cancel = default);
}

public interface IMusicLibrary
{
    Task<IReadOnlyList<TrackSource>> GetPlaylistsAsync(CancellationToken cancel = default);

    Task<TrackPage> GetTracksAsync(TrackSource source, int offset, CancellationToken cancel = default);

    /// <summary>Finds albums, artists or playlists. For tracks, open a <see cref="SourceKind.TrackSearch"/>.</summary>
    Task<SourcePage> SearchAsync(SearchKind kind, string text, int offset, CancellationToken cancel = default);
}

public interface IPlayer
{
    /// <returns>Null when the Spotify app is not running.</returns>
    Task<PlayerStatus?> GetStatusAsync();

    /// <summary>Plays <paramref name="start"/> and carries on through the source.</summary>
    /// <param name="loaded">The tracks loaded so far, in their order.</param>
    Task PlayAsync(TrackSource source, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel = default);

    Task PlayAsync();

    Task PauseAsync();

    Task NextAsync();

    Task PreviousAsync();

    Task SeekAsync(string trackUri, TimeSpan position);

    Task SetVolumeAsync(double volume);

    Task SetShuffleAsync(bool shuffle);

    Task SetRepeatAsync(RepeatMode repeat);

    /// <summary>Shows the item in the Spotify app.</summary>
    void OpenInSpotify(string uri);
}

/// <summary>A problem worth showing to the user as it is written.</summary>
public sealed class PlayerException(string message, Exception? inner = null) : Exception(message, inner);
