using Avalonia;
using ReactiveUI.Avalonia.Reactive;

namespace MaiksB.Studio;

/// <summary>Entry point for the desktop application.</summary>
internal static class Program
{
    /// <summary>Starts the native desktop lifetime.</summary>
    /// <param name="args">Command-line arguments passed to the application.</param>
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    /// <summary>Creates the platform-aware Avalonia application builder.</summary>
    /// <returns>An Avalonia builder configured for ReactiveUI and native desktop platforms.</returns>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().UseReactiveUI(_ => { }).LogToTrace();
}
