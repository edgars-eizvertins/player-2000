namespace Player2000.Music;

/// <param name="ContextUri">Null for Liked Songs, which Spotify does not offer as a playable context.</param>
public sealed record Playlist(string Id, string Name, string? ContextUri, int? TrackCount);

/// <param name="Index">Position in the playlist as Spotify counts it, including items we do not show.</param>
public sealed record Track(string Uri, string Title, string Artists, TimeSpan Duration, int Index)
{
    public int Number => Index + 1;

    public string DisplayName => Artists.Length == 0 ? Title : $"{Artists} - {Title}";

    public string DisplayDuration => TimeText.Format(Duration);
}

/// <param name="NextOffset">Null when this was the last page.</param>
public sealed record TrackPage(IReadOnlyList<Track> Tracks, int? NextOffset);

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
    RepeatMode Repeat);

public static class TimeText
{
    public static string Format(TimeSpan time) => time.TotalHours >= 1
        ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
        : $"{time.Minutes}:{time.Seconds:00}";
}
