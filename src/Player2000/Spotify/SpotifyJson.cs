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

    public static IEnumerable<Playlist> ReadPlaylists(JsonElement page)
    {
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Text(item, "id") is not { } id)
            {
                continue;
            }

            int? total = Child(item, "items", "tracks") is { } contents
                && contents.TryGetProperty("total", out var value) ? value.GetInt32() : null;
            yield return new Playlist(id, Text(item, "name") ?? "Untitled", $"spotify:playlist:{id}", total);
        }
    }

    public static IReadOnlyList<Track> ReadTracks(JsonElement page, int offset)
    {
        var tracks = new List<Track>();
        var index = offset - 1;
        foreach (var entry in page.GetProperty("items").EnumerateArray())
        {
            // Counted before any skip: Spotify's play request uses the position among all items.
            index++;
            if (Child(entry, "item", "track") is not { } item
                || Text(item, "uri") is not { } uri
                || uri.StartsWith("spotify:local:", StringComparison.Ordinal))
            {
                continue;
            }

            var duration = item.TryGetProperty("duration_ms", out var ms) ? ms.GetInt64() : 0;
            tracks.Add(new Track(uri, Text(item, "name") ?? "Untitled", ReadArtists(item),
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

    private static string ReadArtists(JsonElement item)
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
