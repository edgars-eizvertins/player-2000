using System.Diagnostics;
using Player2000.Music;
using Player2000.Spotify;

namespace Player2000.Playback;

/// <summary>
/// Plays through the official Spotify app. Everyday controls go to the app directly; only choosing
/// what to play needs the Web API.
/// </summary>
public sealed class SpotifyAppPlayer(ISpotifyApp app, SpotifyApi api, Action<string> openUri) : IPlayer
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StatusInterval = TimeSpan.FromMilliseconds(100);

    private static readonly TimeSpan FreshStart = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim starting = new(1, 1);
    private string? deviceId;

    /// <summary>True while shuffle is off only because a track is being started.</summary>
    private bool isShuffleSuspended;

    /// <summary>How long Spotify may take to switch to the chosen track.</summary>
    internal TimeSpan TrackTimeout { get; init; } = TimeSpan.FromSeconds(6);

    public async Task<PlayerStatus?> GetStatusAsync() =>
        await app.GetStatusAsync() is { } status
            ? status with { Shuffle = status.Shuffle || isShuffleSuspended }
            : null;

    public async Task PlayAsync(
        TrackSource source, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel = default)
    {
        await starting.WaitAsync(cancel);
        try
        {
            await StartAsync(source, loaded, start, cancel);
        }
        finally
        {
            starting.Release();
        }
    }

    private async Task StartAsync(
        TrackSource source, IReadOnlyList<Track> loaded, Track start, CancellationToken cancel)
    {
        if (await app.GetStatusAsync() is null)
        {
            // Spotify may get a new device ID each time it starts.
            deviceId = null;
            openUri("spotify:");
        }

        deviceId ??= await WaitForDeviceAsync(cancel);

        // With shuffle on, Spotify may start somewhere else than asked. So shuffle waits until the
        // chosen track plays, and then mixes only what comes after it.
        if (await app.GetStatusAsync() is { Shuffle: true })
        {
            isShuffleSuspended = true;
            await app.SetAsync("Shuffle", false);
            await WaitForAsync(status => !status.Shuffle, SettleTimeout, cancel);
        }

        try
        {
            await api.PlayAsync(deviceId, source, loaded, start, cancel);

            // The position tells a fresh start from the same track still playing from before.
            if (!await WaitForAsync(
                status => status.IsPlaying && status.IsOn(start) && status.Position < FreshStart, TrackTimeout, cancel))
            {
                throw new PlayerException("Spotify did not play the chosen track");
            }
        }
        catch (PlayerException)
        {
            deviceId = null;
            throw;
        }
        finally
        {
            // When cancelled, a newer choice is waiting and takes over the suspended shuffle.
            if (isShuffleSuspended && !cancel.IsCancellationRequested)
            {
                await app.SetAsync("Shuffle", true);
                await WaitForAsync(status => status.Shuffle, SettleTimeout, cancel);
                isShuffleSuspended = false;
            }
        }
    }

    private async Task<bool> WaitForAsync(Func<PlayerStatus, bool> condition, TimeSpan timeout, CancellationToken cancel)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            if (await app.GetStatusAsync() is { } status && condition(status))
            {
                return true;
            }

            if (Stopwatch.GetElapsedTime(started) >= timeout)
            {
                return false;
            }

            await Task.Delay(StatusInterval, cancel);
        }
    }

    public Task PlayAsync() => app.CallAsync("Play");

    public Task PauseAsync() => app.CallAsync("Pause");

    public Task NextAsync() => app.CallAsync("Next");

    public Task PreviousAsync() => app.CallAsync("Previous");

    public Task SeekAsync(string trackUri, TimeSpan position) => app.SeekAsync(trackUri, position);

    public Task SetVolumeAsync(double volume) => app.SetAsync("Volume", volume);

    public Task SetShuffleAsync(bool shuffle)
    {
        if (isShuffleSuspended)
        {
            isShuffleSuspended = shuffle;
            return Task.CompletedTask;
        }

        return app.SetAsync("Shuffle", shuffle);
    }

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
