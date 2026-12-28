using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Player2000.Music;
using Player2000.ViewModels;

namespace Player2000.Views;

public sealed partial class MainWindow : Window
{
    private const double LoadMoreDistance = 400;

    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool canClose;

    public MainWindow()
    {
        InitializeComponent();
        statusTimer.Tick += async (_, _) => await ViewModel.RefreshStatusAsync();

        TitleBar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };
        ResizeGrip.PointerPressed += (_, e) => BeginResizeDrag(WindowEdge.SouthEast, e);
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        CloseButton.Click += (_, _) => Close();
        ClearSearchButton.Click += (_, _) => ViewModel.SearchText = "";

        PositionSlider.AddHandler(PointerPressedEvent, (_, _) => ViewModel.IsSeeking = true, RoutingStrategies.Tunnel);
        PositionSlider.AddHandler(PointerReleasedEvent, (_, _) => CommitSeek(), RoutingStrategies.Bubble, true);
        PositionSlider.PointerCaptureLost += (_, _) => CommitSeek();
        PositionSlider.AddHandler(KeyDownEvent, (_, _) => ViewModel.IsSeeking = true, RoutingStrategies.Tunnel);
        PositionSlider.AddHandler(KeyUpEvent, (_, _) => CommitSeek(), RoutingStrategies.Bubble, true);

        TrackList.DoubleTapped += (_, e) =>
        {
            if ((e.Source as Control)?.DataContext is Track track)
            {
                ViewModel.PlayTrackCommand.Execute(track);
            }
        };
        ResultList.Tapped += (_, e) =>
        {
            if ((e.Source as Control)?.DataContext is TrackSource result)
            {
                ViewModel.OpenResult(result);
            }
        };
        TrackList.AddHandler(ScrollViewer.ScrollChangedEvent, OnListScrolled);
        ResultList.AddHandler(ScrollViewer.ScrollChangedEvent, OnListScrolled);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext!;

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        statusTimer.Start();
        await ViewModel.StartAsync();
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (canClose)
        {
            return;
        }

        // Closing waits for the pause to reach Spotify, but never for long.
        e.Cancel = true;
        canClose = true;
        statusTimer.Stop();
        await Task.WhenAny(ViewModel.StopOnExitAsync(), Task.Delay(TimeSpan.FromSeconds(1)));
        Close();
    }

    private void CommitSeek()
    {
        if (ViewModel.IsSeeking)
        {
            _ = ViewModel.SeekAsync(PositionSlider.Value);
        }
    }

    private void OnListScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.Source is ScrollViewer scroll
            && scroll.Offset.Y + scroll.Viewport.Height > scroll.Extent.Height - LoadMoreDistance)
        {
            _ = ViewModel.LoadMoreAsync();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.F, KeyModifiers: KeyModifiers.Control })
        {
            e.Handled = FocusSearch();
        }
        else if (e.KeyModifiers == KeyModifiers.None)
        {
            // While typing, letters and Space are text and must never control the music.
            e.Handled = SearchBox.IsKeyboardFocusWithin ? HandleSearchKey(e.Key) : HandlePlayerKey(e);
        }
    }

    private bool HandleSearchKey(Key key)
    {
        switch (key)
        {
            case Key.Enter:
                _ = ViewModel.UseFirstResultAsync();
                return true;
            case Key.Escape:
                ViewModel.SearchText = "";
                return FocusList(TrackList);
            case Key.Down:
                return FocusList(ViewModel.ShowsResults ? ResultList : TrackList);
            default:
                return false;
        }
    }

    /// <summary>The bottom-row keys people remember, plus J to jump to the search as in the old days.</summary>
    private bool HandlePlayerKey(KeyEventArgs e)
    {
        var command = e.PhysicalKey switch
        {
            PhysicalKey.Z => ViewModel.PreviousCommand,
            PhysicalKey.X => ViewModel.PlayCommand,
            PhysicalKey.C => ViewModel.PauseCommand,
            PhysicalKey.B => ViewModel.NextCommand,
            PhysicalKey.S => ViewModel.ToggleShuffleCommand,
            PhysicalKey.R => ViewModel.CycleRepeatCommand,
            PhysicalKey.Space when e.Source is not Button => ViewModel.PlayPauseCommand,
            _ => null,
        };
        if (command is not null)
        {
            command.Execute(null);
            return true;
        }

        switch (e.Key)
        {
            case Key.Enter when TrackList.IsKeyboardFocusWithin && TrackList.SelectedItem is Track track:
                ViewModel.PlayTrackCommand.Execute(track);
                return true;
            case Key.Enter when ResultList.IsKeyboardFocusWithin && ResultList.SelectedItem is TrackSource result:
                ViewModel.OpenResult(result);
                return true;
            case Key.Escape when ViewModel.OpenedResult is not null:
                ViewModel.BackToResultsCommand.Execute(null);
                return true;
            case Key.Escape when ViewModel.IsSearching:
                ViewModel.SearchText = "";
                return true;
            default:
                return e.PhysicalKey == PhysicalKey.J && FocusSearch();
        }
    }

    private bool FocusSearch()
    {
        SearchBox.SelectAll();
        return SearchBox.Focus();
    }

    private static bool FocusList(ListBox list)
    {
        if (list.ItemCount > 0)
        {
            list.SelectedIndex = Math.Max(0, list.SelectedIndex);
            list.ScrollIntoView(list.SelectedIndex);
            list.ContainerFromIndex(list.SelectedIndex)?.Focus();
        }

        return true;
    }
}
