using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Player2000.Music;

namespace Player2000.Spotify;

public sealed record SpotifyDevice(string Id, string Name, string Type, bool IsActive);

/// <summary>The few Spotify Web API calls the player needs.</summary>
public sealed class SpotifyApi(HttpClient http, SpotifyAccount account) : IMusicLibrary
{
    /// <summary>Spotify limits how many separate tracks one play request may carry.</summary>
    public const int MaxTracksPerPlay = 100;

    private const int PageSize = 50;
    private const int SearchPageSize = 10;

    /// <summary>Spotify refuses to look further into search results than this.</summary>
    private const int SearchDepth = 1000;

    private const string BaseUrl = "https://api.spotify.com/v1/";
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    public static TrackSource LikedSongs { get; } = new(SourceKind.LikedSongs, "liked", "Liked Songs");

    public async Task<IReadOnlyList<TrackSource>> GetPlaylistsAsync(CancellationToken cancel = default)
    {
        var playlists = new List<TrackSource> { LikedSongs };
        for (int? offset = 0; offset is not null;)
        {
            var page = await GetAsync($"me/playlists?limit={PageSize}&offset={offset}", cancel);
            playlists.AddRange(SpotifyJson.ReadPlaylists(page));
            offset = SpotifyJson.NextOffset(page, offset.Value);
        }

        return playlists;
    }

    public async Task<TrackPage> GetTracksAsync(TrackSource source, int offset, CancellationToken cancel = default)
    {
        if (source.Kind == SourceKind.TrackSearch)
        {
            var (found, next) = await SearchPageAsync("track", source.Id, offset, cancel);
            return new TrackPage(SpotifyJson.ReadTracks(found, offset), next);
        }

        var path = source.Kind switch
        {
            SourceKind.LikedSongs => "me/tracks",
            SourceKind.Album => $"albums/{source.Id}/tracks",
            _ => $"playlists/{source.Id}/items",
        };
        var page = await GetAsync($"{path}?limit={PageSize}&offset={offset}", cancel);
        return new TrackPage(SpotifyJson.ReadTracks(page, offset), SpotifyJson.NextOffset(page, offset));
    }

    public async Task<SourcePage> SearchAsync(
        SearchKind kind, string text, int offset, CancellationToken cancel = default)
    {
        var (type, read) = kind switch
        {
            SearchKind.Albums => ("album", (Func<JsonElement, IEnumerable<TrackSource>>)SpotifyJson.ReadAlbums),
            SearchKind.Artists => ("artist", SpotifyJson.ReadArtists),
            SearchKind.Playlists => ("playlist", SpotifyJson.ReadPlaylists),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var (page, next) = await SearchPageAsync(type, text, offset, cancel);
        return new SourcePage([.. read(page)], next);
    }

    public async Task<IReadOnlyList<SpotifyDevice>> GetDevicesAsync(CancellationToken cancel = default) =>
        SpotifyJson.ReadDevices(await GetAsync("me/player/devices", cancel));

    public async Task PlayAsync(
        string deviceId, TrackSource source, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel = default)
    {
        object body = source.ContextUri is { } context
            ? new { context_uri = context, offset = new { position = start.Index } }
            : new { uris = loaded.Where(t => t.Index >= start.Index).Take(MaxTracksPerPlay).Select(t => t.Uri) };
        using var response = await SendAsync(
            HttpMethod.Put, $"me/player/play?device_id={Uri.EscapeDataString(deviceId)}", body, cancel);
    }

    private async Task<(JsonElement Page, int? NextOffset)> SearchPageAsync(
        string type, string text, int offset, CancellationToken cancel)
    {
        var answer = await GetAsync(
            $"search?type={type}&limit={SearchPageSize}&offset={offset}&q={Uri.EscapeDataString(text)}", cancel);
        var page = answer.GetProperty(type + "s");
        var next = SpotifyJson.NextOffset(page, offset);
        return (page, next + SearchPageSize <= SearchDepth ? next : null);
    }

    private async Task<JsonElement> GetAsync(string path, CancellationToken cancel)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, cancel);
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancel);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body, CancellationToken cancel)
    {
        string? rejectedToken = null;
        for (var attempt = 1; ; attempt++)
        {
            var token = await account.GetAccessTokenAsync(rejectedToken, cancel);
            using var request = new HttpRequestMessage(method, BaseUrl + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            var response = await http.SendAsync(request, cancel);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                if (attempt == 1 && response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    rejectedToken = token;
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
                    if (attempt == 1 && wait <= LongestWait)
                    {
                        await Task.Delay(wait, cancel);
                        continue;
                    }

                    throw new PlayerException($"Spotify asks for a pause of {Math.Ceiling(wait.TotalSeconds)} s");
                }

                throw new PlayerException(await DescribeAsync(response, cancel));
            }
        }
    }

    private static async Task<string> DescribeAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        var body = await response.Content.ReadAsStringAsync(cancel);
        return SpotifyJson.ReadError(body) is { } message
            ? $"Spotify: {message}"
            : $"Spotify answered with error {(int)response.StatusCode}";
    }
}
