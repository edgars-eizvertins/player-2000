using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Player2000.Demo;
using Player2000.Playback;
using Player2000.Security;
using Player2000.Spotify;
using Player2000.ViewModels;
using Player2000.Views;
using Tmds.DBus.Protocol;

namespace Player2000;

public sealed class App : Application
{
    public const string DemoOption = "--demo";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var isDemo = desktop.Args?.Contains(DemoOption) == true;
            desktop.MainWindow = new MainWindow { DataContext = isDemo ? CreateDemo() : CreateSpotify() };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static MainViewModel CreateDemo()
    {
        var demo = new DemoSpotify(TimeProvider.System);
        return new MainViewModel(demo, demo, demo, TimeProvider.System);
    }

    private static MainViewModel CreateSpotify()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var account = new SpotifyAccount(http, new LibsecretTokenStore(), TimeProvider.System, OpenUri);
        var api = new SpotifyApi(http, account);
        var app = new MprisClient(DBusConnection.Session);
        return new MainViewModel(account, api, new SpotifyAppPlayer(app, api, OpenUri), TimeProvider.System);
    }

    /// <summary>Opens a web page in the browser, or a "spotify:" address in the Spotify app.</summary>
    private static void OpenUri(string uri)
    {
        using var process = Process.Start(new ProcessStartInfo("xdg-open", [uri]));
    }
}
