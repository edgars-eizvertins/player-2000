using Player2000.Demo;
using Player2000.Music;
using Player2000.ViewModels;

namespace Player2000.Tests;

public class MainViewModelTests
{
    private readonly ManualClock clock = new();
    private readonly DemoSpotify demo;
    private readonly MainViewModel model;

    public MainViewModelTests()
    {
        demo = new DemoSpotify(clock);
        model = new MainViewModel(demo, demo, demo, clock) { SearchDelay = TimeSpan.Zero };
    }

    [Fact]
    public async Task First_run_asks_to_connect_and_then_shows_playlists()
    {
        var fresh = new DemoSpotify(clock, connected: false);
        var first = new MainViewModel(fresh, fresh, fresh, clock);

        await first.StartAsync();
        Assert.True(first.NeedsConnection);
        Assert.Empty(first.Playlists);

        await first.ConnectCommand.ExecuteAsync(null);
        Assert.False(first.NeedsConnection);
        Assert.Equal("Liked Songs", first.SelectedPlaylist?.Name);
        Assert.NotEmpty(first.Tracks);
    }

    [Fact]
    public async Task Long_playlists_load_page_by_page_to_the_end()
    {
        await model.StartAsync();
        Assert.Equal(50, model.Tracks.Count);

        await model.LoadMoreAsync();
        await model.LoadMoreAsync();
        await model.LoadMoreAsync();

        Assert.Equal(Enumerable.Range(0, 134), model.Tracks.Select(t => t.Index));
    }

    [Fact]
    public async Task Empty_playlist_says_so()
    {
        await model.StartAsync();

        model.SelectedPlaylist = model.Playlists.Single(p => p.Id == "empty");

        Assert.Empty(model.Tracks);
        Assert.Equal("No tracks here yet", model.ListNote);
    }

    [Fact]
    public async Task Playing_a_track_updates_the_display()
    {
        await model.StartAsync();

        await model.PlayTrack(model.Tracks[3]);
        clock.Advance(65);
        await model.RefreshStatusAsync();

        Assert.True(model.IsPlaying);
        Assert.Equal(model.Tracks[3].Uri, model.CurrentTrackUri);
        Assert.Equal(model.Tracks[3].DisplayName, model.DisplayTitle);
        Assert.Equal("1:05", model.DisplayTime);
    }

    [Fact]
    public async Task Status_does_not_move_the_slider_while_the_user_drags_it()
    {
        await model.StartAsync();
        await model.PlayTrack(model.Tracks[0]);

        model.IsSeeking = true;
        model.PositionSeconds = 90;
        clock.Advance(1);
        await model.RefreshStatusAsync();
        Assert.Equal(90, model.PositionSeconds);

        await model.SeekAsync(90);
        clock.Advance(5);
        await model.RefreshStatusAsync();
        Assert.Equal(95, model.PositionSeconds);
    }

    [Fact]
    public async Task Volume_goes_to_the_player_only_when_the_user_changes_it()
    {
        await model.StartAsync();
        Assert.Equal(0.7, model.Volume);

        model.Volume = 0.2;

        Assert.Equal(0.2, (await demo.GetStatusAsync())!.Volume);
    }

    [Fact]
    public async Task Exit_pauses_only_music_this_app_started()
    {
        await model.StartAsync();
        await demo.PlayAsync(model.Playlists[0], [.. model.Tracks], model.Tracks[0], CancellationToken.None);
        await model.RefreshStatusAsync();
        await model.StopOnExitAsync();
        Assert.True((await demo.GetStatusAsync())!.IsPlaying);

        await model.PlayTrack(model.Tracks[1]);
        await model.StopOnExitAsync();
        Assert.False((await demo.GetStatusAsync())!.IsPlaying);
    }

    [Fact]
    public async Task Player_problem_shows_on_the_display_and_goes_away()
    {
        var broken = new BrokenPlayer(demo);
        var other = new MainViewModel(demo, demo, broken, clock);
        await other.StartAsync();

        await other.PlayTrack(other.Tracks[0]);
        Assert.Equal("Spotify did not get ready on this computer", other.DisplayTitle);

        clock.Advance(10);
        await other.RefreshStatusAsync();
        Assert.Null(other.Message);
    }

    [Fact]
    public async Task Search_replaces_the_list_and_clearing_it_returns_to_the_playlist()
    {
        await model.StartAsync();
        model.SelectedPlaylist = model.Playlists[1];

        model.SearchText = "tram";
        Assert.Null(model.SelectedPlaylist);
        Assert.Equal(10, model.Tracks.Count);
        Assert.All(model.Tracks, t => Assert.Contains("tram", t.DisplayName, StringComparison.OrdinalIgnoreCase));

        await model.LoadMoreAsync();
        Assert.Equal(20, model.Tracks.Count);

        model.SearchText = "";
        Assert.Equal(model.Playlists[1], model.SelectedPlaylist);
        Assert.Equal(42, model.Tracks.Count);
    }

    [Fact]
    public async Task Choosing_a_playlist_ends_the_search()
    {
        await model.StartAsync();
        model.SearchText = "tram";

        model.SelectedPlaylist = model.Playlists[5];

        Assert.Equal("", model.SearchText);
        Assert.False(model.IsSearching);
        Assert.Equal(12, model.Tracks.Count);
    }

    [Fact]
    public async Task Found_album_opens_plays_and_leads_back_to_the_results()
    {
        await model.StartAsync();
        model.SearchKind = SearchKind.Albums;
        model.SearchText = "tone";
        var album = Assert.Single(model.Results);

        model.OpenResult(album);
        Assert.False(model.ShowsResults);
        Assert.False(model.ShowsKinds);
        await model.PlayTrack(model.Tracks[2]);
        Assert.Equal(model.Tracks[2].Uri, model.CurrentTrackUri);

        model.BackToResultsCommand.Execute(null);
        Assert.True(model.ShowsResults);
        Assert.Equal([album], model.Results);
    }

    [Fact]
    public async Task First_result_plays_or_opens()
    {
        await model.StartAsync();
        model.SearchText = "buffering";
        await model.UseFirstResultAsync();
        Assert.Equal(model.Tracks[0].Uri, model.CurrentTrackUri);

        model.SearchKind = SearchKind.Artists;
        model.SearchText = "comet";
        await model.UseFirstResultAsync();
        Assert.Equal("Paper Comet", model.OpenedResult?.Name);
        Assert.All(model.Tracks, t => Assert.Contains("Paper Comet", t.Artists));
    }

    [Fact]
    public async Task Nothing_found_is_said_plainly()
    {
        await model.StartAsync();

        model.SearchText = "zzz";

        Assert.Empty(model.Tracks);
        Assert.Equal("Nothing found for \"zzz\"", model.ListNote);
    }

    [Fact]
    public async Task Fast_typing_sends_one_search_and_a_failure_can_be_retried()
    {
        var library = new FlakyLibrary(demo);
        var other = new MainViewModel(demo, library, demo, clock) { SearchDelay = TimeSpan.FromMilliseconds(50) };
        await other.StartAsync();
        library.Opened.Clear();
        library.IsBroken = true;

        other.SearchText = "t";
        other.SearchText = "tr";
        other.SearchText = "tram";
        Assert.Equal(50, other.Tracks.Count);
        await other.UseFirstResultAsync();

        Assert.Equal(["tram"], library.Opened);
        Assert.True(other.CanRetry);
        Assert.False(other.IsPlaying);

        library.IsBroken = false;
        await other.RetryCommand.ExecuteAsync(null);
        Assert.False(other.CanRetry);
        Assert.Equal(10, other.Tracks.Count);
    }

    private sealed class FlakyLibrary(IMusicLibrary inner) : IMusicLibrary
    {
        public bool IsBroken { get; set; }

        public List<string> Opened { get; } = [];

        public Task<IReadOnlyList<TrackSource>> GetPlaylistsAsync(CancellationToken cancel) => inner.GetPlaylistsAsync(cancel);

        public Task<TrackPage> GetTracksAsync(TrackSource source, int offset, CancellationToken cancel)
        {
            Opened.Add(source.Id);
            return IsBroken ? throw new HttpRequestException() : inner.GetTracksAsync(source, offset, cancel);
        }

        public Task<SourcePage> SearchAsync(SearchKind kind, string text, int offset, CancellationToken cancel) =>
            inner.SearchAsync(kind, text, offset, cancel);
    }

    private sealed class BrokenPlayer(IPlayer inner) : IPlayer
    {
        public Task<PlayerStatus?> GetStatusAsync() => Task.FromResult<PlayerStatus?>(null);

        public Task PlayAsync(TrackSource source, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel) =>
            throw new PlayerException("Spotify did not get ready on this computer");

        public Task PlayAsync() => inner.PlayAsync();

        public Task PauseAsync() => inner.PauseAsync();

        public Task NextAsync() => inner.NextAsync();

        public Task PreviousAsync() => inner.PreviousAsync();

        public Task SeekAsync(string trackUri, TimeSpan position) => inner.SeekAsync(trackUri, position);

        public Task SetVolumeAsync(double volume) => inner.SetVolumeAsync(volume);

        public Task SetShuffleAsync(bool shuffle) => inner.SetShuffleAsync(shuffle);

        public Task SetRepeatAsync(RepeatMode repeat) => inner.SetRepeatAsync(repeat);

        public void OpenInSpotify(string uri) => inner.OpenInSpotify(uri);
    }
}
