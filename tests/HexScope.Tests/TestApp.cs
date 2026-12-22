using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(HexScope.Tests.TestApp))]

namespace HexScope.Tests;

/// <summary>Runs the real HexScope app without a screen, for the UI tests.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
