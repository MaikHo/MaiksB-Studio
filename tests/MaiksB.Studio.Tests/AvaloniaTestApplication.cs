using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using MaiksB.Studio;
using ReactiveUI.Avalonia.Reactive;

[assembly: AvaloniaTestApplication(typeof(MaiksB.Studio.Tests.AvaloniaTestApplication))]

namespace MaiksB.Studio.Tests;

/// <summary>Configures the Avalonia application and ReactiveUI integration used by each headless xUnit test.</summary>
public static class AvaloniaTestApplication
{
    /// <summary>Builds the application with Avalonia's xUnit-managed headless test host.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions())
        .UseReactiveUI(_ => { });
}
