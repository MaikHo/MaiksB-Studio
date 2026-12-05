using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System.Reactive.Linq;

namespace MaiksB.Studio.Tests;

/// <summary>Checks that the Avalonia window loads under the headless platform.</summary>
public sealed class WorkspaceWindowSmokeTests
{
    /// <summary>Loads the real window and verifies its initial German workspace state.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void WindowLoadsAndShowsEmptyWorkspace()
    {
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .UseReactiveUI()
            .SetupWithoutStarting();

        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();

        window.Show();

        Assert.Equal("Maik’s B-Studio", window.Title);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", window.FindControl<TextBlock>("EmptyStateTitle")?.Text);

        window.ViewModel!.ToggleLanguage.Execute().Subscribe();
        Assert.Equal("No workspace is open yet", window.FindControl<TextBlock>("EmptyStateTitle")?.Text);
        window.Close();
    }
}
