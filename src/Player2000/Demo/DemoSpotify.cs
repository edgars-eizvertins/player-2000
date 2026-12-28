using Player2000.Music;

namespace Player2000.Demo;

/// <summary>
/// Stands in for Spotify with invented music (<c>--demo</c>), for design work, tests and screenshots
/// without an account.
/// </summary>
public sealed class DemoSpotify(TimeProvider clock, bool connected = true) : IAccount, IMusicLibrary, IPlayer
{
    private const int PageSize = 50;
    private const int SearchPageSize = 10;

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

    private static readonly string[] Albums = ["Dial Tone", "Glass and Aqua", "Offline", "Pēdējais tramvajs", "Side B"];

    private static readonly (TrackSource Source, int TrackCount)[] Playlists =
    [
        (new(SourceKind.LikedSongs, "liked", "Liked Songs"), 134),
        (MakePlaylist("evening", "Evening Commute"), 42),
        (MakePlaylist("run", "Long Run"), 88),
        (MakePlaylist("winter", "Tumšie vakari"), 23),
        (MakePlaylist("work", "Для работы"), 61),
        (MakePlaylist("y2k", "Summer 2000"), 12),
        (MakePlaylist("empty", "New playlist"), 0),
    ];

    private static readonly List<Track> Catalogue =
        [.. Enumerable.Range(0, 134).Select(i => MakeTrack("catalogue", i))];

    public Task<bool> IsConnectedAsync(CancellationToken cancel = default) => Task.FromResult(connected);

    public Task ConnectAsync(CancellationToken cancel = default)
    {
        connected = true;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TrackSource>> GetPlaylistsAsync(CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<TrackSource>>([.. Playlists.Select(p => p.Source)]);

    public Task<TrackPage> GetTracksAsync(TrackSource source, int offset, CancellationToken cancel = default)
    {
        if (source.Kind == SourceKind.TrackSearch)
        {
            var text = source.Id.Replace("artist:", "");
            var found = Catalogue.Where(t => Matches(t.DisplayName, text)).Select((t, i) => t with { Index = i });
            var (tracks, next) = Page(found, offset, SearchPageSize);
            return Task.FromResult(new TrackPage(tracks, next));
        }

        var total = source.Kind == SourceKind.Album ? 11 : Playlists.Single(p => p.Source == source).TrackCount;
        var (items, more) = Page(Enumerable.Range(0, total).Select(i => MakeTrack(source.Id, i)), offset, PageSize);
        return Task.FromResult(new TrackPage(items, more));
    }

    public Task<SourcePage> SearchAsync(SearchKind kind, string text, int offset, CancellationToken cancel = default)
    {
        var all = kind switch
        {
            SearchKind.Albums => Albums.Select((name, i) =>
                new TrackSource(SourceKind.Album, $"album{i}", name, $"demo:album{i}", Artists[i % Artists.Length])),
            SearchKind.Artists => Artists.Select(name => new TrackSource(SourceKind.TrackSearch, $"artist:{name}", name)),
            _ => Playlists.Skip(1).Select(p => p.Source),
        };
        var (sources, next) = Page(all.Where(s => Matches($"{s.Name} {s.Detail}", text)), offset, SearchPageSize);
        return Task.FromResult(new SourcePage(sources, next));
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
        TrackSource source, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel = default)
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

    private static bool Matches(string name, string text) => name.Contains(text, StringComparison.OrdinalIgnoreCase);

    private static (IReadOnlyList<T> Items, int? NextOffset) Page<T>(IEnumerable<T> all, int offset, int size)
    {
        var items = all.Skip(offset).Take(size + 1).ToList();
        return items.Count > size ? (items[..size], offset + size) : (items, null);
    }

    private static TrackSource MakePlaylist(string id, string name) =>
        new(SourceKind.Playlist, id, name, $"demo:{id}", "Demo user");

    private static Track MakeTrack(string source, int index)
    {
        var seed = index * 7 + source.Length;
        return new Track($"demo:{source}:{index}", Titles[seed % Titles.Length], Artists[seed % Artists.Length],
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
