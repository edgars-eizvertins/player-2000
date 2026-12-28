using Player2000.Music;

namespace Player2000.Demo;

/// <summary>
/// Stands in for Spotify with invented music (<c>--demo</c>), for design work, tests and screenshots
/// without an account.
/// </summary>
public sealed class DemoSpotify(TimeProvider clock, bool connected = true) : IAccount, IMusicLibrary, IPlayer
{
    private const int PageSize = 50;

    private static readonly string[] Artists =
        ["Night Tram", "The Dial-Ups", "Paper Comet", "Вечерний Эфир", "Zaļā Gaisma", "Modem & Moss"];

    private static readonly string[] Titles =
    [
        "Carrier Signal", "Last Stop Before the Sea", "Translucent Plastic", "Полночный трамвай", "Rīta migla",
        "Buffering", "Desktop Summer", "A Very Long Song Title That Has to Scroll Across the Little Display",
        "Low Battery Lullaby", "Skip Protection", "Chrome Reflections", "Sleep Timer",
    ];

    private bool connected = connected;
    private IReadOnlyList<Track> queue = [];
    private int current = -1;
    private bool playing;
    private TimeSpan position;
    private long positionSetAt;
    private double volume = 0.7;
    private bool shuffle;
    private RepeatMode repeat;

    private static List<Playlist> Playlists { get; } =
    [
        new("liked", "Liked Songs", null, 134),
        new("evening", "Evening Commute", "demo:evening", 42),
        new("run", "Long Run", "demo:run", 88),
        new("winter", "Tumšie vakari", "demo:winter", 23),
        new("work", "Для работы", "demo:work", 61),
        new("y2k", "Summer 2000", "demo:y2k", 12),
        new("empty", "New playlist", "demo:empty", 0),
    ];

    public Task<bool> IsConnectedAsync(CancellationToken cancel = default) => Task.FromResult(connected);

    public Task ConnectAsync(CancellationToken cancel = default)
    {
        connected = true;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<Playlist>>(Playlists);

    public Task<TrackPage> GetTracksAsync(Playlist playlist, int offset, CancellationToken cancel = default)
    {
        var total = playlist.TrackCount ?? 0;
        var end = Math.Min(offset + PageSize, total);
        var tracks = Enumerable.Range(offset, end - offset).Select(i => MakeTrack(playlist, i)).ToList();
        return Task.FromResult(new TrackPage(tracks, end < total ? end : null));
    }

    public Task<PlayerStatus?> GetStatusAsync()
    {
        var track = current >= 0 ? queue[current] : null;
        if (track is not null && Position >= track.Duration)
        {
            Move(1);
            track = queue[current];
        }

        return Task.FromResult<PlayerStatus?>(new PlayerStatus(playing, track?.Uri, track?.Title ?? "",
            track?.Artists ?? "", track?.Duration ?? default, Position, volume, shuffle, repeat));
    }

    public Task PlayAsync(
        Playlist playlist, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel = default)
    {
        queue = [.. loaded];
        current = queue.ToList().IndexOf(start);
        SetPosition(TimeSpan.Zero);
        playing = true;
        return Task.CompletedTask;
    }

    public Task PlayAsync() => SetPlaying(current >= 0);

    public Task PauseAsync() => SetPlaying(false);

    public Task NextAsync() => Move(1);

    public Task PreviousAsync() => Move(-1);

    public Task SeekAsync(string trackUri, TimeSpan position)
    {
        SetPosition(position);
        return Task.CompletedTask;
    }

    public Task SetVolumeAsync(double value)
    {
        volume = value;
        return Task.CompletedTask;
    }

    public Task SetShuffleAsync(bool value)
    {
        shuffle = value;
        return Task.CompletedTask;
    }

    public Task SetRepeatAsync(RepeatMode value)
    {
        repeat = value;
        return Task.CompletedTask;
    }

    public void OpenInSpotify(string uri)
    {
    }

    private TimeSpan Position => playing ? position + clock.GetElapsedTime(positionSetAt) : position;

    private static Track MakeTrack(Playlist playlist, int index)
    {
        var seed = index * 7 + playlist.Id.Length;
        return new Track($"demo:{playlist.Id}:{index}", Titles[seed % Titles.Length], Artists[seed % Artists.Length],
            TimeSpan.FromSeconds(150 + seed * 37 % 200), index);
    }

    private Task SetPlaying(bool value)
    {
        SetPosition(Position);
        playing = value;
        return Task.CompletedTask;
    }

    private void SetPosition(TimeSpan value)
    {
        position = value;
        positionSetAt = clock.GetTimestamp();
    }

    private Task Move(int step)
    {
        if (queue.Count > 0)
        {
            current = (current + step + queue.Count) % queue.Count;
            SetPosition(TimeSpan.Zero);
        }

        return Task.CompletedTask;
    }
}
