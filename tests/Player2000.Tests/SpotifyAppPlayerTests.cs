using System.Net;
using System.Text.Json;
using Player2000.Music;
using Player2000.Playback;
using Player2000.Spotify;
using Tmds.DBus.Protocol;

namespace Player2000.Tests;

public class SpotifyAppPlayerTests
{
    private static readonly TrackSource Playlist = new(SourceKind.Playlist, "p", "Test", "spotify:playlist:p");
    private static readonly List<Track> Tracks = [.. Enumerable.Range(0, 5).Select(i =>
        new Track($"spotify:track:t{i}", $"Title {i}", "Artist", TimeSpan.FromMinutes(3 + i), i))];

    private readonly PretendSpotify spotify = new();
    private readonly SpotifyAppPlayer player;

    public SpotifyAppPlayerTests()
    {
        var http = new HttpClient(spotify);
        var account = new SpotifyAccount(http, new MemoryTokenStore("login"), TimeProvider.System, _ => { });
        player = new SpotifyAppPlayer(spotify, new SpotifyApi(http, account), _ => { })
        {
            TrackTimeout = TimeSpan.FromMilliseconds(300),
        };
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Chosen_track_plays_with_shuffle_on_and_shuffle_stays_on()
    {
        spotify.Shuffle = true;

        await player.PlayAsync(Playlist, Tracks, Tracks[3], Cancel);

        Assert.Equal("spotify:track:t3", spotify.TrackUri);
        Assert.True(spotify.Shuffle);
    }

    [Fact]
    public async Task Shuffle_that_was_off_stays_off()
    {
        await player.PlayAsync(Playlist, Tracks, Tracks[3], Cancel);

        Assert.Equal("spotify:track:t3", spotify.TrackUri);
        Assert.False(spotify.WasShuffleTouched);
    }

    [Fact]
    public async Task Wrong_track_is_reported_and_shuffle_comes_back()
    {
        spotify.Shuffle = true;
        spotify.IgnoresChoice = true;

        var error = await Assert.ThrowsAsync<PlayerException>(() => player.PlayAsync(Playlist, Tracks, Tracks[3], Cancel));

        Assert.Equal("Spotify did not play the chosen track", error.Message);
        Assert.True(spotify.Shuffle);
    }

    [Fact]
    public async Task Newer_choice_wins_and_shuffle_still_comes_back()
    {
        spotify.Shuffle = true;
        spotify.IgnoresChoice = true;
        using var older = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var first = player.PlayAsync(Playlist, Tracks, Tracks[1], older.Token);
        await Task.Delay(50, Cancel);
        Assert.True((await player.GetStatusAsync())!.Shuffle, "The shuffle lamp must not blink while a track starts");

        spotify.IgnoresChoice = false;
        older.Cancel();
        await player.PlayAsync(Playlist, Tracks, Tracks[4], Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal("spotify:track:t4", spotify.TrackUri);
        Assert.True(spotify.Shuffle);
    }

    [Fact]
    public void Another_copy_of_the_same_recording_counts_as_the_track()
    {
        var status = new PlayerStatus(true, "spotify:track:copy", "Title 1", "Artist",
            TimeSpan.FromMinutes(4), default, 1, false, RepeatMode.Off);

        Assert.True(status.IsOn(Tracks[1]));
        Assert.False(status.IsOn(Tracks[2]));
    }

    /// <summary>The Spotify app and Web API in one. With shuffle on it starts a random track, as users saw.</summary>
    private sealed class PretendSpotify : HttpMessageHandler, ISpotifyApp
    {
        public string TrackUri { get; private set; } = "spotify:track:before";

        public bool Shuffle { get; set; }

        public bool WasShuffleTouched { get; private set; }

        public bool IgnoresChoice { get; set; }

        public Task<PlayerStatus?> GetStatusAsync() => Task.FromResult<PlayerStatus?>(new PlayerStatus(
            true, TrackUri, "", "", default, default, 1, Shuffle, RepeatMode.Off));

        public Task CallAsync(string command) => Task.CompletedTask;

        public Task SeekAsync(string trackUri, TimeSpan position) => Task.CompletedTask;

        public Task SetAsync(string property, VariantValue value)
        {
            Assert.Equal("Shuffle", property);
            Shuffle = value.GetBool();
            WasShuffleTouched = true;
            return Task.CompletedTask;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/token"))
            {
                return Answer("""{"access_token":"a","expires_in":3600}""");
            }

            if (path.EndsWith("/devices"))
            {
                return Answer($$"""{"devices":[{"id":"d","type":"Computer","name":"{{Environment.MachineName}}"}]}""");
            }

            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancel)).RootElement;
            var wanted = body.GetProperty("offset").GetProperty("uri").GetString()!;
            TrackUri = Shuffle || IgnoresChoice ? "spotify:track:random" : wanted;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        private static HttpResponseMessage Answer(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json) };
    }
}
