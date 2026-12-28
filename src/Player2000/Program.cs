using Avalonia;

namespace Player2000;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsLinux() && !args.Contains(App.DemoOption))
        {
            Console.Error.WriteLine("Player 2000 plays on Linux only for now. Use --demo to look around.");
            return 1;
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .With(new X11PlatformOptions { WmClass = "player-2000" })
        .WithInterFont()
        .LogToTrace();
}
