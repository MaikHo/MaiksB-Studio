using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio;

/// <summary>Configures the application and connects the desktop lifetime to dependency injection.</summary>
public sealed partial class App : Application
{
    private readonly ServiceProvider _services;

    /// <summary>Creates the application and its root service provider.</summary>
    public App() => _services = DesktopServices.CreateProvider();

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _services.GetRequiredService<MainWindow>();
            desktop.Exit += (_, _) => _services.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
