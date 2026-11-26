using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(NetPreflight.Tests.TestAppBuilder))]

namespace NetPreflight.Tests;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<NetPreflight.App.App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
