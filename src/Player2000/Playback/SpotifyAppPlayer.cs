using Player2000.Music;
using Player2000.Spotify;

namespace Player2000.Playback;

/// <summary>
/// Plays through the official Spotify app. Everyday controls go to the app directly; only choosing
/// what to play needs the Web API.
/// </summary>
public sealed class SpotifyAppPlayer(MprisClient app, SpotifyApi api, Action<string> openUri) : IPlayer
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private string? deviceId;

    public Task<PlayerStatus?> GetStatusAsync() => app.GetStatusAsync();

    public async Task PlayAsync(
        Playlist playlist, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel = default)
    {
        if (await app.GetStatusAsync() is null)
        {
            // Spotify may get a new device ID each time it starts.
            deviceId = null;
            openUri("spotify:");
        }

        deviceId ??= await WaitForDeviceAsync(cancel);
        try
        {
            await api.PlayAsync(deviceId, playlist, loaded, start, cancel);
        }
        catch (PlayerException)
        {
            deviceId = null;
            throw;
        }
    }

    public Task PlayAsync() => app.CallAsync("Play");

    public Task PauseAsync() => app.CallAsync("Pause");

    public Task NextAsync() => app.CallAsync("Next");

    public Task PreviousAsync() => app.CallAsync("Previous");

    public Task SeekAsync(string trackUri, TimeSpan position) => app.SeekAsync(trackUri, position);

    public Task SetVolumeAsync(double volume) => app.SetAsync("Volume", volume);

    public Task SetShuffleAsync(bool shuffle) => app.SetAsync("Shuffle", shuffle);

    public Task SetRepeatAsync(RepeatMode repeat) => app.SetAsync("LoopStatus", repeat switch
    {
        RepeatMode.All => "Playlist",
        RepeatMode.One => "Track",
        _ => "None",
    });

    public void OpenInSpotify(string uri) => openUri(uri);

    internal static SpotifyDevice? FindByName(IReadOnlyList<SpotifyDevice> devices, string computerName) =>
        devices.FirstOrDefault(d => d.Type == "Computer"
            && d.Name.Equals(computerName, StringComparison.OrdinalIgnoreCase));

    /// <summary>A freshly started Spotify app needs a few seconds before it is listed as a device.</summary>
    private async Task<string> WaitForDeviceAsync(CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(StartTimeout);
        IReadOnlyList<SpotifyDevice> devices = [];
        try
        {
            while (true)
            {
                devices = await api.GetDevicesAsync(timeout.Token);
                if (FindByName(devices, Environment.MachineName) is { } device)
                {
                    return device.Id;
                }

                await Task.Delay(PollInterval, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            // Never guess between several computers: that could start music in another room.
            return devices.Where(d => d.Type == "Computer").ToList() is [var only]
                ? only.Id
                : throw new PlayerException("Spotify did not get ready on this computer");
        }
    }
}
