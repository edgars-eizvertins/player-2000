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
        model = new MainViewModel(demo, demo, demo, clock);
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

        await model.LoadMoreTracksAsync();
        await model.LoadMoreTracksAsync();
        await model.LoadMoreTracksAsync();

        Assert.Equal(Enumerable.Range(0, 134), model.Tracks.Select(t => t.Index));
    }

    [Fact]
    public async Task Empty_playlist_says_so()
    {
        await model.StartAsync();

        model.SelectedPlaylist = model.Playlists.Single(p => p.TrackCount == 0);

        Assert.Empty(model.Tracks);
        Assert.Equal("No tracks here yet", model.TrackListNote);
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

    private sealed class BrokenPlayer(IPlayer inner) : IPlayer
    {
        public Task<PlayerStatus?> GetStatusAsync() => Task.FromResult<PlayerStatus?>(null);

        public Task PlayAsync(Playlist playlist, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel) =>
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
