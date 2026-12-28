using System.Net;
using System.Text.Json;
using Player2000.Music;
using Player2000.Playback;
using Player2000.Spotify;

namespace Player2000.Tests;

/// <summary>All answers here are invented; no Spotify content belongs in this repository.</summary>
public class SpotifyTests
{
    private const string Token1 = """{"access_token":"access-1","expires_in":3600,"refresh_token":"refresh-2"}""";
    private const string Token2 = """{"access_token":"access-2","expires_in":3600}""";
    private const string NoDevices = """{"devices":[]}""";

    private readonly ManualClock clock = new();
    private readonly MemoryTokenStore store = new("refresh-1");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Access_token_is_reused_until_it_expires_and_the_new_login_is_saved()
    {
        var (api, http) = CreateApi((HttpStatusCode.OK, Token1), (HttpStatusCode.OK, NoDevices),
            (HttpStatusCode.OK, NoDevices), (HttpStatusCode.OK, Token2), (HttpStatusCode.OK, NoDevices));

        await api.GetDevicesAsync(Cancel);
        await api.GetDevicesAsync(Cancel);
        clock.Advance(3600);
        await api.GetDevicesAsync(Cancel);

        Assert.Equal([null, "access-1", "access-1", null, "access-2"], http.Requests.Select(r => r.Token));
        Assert.Contains("refresh_token=refresh-2", http.Requests[3].Body);
        Assert.Equal("refresh-2", store.Token);
    }

    [Fact]
    public async Task Refused_token_is_renewed_once()
    {
        var (api, http) = CreateApi((HttpStatusCode.OK, Token1), (HttpStatusCode.Unauthorized, "{}"),
            (HttpStatusCode.OK, Token2), (HttpStatusCode.OK, NoDevices));

        await api.GetDevicesAsync(Cancel);

        Assert.Equal("access-2", http.Requests[^1].Token);
    }

    [Fact]
    public async Task Revoked_login_is_forgotten()
    {
        var (api, _) = CreateApi((HttpStatusCode.BadRequest, """{"error":"invalid_grant"}"""));

        await Assert.ThrowsAsync<LoginExpiredException>(() => api.GetDevicesAsync(Cancel));

        Assert.Null(store.Token);
    }

    [Fact]
    public async Task Other_login_errors_keep_the_saved_login()
    {
        var (api, _) = CreateApi((HttpStatusCode.ServiceUnavailable, ""));

        await Assert.ThrowsAsync<PlayerException>(() => api.GetDevicesAsync(Cancel));

        Assert.Equal("refresh-1", store.Token);
    }

    [Fact]
    public async Task Spotify_error_text_reaches_the_user()
    {
        var (api, _) = CreateApi((HttpStatusCode.OK, Token1),
            (HttpStatusCode.Forbidden, """{"error":{"status":403,"message":"Premium required"}}"""));

        var error = await Assert.ThrowsAsync<PlayerException>(() => api.GetDevicesAsync(Cancel));

        Assert.Equal("Spotify: Premium required", error.Message);
    }

    [Fact]
    public async Task Playlist_plays_as_a_whole_from_the_chosen_track()
    {
        var (api, http) = CreateApi((HttpStatusCode.OK, Token1), (HttpStatusCode.NoContent, ""));
        var playlist = new TrackSource(SourceKind.Playlist, "p1", "Test", "spotify:playlist:p1");
        Track[] tracks = [MakeTrack(0), MakeTrack(2)];

        await api.PlayAsync("device 1", playlist, tracks, tracks[1], Cancel);

        Assert.Equal("PUT", http.Requests[1].Method);
        Assert.EndsWith("me/player/play?device_id=device%201", new Uri(http.Requests[1].Url).AbsoluteUri);
        Assert.Equal("""{"context_uri":"spotify:playlist:p1","offset":{"uri":"spotify:track:t2"}}""", http.Requests[1].Body);
    }

    [Fact]
    public async Task Liked_songs_play_as_a_limited_list_from_the_chosen_track()
    {
        var (api, http) = CreateApi((HttpStatusCode.OK, Token1), (HttpStatusCode.NoContent, ""));
        var tracks = Enumerable.Range(0, 150).Select(MakeTrack).ToList();

        await api.PlayAsync("d", SpotifyApi.LikedSongs, tracks, tracks[10], Cancel);

        var uris = JsonDocument.Parse(http.Requests[1].Body).RootElement.GetProperty("uris").EnumerateArray().ToList();
        Assert.Equal("spotify:track:t10", uris[0].GetString());
        Assert.Equal(SpotifyApi.MaxTracksPerPlay, uris.Count);
    }

    [Theory]
    [InlineData("item")]
    [InlineData("track")]
    public void Tracks_keep_their_real_position_when_items_are_skipped(string name)
    {
        var page = Parse($$$$"""
            {"next":"more","items":[
              {"{{{{name}}}}":{"uri":"spotify:track:a","name":"One","duration_ms":61000,"artists":[{"name":"X"},{"name":"Y"}]}},
              {"{{{{name}}}}":null},
              {"{{{{name}}}}":{"uri":"spotify:local:b","name":"My file","duration_ms":1000,"artists":[]}},
              {"{{{{name}}}}":{"uri":"spotify:episode:c","name":"Talk","duration_ms":3700000,"show":{"name":"A Show"}}}
            ]}
            """);

        var tracks = SpotifyJson.ReadTracks(page, 50);

        Assert.Equal([50, 53], tracks.Select(t => t.Index));
        Assert.Equal(["X, Y - One", "A Show - Talk"], tracks.Select(t => t.DisplayName));
        Assert.Equal(["1:01", "1:01:40"], tracks.Select(t => t.DisplayDuration));
        Assert.Equal(54, SpotifyJson.NextOffset(page, 50));
    }

    [Theory]
    [InlineData("items")]
    [InlineData("tracks")]
    public void Playlists_are_read_with_old_and_new_field_names(string name)
    {
        var page = Parse($$$$"""{"next":null,"items":[null,{"id":"p","name":"Mine","{{{{name}}}}":{"total":7},"owner":{"display_name":"Me"}}]}""");

        Assert.Equal([new TrackSource(SourceKind.Playlist, "p", "Mine", "spotify:playlist:p", "Me")], SpotifyJson.ReadPlaylists(page));
        Assert.Null(SpotifyJson.NextOffset(page, 0));
    }

    [Fact]
    public async Task Track_search_reads_plain_tracks_and_the_text_is_escaped()
    {
        var (api, http) = CreateApi((HttpStatusCode.OK, Token1), (HttpStatusCode.OK, """
            {"tracks":{"next":"more","items":[
              {"uri":"spotify:track:a","name":"One","duration_ms":61000,"track":true,"artists":[{"name":"X"}]}, null
            ]}}
            """));

        var page = await api.GetTracksAsync(new TrackSource(SourceKind.TrackSearch, "a&b ž", "a&b ž"), 20, Cancel);

        Assert.EndsWith("search?type=track&limit=10&offset=20&q=a%26b%20%C5%BE", new Uri(http.Requests[1].Url).AbsoluteUri);
        Assert.Equal("X - One", Assert.Single(page.Tracks).DisplayName);
        Assert.Equal(22, page.NextOffset);
    }

    [Fact]
    public async Task Search_stops_where_spotify_stops()
    {
        var full = string.Join(',', Enumerable.Repeat("null", 10));
        var (api, _) = CreateApi((HttpStatusCode.OK, Token1),
            (HttpStatusCode.OK, $$$"""{"albums":{"next":"more","items":[{{{full}}}]}}"""),
            (HttpStatusCode.OK, $$$"""{"albums":{"next":"more","items":[{{{full}}}]}}"""));

        Assert.Equal(990, (await api.SearchAsync(SearchKind.Albums, "x", 980, Cancel)).NextOffset);
        Assert.Null((await api.SearchAsync(SearchKind.Albums, "x", 990, Cancel)).NextOffset);
    }

    [Fact]
    public void Albums_and_artists_open_as_track_sources()
    {
        var albums = Parse("""{"items":[null,{"id":"a1","name":"Tone","artists":[{"name":"X"}]}]}""");
        var artists = Parse("""{"items":[{"id":"x1","name":"Some One"}]}""");

        Assert.Equal([new TrackSource(SourceKind.Album, "a1", "Tone", "spotify:album:a1", "X")], SpotifyJson.ReadAlbums(albums));
        Assert.Equal([new TrackSource(SourceKind.TrackSearch, "artist:Some One", "Some One")], SpotifyJson.ReadArtists(artists));
    }

    [Fact]
    public void Only_the_computer_with_the_right_name_is_chosen()
    {
        SpotifyDevice[] devices =
            [new("1", "laptop", "Smartphone", true), new("2", "office", "Computer", true), new("3", "Laptop", "Computer", false)];

        Assert.Equal("3", SpotifyAppPlayer.FindByName(devices, "laptop")?.Id);
        Assert.Null(SpotifyAppPlayer.FindByName(devices, "kitchen"));
    }

    [Fact]
    public void Login_address_proves_the_verifier_without_showing_it()
    {
        // Verifier and challenge from RFC 7636, appendix B.
        var url = SpotifyAccount.BuildLoginUrl("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk", "state-1");

        Assert.Contains("code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", url);
        Assert.Contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A5543%2Fcallback", url);
        Assert.DoesNotContain("dBjftJeZ4CVP", url);
    }

    [Fact]
    public async Task Login_ignores_a_wrong_state_and_saves_the_login()
    {
        var http = new FakeHttp((HttpStatusCode.OK, Token1));
        var opened = new TaskCompletionSource<string>();
        var account = new SpotifyAccount(new HttpClient(http), store, clock, opened.SetResult);

        var login = account.ConnectAsync(Cancel);
        var state = new Uri(await opened.Task).Query.Split('&').Single(p => p.StartsWith("state="))[6..];
        using var browser = new HttpClient();
        using var wrong = await browser.GetAsync($"{SpotifyAccount.RedirectUri}?code=evil&state=guess", Cancel);
        using var right = await browser.GetAsync($"{SpotifyAccount.RedirectUri}?code=good&state={state}", Cancel);
        await login;

        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Contains("code=good", http.Requests.Single().Body);
        Assert.Equal("refresh-2", store.Token);
    }

    private static Track MakeTrack(int index) =>
        new($"spotify:track:t{index}", $"Title {index}", "Artist", TimeSpan.FromMinutes(3), index);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private (SpotifyApi Api, FakeHttp Http) CreateApi(params (HttpStatusCode, string)[] answers)
    {
        var http = new FakeHttp(answers);
        var client = new HttpClient(http);
        return (new SpotifyApi(client, new SpotifyAccount(client, store, clock, _ => { })), http);
    }
}
