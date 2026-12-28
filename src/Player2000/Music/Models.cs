namespace Player2000.Music;

public enum SourceKind
{
    LikedSongs,
    Playlist,
    Album,

    /// <summary>The tracks a search finds; the ID is the search text.</summary>
    TrackSearch,
}

/// <summary>Something that holds tracks and can be opened in the track list.</summary>
/// <param name="ContextUri">Null when Spotify cannot play it as a whole, only track by track.</param>
/// <param name="Detail">Who made it, to tell similar search results apart.</param>
public sealed record TrackSource(SourceKind Kind, string Id, string Name, string? ContextUri = null, string Detail = "");

public enum SearchKind
{
    Tracks,
    Albums,
    Artists,
    Playlists,
}

/// <param name="Index">Position in the playlist as Spotify counts it, including items we do not show.</param>
public sealed record Track(string Uri, string Title, string Artists, TimeSpan Duration, int Index)
{
    public int Number => Index + 1;

    public string DisplayName => Artists.Length == 0 ? Title : $"{Artists} - {Title}";

    public string DisplayDuration => TimeText.Format(Duration);
}

/// <param name="NextOffset">Null when this was the last page.</param>
public sealed record TrackPage(IReadOnlyList<Track> Tracks, int? NextOffset);

public sealed record SourcePage(IReadOnlyList<TrackSource> Sources, int? NextOffset);

public enum RepeatMode
{
    Off,
    All,
    One,
}

public sealed record PlayerStatus(
    bool IsPlaying,
    string? TrackUri,
    string Title,
    string Artists,
    TimeSpan Duration,
    TimeSpan Position,
    double Volume,
    bool Shuffle,
    RepeatMode Repeat)
{
    /// <summary>Spotify may swap a track for another copy of the same recording, with its own address.</summary>
    public bool IsOn(Track track) => TrackUri == track.Uri
        || (Title == track.Title && (Duration - track.Duration).Duration() < TimeSpan.FromSeconds(2));
}

public static class TimeText
{
    public static string Format(TimeSpan time) => time.TotalHours >= 1
        ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
        : $"{time.Minutes}:{time.Seconds:00}";
}
