using Avalonia;
using Avalonia.Headless;
using Player2000.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Player2000.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();
}
