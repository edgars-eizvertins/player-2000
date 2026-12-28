using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Player2000.Demo;
using Player2000.Music;
using Player2000.ViewModels;
using Player2000.Views;

namespace Player2000.Tests;

/// <summary>Drives the real window without a screen. Each test also leaves a picture in artifacts/.</summary>
public class MainWindowTests
{
    private readonly ManualClock clock = new();

    [AvaloniaFact]
    public void First_run_offers_to_connect()
    {
        var (window, model) = Open(connected: false);

        Assert.True(model.NeedsConnection);
        SavePicture(window, "connect");
    }

    [AvaloniaFact]
    public void Enter_plays_the_selected_track_and_letters_control_it()
    {
        var (window, model) = Open();
        var list = window.FindControl<ListBox>("TrackList")!;
        list.SelectedIndex = 1;
        list.ContainerFromIndex(1)!.Focus();

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        clock.Advance(83);
        Refresh(model);
        Assert.True(model.IsPlaying);
        Assert.Equal(model.Tracks[1].Uri, model.CurrentTrackUri);
        SavePicture(window, "playing");

        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
        Assert.Equal(model.Tracks[2].Uri, model.CurrentTrackUri);

        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
        Assert.False(model.IsPlaying);
    }

    [AvaloniaFact]
    public void Clicking_the_position_slider_seeks()
    {
        var (window, model) = Open();
        _ = model.PlayTrack(model.Tracks[0]);
        Dispatcher.UIThread.RunJobs();
        var slider = window.FindControl<Slider>("PositionSlider")!;
        var middle = slider.TranslatePoint(new(slider.Bounds.Width / 2, slider.Bounds.Height / 2), window)!.Value;

        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
        clock.Advance(5);
        Refresh(model);

        Assert.False(model.IsSeeking);
        Assert.InRange(model.PositionSeconds, model.DurationSeconds * 0.45, model.DurationSeconds * 0.55 + 5);
    }

    [AvaloniaFact]
    public void Typing_in_the_search_box_never_controls_the_music()
    {
        var (window, model) = Open();
        _ = model.PlayTrack(model.Tracks[0]);
        window.FindControl<ListBox>("TrackList")!.ContainerFromIndex(0)!.Focus();
        window.KeyPressQwerty(PhysicalKey.J, RawInputModifiers.None);
        Assert.True(window.FindControl<TextBox>("SearchBox")!.IsFocused);

        // These keys are pause, next, shuffle and play/pause everywhere else.
        foreach (var key in new[] { PhysicalKey.C, PhysicalKey.B, PhysicalKey.S, PhysicalKey.Space })
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
        }

        Refresh(model);
        Assert.True(model.IsPlaying);
        Assert.False(model.Shuffle);
        Assert.Equal("demo:liked:0", model.CurrentTrackUri);
    }

    [AvaloniaFact]
    public void Search_fills_the_window_and_enter_plays_the_first_result()
    {
        var (window, model) = Open();
        window.FindControl<TextBox>("SearchBox")!.Focus();

        window.KeyTextInput("tram");
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.Tracks.Count > 10, "The window should load pages until the list is full");

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Refresh(model);
        Assert.Equal(model.Tracks[0].Uri, model.CurrentTrackUri);
        SavePicture(window, "search-tracks");

        model.SearchKind = SearchKind.Albums;
        model.SearchText = "e";
        Dispatcher.UIThread.RunJobs();
        SavePicture(window, "search-albums");

        model.OpenResult(model.Results[0]);
        Dispatcher.UIThread.RunJobs();
        SavePicture(window, "search-opened");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(model.IsSearching);
        Assert.Equal("Liked Songs", model.SelectedPlaylist?.Name);
    }

    private (MainWindow Window, MainViewModel Model) Open(bool connected = true)
    {
        var demo = new DemoSpotify(clock, connected);
        var model = new MainViewModel(demo, demo, demo, clock) { SearchDelay = TimeSpan.Zero };
        var window = new MainWindow { DataContext = model };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static void Refresh(MainViewModel model)
    {
        _ = model.RefreshStatusAsync();
        Dispatcher.UIThread.RunJobs();
    }

    private static void SavePicture(Window window, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts");
        Directory.CreateDirectory(folder);
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"{name}.png"), PngBitmapEncoderOptions.Default);
    }
}
