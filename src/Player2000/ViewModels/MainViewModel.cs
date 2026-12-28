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

    /// <summary>What the list on the right shows, or will show once its first page is here.</summary>
    /// <param name="Source">Null for search results that are not tracks.</param>
    private sealed record Listing(TrackSource? Source, SearchKind Kind, string SearchText);

    private Listing? listing;
    private TrackSource? shownSource;
    private TrackSource? lastPlaylist;
    private CancellationTokenSource loading = new();
    private Task currentLoad = Task.CompletedTask;
    private int? nextOffset;
    private CancellationTokenSource starting = new();
    private bool isLoading;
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
    public partial TrackSource? SelectedPlaylist { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching), nameof(ShowsKinds))]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial SearchKind SearchKind { get; set; }

    /// <summary>The album, artist or playlist opened from the search results.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsKinds))]
    public partial TrackSource? OpenedResult { get; set; }

    public bool IsSearching => SearchText.Trim().Length > 0;

    public bool ShowsKinds => IsSearching && OpenedResult is null;

    /// <summary>True when the list holds albums, artists or playlists instead of tracks.</summary>
    [ObservableProperty]
    public partial bool ShowsResults { get; set; }

    /// <summary>What to say instead of a list, for example while loading.</summary>
    [ObservableProperty]
    public partial string? ListNote { get; set; }

    [ObservableProperty]
    public partial bool CanRetry { get; set; }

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

    /// <summary>How long typing must pause before a search goes out.</summary>
    internal TimeSpan SearchDelay { get; init; } = TimeSpan.FromMilliseconds(350);

    public ObservableCollection<TrackSource> Playlists { get; } = [];

    public ObservableCollection<Track> Tracks { get; } = [];

    /// <summary>Found albums, artists or playlists.</summary>
    public ObservableCollection<TrackSource> Results { get; } = [];

    public IReadOnlyList<SearchKind> SearchKinds { get; } = Enum.GetValues<SearchKind>();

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

    /// <summary>Loads the next page. The window calls this when the end of the list comes near.</summary>
    public Task LoadMoreAsync() =>
        isLoading || nextOffset is null ? Task.CompletedTask : TryAsync(() => LoadPageAsync(loading.Token));

    [RelayCommand]
    private Task Retry()
    {
        Open(listing);
        return currentLoad;
    }

    [RelayCommand]
    public void OpenResult(TrackSource? result)
    {
        if (result is not null)
        {
            OpenedResult = result;
            Open(new Listing(result, SearchKind, ""));
        }
    }

    [RelayCommand]
    private void BackToResults()
    {
        OpenedResult = null;
        Open(SearchListing());
    }

    /// <summary>Enter in the search box: plays the first track, or opens the first result.</summary>
    public async Task UseFirstResultAsync()
    {
        // The search for the latest text may still be on its way; never act on older results.
        var load = currentLoad;
        await load;
        if (load != currentLoad || !IsSearching)
        {
            return;
        }

        if (ShowsResults)
        {
            OpenResult(Results.FirstOrDefault());
        }
        else
        {
            await PlayTrack(Tracks.FirstOrDefault());
        }
    }

    [RelayCommand]
    public Task PlayTrack(Track? track) => TryAsync(async () =>
    {
        if (track is null || shownSource is not { } source)
        {
            return;
        }

        if (status is null)
        {
            ShowMessage("Starting Spotify", TimeSpan.FromMinutes(1));
        }

        // The newest choice wins over one that is still starting.
        starting.Cancel();
        starting = new CancellationTokenSource();
        var cancel = starting.Token;
        startedPlayback = true;
        await player.PlayAsync(source, [.. Tracks], track, cancel);
        cancel.ThrowIfCancellationRequested();
        Message = null;
        await RefreshStatusAsync();
    });

    [RelayCommand]
    private Task PlayPause() => IsPlaying ? Pause() : Play();

    [RelayCommand]
    private Task Play()
    {
        // With nothing loaded in Spotify, Play starts the open list.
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

    partial void OnSelectedPlaylistChanged(TrackSource? value)
    {
        // Null only means that nothing is marked, as during a search.
        if (value is not null)
        {
            lastPlaylist = value;
            SearchText = "";
            Open(new Listing(value, SearchKind, ""));
        }
    }

    partial void OnSearchTextChanged(string oldValue, string newValue)
    {
        if (oldValue.Trim() == newValue.Trim())
        {
            return;
        }

        OpenedResult = null;
        if (IsSearching)
        {
            SelectedPlaylist = null;
            Open(SearchListing(), SearchDelay);
        }
        else
        {
            SelectedPlaylist ??= lastPlaylist;
        }
    }

    partial void OnSearchKindChanged(SearchKind value)
    {
        if (ShowsKinds)
        {
            Open(SearchListing());
        }
    }

    private Listing SearchListing()
    {
        var text = SearchText.Trim();
        return SearchKind == SearchKind.Tracks
            ? new Listing(new TrackSource(SourceKind.TrackSearch, text, text), SearchKind, text)
            : new Listing(null, SearchKind, text);
    }

    /// <param name="delay">
    /// Set while the user types: the old list then stays until the new one is here, so it does not flicker.
    /// </param>
    private void Open(Listing? next, TimeSpan? delay = null)
    {
        loading.Cancel();
        loading = new CancellationTokenSource();
        listing = next;
        nextOffset = next is null ? null : 0;
        if (delay is null)
        {
            ClearList(next is null ? null : "Loading");
        }

        if (next is not null)
        {
            isLoading = true;
            currentLoad = TryAsync(() => LoadFirstPageAsync(delay ?? TimeSpan.Zero, loading.Token));
        }
    }

    private async Task LoadFirstPageAsync(TimeSpan delay, CancellationToken cancel)
    {
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, cancel);
        }

        await LoadPageAsync(cancel);
    }

    private async Task LoadPageAsync(CancellationToken cancel)
    {
        if (listing is not { } wanted || nextOffset is not { } offset)
        {
            return;
        }

        isLoading = true;
        try
        {
            IReadOnlyList<Track> tracks = [];
            IReadOnlyList<TrackSource> results = [];
            int? next;
            if (wanted.Source is { } source)
            {
                (tracks, next) = await library.GetTracksAsync(source, offset, cancel);
            }
            else
            {
                (results, next) = await library.SearchAsync(wanted.Kind, wanted.SearchText, offset, cancel);
            }

            cancel.ThrowIfCancellationRequested();
            if (offset == 0)
            {
                ClearList(null);
                shownSource = wanted.Source;
                ShowsResults = wanted.Source is null;
            }

            foreach (var track in tracks)
            {
                Tracks.Add(track);
            }

            foreach (var result in results)
            {
                Results.Add(result);
            }

            nextOffset = next;
            if (Tracks.Count + Results.Count == 0 && next is null)
            {
                ListNote = wanted.SearchText.Length > 0 ? $"Nothing found for \"{wanted.SearchText}\"" : "No tracks here yet";
            }
        }
        catch (Exception) when (!cancel.IsCancellationRequested && offset == 0)
        {
            ClearList("Could not load this list");
            CanRetry = true;
            throw;
        }
        finally
        {
            // After a switch to another list the flag belongs to the newer load.
            if (cancel == loading.Token)
            {
                isLoading = false;
            }
        }
    }

    private void ClearList(string? note)
    {
        Tracks.Clear();
        Results.Clear();
        shownSource = null;
        ListNote = note;
        CanRetry = false;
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
