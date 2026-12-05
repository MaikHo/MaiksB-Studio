using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

/// <summary>Checks that the Avalonia window loads under the headless platform.</summary>
public sealed class WorkspaceWindowSmokeTests
{
    /// <summary>Checks automatic activation, deactivation, and state refresh through real headless windows.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WindowLoadsAndShowsEmptyWorkspace()
    {
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .UseReactiveUI()
            .SetupWithoutStarting();

        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var viewModel = window.ViewModel!;
        var activationCount = 0;
        var deactivationCount = 0;
        using var activated = viewModel.Activator.Activated.Subscribe(_ => activationCount++);
        using var deactivated = viewModel.Activator.Deactivated.Subscribe(_ => deactivationCount++);

        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(1, activationCount);
        Assert.Equal(0, deactivationCount);
        Assert.Equal("Maik’s B-Studio", window.Title);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", window.FindControl<TextBlock>("EmptyStateTitle")?.Text);

        window.FindControl<Button>("LanguageButton")!.Command!.Execute(null);
        Assert.Equal("No workspace is open yet", window.FindControl<TextBlock>("EmptyStateTitle")?.Text);
        Assert.Equal("Select Markdown folder", window.FindControl<Button>("ImportButton")?.Content is TextBlock pickerLabel ? pickerLabel.Text : null);
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(source);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "synthetic");
            await viewModel.ImportFolderAsync(source);
            Assert.Equal("Scan complete: 1 Markdown files.", window.FindControl<TextBlock>("ScanSummary")?.Text);
        }
        finally { Directory.Delete(source, recursive: true); }
        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(1, activationCount);
        Assert.Equal(1, deactivationCount);
        var copyAtDeactivation = viewModel.Copy;
        viewModel.Language = UiLanguage.Deutsch;
        Assert.Same(copyAtDeactivation, viewModel.Copy);

        var secondWindow = new MainWindow(viewModel);
        secondWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(2, activationCount);
        Assert.Equal(1, deactivationCount);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", secondWindow.FindControl<TextBlock>("EmptyStateTitle")?.Text);

        secondWindow.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(2, deactivationCount);
    }
}
