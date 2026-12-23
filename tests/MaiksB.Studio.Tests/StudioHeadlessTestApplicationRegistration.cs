using Avalonia;
using Avalonia.Headless;
using Avalonia.ReactiveUI;

[assembly: AvaloniaTestApplication(typeof(MaiksB.Studio.Tests.StudioHeadlessTestApplication))]

namespace MaiksB.Studio.Tests;

public static class StudioHeadlessTestApplication
{
    /// <summary>Builds the production application with its real styles and ReactiveUI headless services.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<MaiksB.Studio.App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions())
        .UseReactiveUI();
}
