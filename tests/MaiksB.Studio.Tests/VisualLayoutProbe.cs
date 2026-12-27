using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.ReactiveUI;
using Avalonia.Skia;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.VisualTree;
using MaiksB.Studio.Localization;
using System.Reactive.Threading.Tasks;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
/// <summary>Opt-in real Skia frame captures of the actual desktop shell with synthetic sources.</summary>
public sealed class VisualLayoutProbe
{
    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("b-studio-layout-").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
    /// <summary>Run separately with Suite=Visual; uses real fonts, not the mock headless drawing interface.</summary>
    [Fact, Trait("Suite", "Visual")]
    public async Task CaptureActualShell()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(SkiaApplication));
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.True(await session.Dispatch(async () => { await CaptureShellAsync(); return true; }, timeout.Token));
        }
        finally { await Task.Run(session.Dispose); }
    }

    /// <summary>Separate test application, leaving the ordinary Headless suite unchanged.</summary>
    public sealed class SkiaApplication
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .With(new FontManagerOptions { DefaultFamilyName = "DejaVu Sans" })
            .AfterPlatformServicesSetup(_ => HeadlessTestApplication.EnsureControlledDispatcher())
            .UseReactiveUI();
    }

    private static async Task CaptureShellAsync()
    {
        using var services = DesktopServices.CreateProvider();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        using var second = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path,"Guide.md"), "# Getting started\n\n## Overview\n\nThis is synthetic documentation.\n\n- First item\n- Second item\n\n**A local knowledge workbench**");
        await File.WriteAllTextAsync(Path.Combine(second.Path,"Second.md"), "# Second repository\n\nSynthetic guide");
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        using var temporaryOutput = new TemporaryDirectory();
        var output = Environment.GetEnvironmentVariable("B_STUDIO_VISUAL_CAPTURE_DIR") ?? temporaryOutput.Path;
        Directory.CreateDirectory(output);
        window.Width = 1280; window.Height = 720;
        try
        {
            window.Show();
            Capture("empty-de-light");
            var welcome = window.FindControl<ScrollViewer>("WelcomePane")!;
            var tools = window.FindControl<Border>("WorkspaceTools")!;
            var previewToggle = window.FindControl<CheckBox>("PreviewMode")!;
            Assert.True(welcome.IsEffectivelyVisible);
            Assert.False(tools.IsEffectivelyVisible);
            var setup = window.FindControl<Button>("WelcomeSetupButton")!;
            Assert.True(setup.IsEffectivelyVisible);
            Assert.True(setup.Focus(NavigationMethod.Tab));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Dispatcher.UIThread.RunJobs();
            Assert.True(shell.Setup.IsOpen);
            Capture("setup-de-light");
            Assert.Equal(255, Assert.IsAssignableFrom<ISolidColorBrush>(window.FindControl<Border>("SetupDialog")!.Background).Color.A);
            await shell.Setup.FinishCommand.Execute().ToTask();
            previewToggle.IsChecked = true;
            Capture("preview-de-light");
            Assert.True(tools.IsEffectivelyVisible);
            Assert.False(welcome.IsEffectivelyVisible);
            Assert.Null(shell.Workspace.WorkspacePath);
            previewToggle.IsChecked = false;
            Capture("empty-de-restored");
            Assert.False(tools.IsEffectivelyVisible);
            shell.Workspace.Language = UiLanguage.English;
            shell.SelectedThemeIndex = 2;
            Capture("empty-en-dark");
            Assert.Equal("Notes", Assert.IsType<TextBlock>(window.FindControl<Button>("NotesToggle")!.Content).Text);
            shell.Workspace.Language = UiLanguage.Deutsch;
            shell.SelectedThemeIndex = 1;
            await shell.Workspace.OpenWorkspaceAsync(workspace.Path);
            await shell.Sources.ImportFolderAsync(source.Path);
            await shell.Sources.ImportFolderAsync(second.Path);
            shell.Sources.SelectedSource = shell.Sources.Sources.First();
            if (shell.Document.Browser is { } browser)
            {
                var until = DateTime.UtcNow.AddSeconds(5);
                while (browser.Candidates.Count == 0 && DateTime.UtcNow < until)
                    await Task.Delay(20);
                Assert.NotEmpty(browser.Candidates);
                await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(shell.Document);
                browser.SelectedCandidate = browser.Candidates.First();
                await browser.OpenDocumentCommand.Execute(browser.SelectedCandidate).ToTask();
            }
            Capture("workspace-de-light");
            Assert.True(tools.IsEffectivelyVisible);
            Assert.False(welcome.IsEffectivelyVisible);
            Assert.False(previewToggle.IsEffectivelyVisible);
            Assert.Equal(2, shell.Sources.Sources.Count);
            Assert.NotNull(shell.Document.SelectedDocument);
            shell.Search.SearchQuery = "synthetic";
            await shell.Search.SearchCommand.Execute().ToTask();
            var doc = window.FindControl<MaiksB.Studio.Views.DocumentView>("DocumentView")!;
            doc.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 1;
            Capture("search-de-light");
            doc.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 0;
            shell.Workspace.Language = UiLanguage.English;
            shell.SelectedThemeIndex = 2;
            foreach (var size in new[] { new Size(900,620), new Size(1920,1080), new Size(560,400) })
            {
                window.Width=size.Width;window.Height=size.Height;
                Capture("workspace-en-dark-"+size.Width);
            }
        }
        finally
        {
            window.ApproveClose(); window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            await shell.Sources.DisposeWatchersAsync();
        }
        void Capture(string name)
        {
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var size = new Size(window.Width,window.Height);
            window.Measure(size);window.Arrange(new Rect(size));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame");
            Assert.Equal(new PixelSize((int)size.Width,(int)size.Height), bitmap.PixelSize);
            bitmap.Save(Path.Combine(output,name+".png"));
        }
    }
}
