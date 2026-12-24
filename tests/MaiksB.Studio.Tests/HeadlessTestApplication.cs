using Avalonia;
using Avalonia.Headless;
using Avalonia.ReactiveUI;

[assembly: AvaloniaTestApplication(typeof(MaiksB.Studio.Tests.HeadlessTestApplication))]

namespace MaiksB.Studio.Tests;

/// <summary>Builds the actual application for each isolated Avalonia headless test.</summary>
public static class HeadlessTestApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions())
        .UseReactiveUI();
}
