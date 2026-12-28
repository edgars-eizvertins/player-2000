using System.Text.Json;
using Player2000.Music;

namespace Player2000.Spotify;

/// <summary>
/// Reads Spotify's answers. Spotify renamed "tracks" to "items" and "track" to "item" in February 2026
/// and later restored some old fields, so both names are accepted.
/// </summary>
internal static class SpotifyJson
{
    public static int? NextOffset(JsonElement page, int offset)
    {
        var count = page.GetProperty("items").GetArrayLength();
        return count > 0 && Text(page, "next") is not null ? offset + count : null;
    }

    public static IEnumerable<TrackSource> ReadPlaylists(JsonElement page) =>
        from item in Objects(page)
        let id = Text(item, "id")
        where id is not null
        select new TrackSource(SourceKind.Playlist, id, Text(item, "name") ?? "Untitled", $"spotify:playlist:{id}",
            Child(item, "owner") is { } owner ? Text(owner, "display_name") ?? "" : "");

    public static IEnumerable<TrackSource> ReadAlbums(JsonElement page) =>
        from item in Objects(page)
        let id = Text(item, "id")
        where id is not null
        select new TrackSource(
            SourceKind.Album, id, Text(item, "name") ?? "Untitled", $"spotify:album:{id}", ReadArtistNames(item));

    /// <summary>Spotify no longer lists an artist's top tracks, so an artist opens as a search for their tracks.</summary>
    public static IEnumerable<TrackSource> ReadArtists(JsonElement page) =>
        from item in Objects(page)
        let name = Text(item, "name")
        where name is not null
        select new TrackSource(SourceKind.TrackSearch, $"artist:{name}", name);

    public static IReadOnlyList<Track> ReadTracks(JsonElement page, int offset)
    {
        var tracks = new List<Track>();
        var index = offset - 1;
        foreach (var entry in page.GetProperty("items").EnumerateArray())
        {
            // Counted before any skip: Spotify's play request uses the position among all items.
            index++;
            // Playlists wrap each track; albums and search results list the tracks directly.
            var item = Child(entry, "item", "track") ?? entry;
            if (item.ValueKind != JsonValueKind.Object
                || Text(item, "uri") is not { } uri
                || uri.StartsWith("spotify:local:", StringComparison.Ordinal))
            {
                continue;
            }

            var duration = item.TryGetProperty("duration_ms", out var ms) ? ms.GetInt64() : 0;
            tracks.Add(new Track(uri, Text(item, "name") ?? "Untitled", ReadArtistNames(item),
                TimeSpan.FromMilliseconds(duration), index));
        }

        return tracks;
    }

    public static IReadOnlyList<SpotifyDevice> ReadDevices(JsonElement answer) =>
    [
        .. from device in answer.GetProperty("devices").EnumerateArray()
           let id = Text(device, "id")
           where id is not null
           select new SpotifyDevice(id, Text(device, "name") ?? "", Text(device, "type") ?? "",
               device.TryGetProperty("is_active", out var active) && active.GetBoolean()),
    ];

    public static string? ReadError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return Child(document.RootElement, "error") is { } error ? Text(error, "message") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Spotify puts null in place of items it cannot show.</summary>
    private static IEnumerable<JsonElement> Objects(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object);

    private static string ReadArtistNames(JsonElement item)
    {
        if (item.TryGetProperty("artists", out var artists) && artists.ValueKind == JsonValueKind.Array)
        {
            return string.Join(", ", artists.EnumerateArray().Select(a => Text(a, "name")).OfType<string>());
        }

        return Child(item, "show") is { } show ? Text(show, "name") ?? "" : "";
    }

    private static JsonElement? Child(JsonElement parent, params ReadOnlySpan<string> names)
    {
        if (parent.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in names)
            {
                if (parent.TryGetProperty(name, out var child) && child.ValueKind == JsonValueKind.Object)
                {
                    return child;
                }
            }
        }

        return null;
    }

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
