using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Player2000.Music;
using Player2000.Spotify;
using Tmds.DBus.Protocol;

namespace Player2000.ViewModels;

public sealed partial class MainViewModel(IAccount account, IMusicLibrary library, IPlayer player, TimeProvider clock)
    : ObservableObject
{
    private static readonly TimeSpan MessageTime = TimeSpan.FromSeconds(6);

    /// <summary>How long a slider keeps the user's value while Spotify catches up.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1.5);

    private CancellationTokenSource trackLoading = new();
    private int? nextOffset;
    private bool isLoadingTracks;
    private bool isApplyingStatus;
    private bool isRefreshing;
    private bool startedPlayback;
    private DateTimeOffset messageUntil;
    private DateTimeOffset ignorePositionUntil;
    private DateTimeOffset ignoreVolumeUntil;
    private PlayerStatus? status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsConnection))]
    public partial bool? IsConnected { get; set; }

    public bool NeedsConnection => IsConnected == false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial Playlist? SelectedPlaylist { get; set; }

    /// <summary>What to say instead of tracks, for example while loading.</summary>
    [ObservableProperty]
    public partial string? TrackListNote { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTrack))]
    public partial string? CurrentTrackUri { get; set; }

    public bool HasTrack => CurrentTrackUri is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTime))]
    public partial double PositionSeconds { get; set; }

    [ObservableProperty]
    public partial double DurationSeconds { get; set; } = 1;

    [ObservableProperty]
    public partial double Volume { get; set; } = 1;

    [ObservableProperty]
    public partial bool Shuffle { get; set; }

    [ObservableProperty]
    public partial RepeatMode Repeat { get; set; }

    /// <summary>Set by the window while the user drags the position slider.</summary>
    public bool IsSeeking { get; set; }

    public ObservableCollection<Playlist> Playlists { get; } = [];

    public ObservableCollection<Track> Tracks { get; } = [];

    public string DisplayTime => HasTrack ? TimeText.Format(TimeSpan.FromSeconds(PositionSeconds)) : "-:--";

    /// <summary>The line on the display. Problems replace the title for a moment, so nothing pops up.</summary>
    public string DisplayTitle => Message ?? status switch
    {
        null => "Player 2000",
        { Title: "" } => "Pick a track to play",
        { Artists: "" } => status.Title,
        _ => $"{status.Artists} - {status.Title}",
    };

    public string DisplayDuration => status is { Title: not "" } ? TimeText.Format(status.Duration) : "";

    public Task StartAsync() => TryAsync(async () =>
    {
        await RefreshStatusAsync();
        IsConnected = await account.IsConnectedAsync();
        if (IsConnected == true)
        {
            await LoadPlaylistsAsync();
        }
    });

    [RelayCommand(IncludeCancelCommand = true)]
    private Task Connect(CancellationToken cancel) => TryAsync(async () =>
    {
        ShowMessage("Finish the login in your browser", TimeSpan.FromMinutes(10));
        try
        {
            await account.ConnectAsync(cancel);
        }
        finally
        {
            Message = null;
        }

        IsConnected = true;
        await LoadPlaylistsAsync();
    });

    /// <summary>Brings the display up to date with the Spotify app. The window calls this on a timer.</summary>
    public async Task RefreshStatusAsync()
    {
        if (isRefreshing)
        {
            return;
        }

        isRefreshing = true;
        try
        {
            if (Message is not null && clock.GetUtcNow() >= messageUntil)
            {
                Message = null;
            }

            Apply(await player.GetStatusAsync());
        }
        catch (Exception e) when (e is DBusExceptionBase or PlayerException)
        {
            Apply(null);
        }
        finally
        {
            isRefreshing = false;
        }
    }

    public Task LoadMoreTracksAsync() => TryAsync(async () =>
    {
        if (SelectedPlaylist is not { } playlist || nextOffset is not { } offset || isLoadingTracks)
        {
            return;
        }

        var cancel = trackLoading.Token;
        isLoadingTracks = true;
        try
        {
            var page = await library.GetTracksAsync(playlist, offset, cancel);
            cancel.ThrowIfCancellationRequested();
            foreach (var track in page.Tracks)
            {
                Tracks.Add(track);
            }

            nextOffset = page.NextOffset;
            TrackListNote = Tracks.Count == 0 && nextOffset is null ? "No tracks here yet" : null;
        }
        catch (Exception) when (!cancel.IsCancellationRequested && Tracks.Count == 0)
        {
            TrackListNote = "Could not load this playlist. Click it to try again.";
            throw;
        }
        finally
        {
            // After a switch to another playlist the flag belongs to the newer load.
            if (cancel == trackLoading.Token)
            {
                isLoadingTracks = false;
            }
        }
    });

    [RelayCommand]
    public Task PlayTrack(Track? track) => TryAsync(async () =>
    {
        if (track is null || SelectedPlaylist is not { } playlist)
        {
            return;
        }

        if (status is null)
        {
            ShowMessage("Starting Spotify", TimeSpan.FromMinutes(1));
        }

        await player.PlayAsync(playlist, [.. Tracks], track);
        startedPlayback = true;
        Message = null;
        await RefreshStatusAsync();
    });

    [RelayCommand]
    private Task PlayPause() => IsPlaying ? Pause() : Play();

    [RelayCommand]
    private Task Play()
    {
        // With nothing loaded in Spotify, Play starts the open playlist.
        if (!HasTrack && Tracks.Count > 0)
        {
            return PlayTrack(Tracks[0]);
        }

        return ControlAsync(async () =>
        {
            await player.PlayAsync();
            startedPlayback = true;
        });
    }

    [RelayCommand]
    private Task Pause() => ControlAsync(player.PauseAsync);

    [RelayCommand]
    private Task Next() => ControlAsync(player.NextAsync);

    [RelayCommand]
    private Task Previous() => ControlAsync(player.PreviousAsync);

    [RelayCommand]
    private Task ToggleShuffle() => ControlAsync(() => player.SetShuffleAsync(!Shuffle));

    [RelayCommand]
    private Task CycleRepeat() => ControlAsync(() => player.SetRepeatAsync(Repeat switch
    {
        RepeatMode.Off => RepeatMode.All,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off,
    }));

    [RelayCommand]
    private void OpenInSpotify()
    {
        if (CurrentTrackUri is { } uri)
        {
            player.OpenInSpotify(uri);
        }
    }

    public Task SeekAsync(double seconds)
    {
        IsSeeking = false;
        if (CurrentTrackUri is not { } uri)
        {
            return Task.CompletedTask;
        }

        PositionSeconds = Math.Clamp(seconds, 0, DurationSeconds);
        ignorePositionUntil = clock.GetUtcNow() + SettleTime;
        return ControlAsync(() => player.SeekAsync(uri, TimeSpan.FromSeconds(PositionSeconds)));
    }

    /// <summary>Stops the music on exit, but only if this app started it.</summary>
    public async Task StopOnExitAsync()
    {
        if (startedPlayback && IsPlaying)
        {
            await TryAsync(player.PauseAsync);
        }
    }

    partial void OnVolumeChanged(double value)
    {
        if (!isApplyingStatus)
        {
            ignoreVolumeUntil = clock.GetUtcNow() + SettleTime;
            _ = TryAsync(() => player.SetVolumeAsync(value));
        }
    }

    partial void OnSelectedPlaylistChanged(Playlist? value)
    {
        trackLoading.Cancel();
        trackLoading = new CancellationTokenSource();
        isLoadingTracks = false;
        Tracks.Clear();
        nextOffset = value is null ? null : 0;
        TrackListNote = value is null ? null : "Loading";
        _ = LoadMoreTracksAsync();
    }

    private async Task LoadPlaylistsAsync()
    {
        var playlists = await library.GetPlaylistsAsync();
        Playlists.Clear();
        foreach (var playlist in playlists)
        {
            Playlists.Add(playlist);
        }

        SelectedPlaylist = Playlists.FirstOrDefault();
    }

    private Task ControlAsync(Func<Task> action) => TryAsync(async () =>
    {
        await action();
        await RefreshStatusAsync();
    });

    private void Apply(PlayerStatus? latest)
    {
        status = latest;
        isApplyingStatus = true;
        try
        {
            var now = clock.GetUtcNow();
            IsPlaying = latest?.IsPlaying ?? false;
            var isNewTrack = CurrentTrackUri != latest?.TrackUri;
            CurrentTrackUri = latest?.TrackUri;
            DurationSeconds = Math.Max(1, latest?.Duration.TotalSeconds ?? 1);
            if (!IsSeeking && (isNewTrack || now >= ignorePositionUntil))
            {
                PositionSeconds = latest?.Position.TotalSeconds ?? 0;
            }

            if (latest is not null)
            {
                Shuffle = latest.Shuffle;
                Repeat = latest.Repeat;
                if (now >= ignoreVolumeUntil)
                {
                    Volume = latest.Volume;
                }
            }

            OnPropertyChanged(nameof(DisplayTitle));
            OnPropertyChanged(nameof(DisplayTime));
            OnPropertyChanged(nameof(DisplayDuration));
        }
        finally
        {
            isApplyingStatus = false;
        }
    }

    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException e) when (e.InnerException is TimeoutException)
        {
            ShowMessage("Spotify did not answer in time", MessageTime);
        }
        catch (OperationCanceledException)
        {
        }
        catch (LoginExpiredException e)
        {
            IsConnected = false;
            ShowMessage(e.Message, MessageTime);
        }
        catch (PlayerException e)
        {
            ShowMessage(e.Message, MessageTime);
        }
        catch (HttpRequestException)
        {
            ShowMessage("No connection to Spotify", MessageTime);
        }
        catch (DBusExceptionBase)
        {
            ShowMessage("Cannot reach the Spotify app", MessageTime);
        }
    }

    private void ShowMessage(string text, TimeSpan duration)
    {
        Message = text;
        messageUntil = clock.GetUtcNow() + duration;
    }
}
