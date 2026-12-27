using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
        using var sandbox = new TemporaryDirectory();
        var workspace = Directory.CreateDirectory(Path.Combine(sandbox.Path, "Example-Knowledge-Workbench"));
        var source = Directory.CreateDirectory(Path.Combine(sandbox.Path, "Avalonia-Examples"));
        var second = Directory.CreateDirectory(Path.Combine(sandbox.Path, "Synthetic-Documentation-with-a-Deliberately-Long-Source-Name"));
        await File.WriteAllTextAsync(Path.Combine(source.FullName,"Guide.md"),
            """
            # Avalonia: Getting started

            A small synthetic project guide for an offline knowledge workbench.

            ## Project structure

            - **Views** contain presentation and bindings.
            - **ViewModels** own presentation state.
            - **Application services** coordinate use cases.

            ## A minimal ViewModel

            ```csharp
            public sealed record Example(string Title);
            ```

            > This is a synthetic Markdown fixture, not a real project or user document.

            ## Next steps

            Open the explorer, select a document, and use the search filter to narrow the results.
            """);
        await File.WriteAllTextAsync(Path.Combine(second.FullName,"Second.md"), "# Second repository\n\nSynthetic guide");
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
            Assert.Equal(Color.Parse("#FAFBFD"), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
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
            Assert.Equal(Color.Parse("#191C22"), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
            Assert.Equal("Notes", Assert.IsType<TextBlock>(window.FindControl<Button>("NotesToggle")!.Content).Text);
            shell.Workspace.Language = UiLanguage.Deutsch;
            shell.SelectedThemeIndex = 1;
            await shell.Workspace.OpenWorkspaceAsync(workspace.FullName);
            await shell.Sources.ImportFolderAsync(source.FullName);
            await shell.Sources.ImportFolderAsync(second.FullName);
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
            var nav = doc.FindControl<Border>("NavigationPane")!;
            var documentPane = doc.FindControl<ScrollViewer>("DocumentPane")!;
            var navToggle = doc.FindControl<ToggleButton>("NavigationToggle")!;
            var sourceMode = doc.FindControl<ToggleButton>("SourceSectionToggle")!;
            var documentMode = doc.FindControl<ToggleButton>("DocumentSectionToggle")!;
            var sourceSection = doc.FindControl<ContentControl>("SourceSection")!;
            var documentSection = doc.FindControl<ScrollViewer>("DocumentNavigationScroll")!;
            var resultsButton = doc.FindControl<Button>("SearchResultsNavigationButton")!;
            var initialDocument = shell.Document.SelectedDocument;
            Assert.Equal(0, doc.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex);
            Assert.True(documentSection.IsEffectivelyVisible);
            Press(resultsButton);
            Capture("search-de-light");
            Assert.Equal(1, doc.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex);
            Assert.True(documentSection.IsEffectivelyVisible);
            Assert.False(sourceSection.IsEffectivelyVisible);
            Press(sourceMode);
            Capture("sources-de-light");
            Assert.True(sourceSection.IsEffectivelyVisible);
            Assert.False(documentSection.IsEffectivelyVisible);
            Assert.Same(initialDocument, shell.Document.SelectedDocument);
            Press(documentMode);
            doc.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 0;
            Capture("workspace-de-documents");
            var splitter = doc.FindControl<GridSplitter>("NavigationSplitter")!;
            var oldWidth = nav.Bounds.Width;
            Assert.True(splitter.Focus(NavigationMethod.Tab));
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, "");
            window.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, "");
            Capture("workspace-de-resized");
            var adjustedWidth = nav.Bounds.Width;
            Assert.True(Math.Abs(adjustedWidth - oldWidth) > 0.5);
            Press(navToggle);
            Capture("workspace-de-collapsed");
            Assert.True(documentPane.IsEffectivelyVisible);
            Assert.False(nav.IsEffectivelyVisible);
            Assert.Same(initialDocument, shell.Document.SelectedDocument);
            Press(navToggle);
            Capture("workspace-de-reopened");
            Assert.InRange(nav.Bounds.Width, adjustedWidth - 1, adjustedWidth + 1);
            shell.Workspace.Language = UiLanguage.English;
            shell.SelectedThemeIndex=2;
            foreach (var size in new[] { new Size(900,620), new Size(1920,1080), new Size(560,400) })
            {
                window.Width=size.Width;window.Height=size.Height;
                Capture("workspace-en-dark-"+size.Width);
                Assert.True(documentPane.IsEffectivelyVisible);
            }
            Assert.False(nav.IsEffectivelyVisible);
            Press(navToggle);
            Capture("minimum-en-navigation-documents");
            Assert.True(nav.IsEffectivelyVisible);
            Assert.False(documentPane.IsEffectivelyVisible);
            Press(sourceMode);
            Capture("minimum-en-navigation-sources");
            Assert.True(sourceSection.IsEffectivelyVisible);
            Assert.False(documentSection.IsEffectivelyVisible);
            var sourceManager = window.FindControl<MaiksB.Studio.Views.SourceManagerView>("SourceManagerView")!;
            var sourceList = sourceManager.FindControl<ListBox>("SourceListBox")!;
            var sourceScroller = sourceManager.FindControl<ScrollViewer>("SourceManagerScrollViewer")!;
            sourceList.BringIntoView();
            Capture("minimum-en-sources-list");
            Assert.True(sourceScroller.Offset.Y > 0);
            Assert.Equal(2, sourceList.ItemCount);
            Press(navToggle);
            Capture("minimum-en-document");

            Assert.True(documentPane.IsEffectivelyVisible);
            Assert.Same(initialDocument, shell.Document.SelectedDocument);
            var wheelPoint = documentPane.TranslatePoint(
                new Point(documentPane.Bounds.Width / 2, documentPane.Bounds.Height / 2), window);
            Assert.NotNull(wheelPoint);
            for (var index = 0; index < 4; index++)
            {
                window.MouseWheel(wheelPoint!.Value, new Vector(0, -8), RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            Capture("minimum-en-document-bottom");
            Assert.True(documentPane.Offset.Y > 0);
            documentPane.Offset = default;
            window.Width = 900;
            window.Height = 620;
            window.FocusManager?.ClearFocus();
            Capture("dpi-base-900");
            foreach (var scale in new[] { 1.25, 1.5, 2.0 })
            {
                var physical = new PixelSize((int)Math.Ceiling(window.Width * scale), (int)Math.Ceiling(window.Height * scale));
                using var raster = new RenderTargetBitmap(physical, new Vector(96 * scale, 96 * scale));
                raster.Render(window);
                Assert.Equal(physical, raster.PixelSize);
                raster.Save(Path.Combine(output, $"raster-{scale * 100:0}.png"));
            }
            window.Width = 560; window.Height = 400;
            Capture("minimum-en-document-return");
            Press(navToggle);
            Assert.True(nav.IsEffectivelyVisible);
            var before = shell.Document.SelectedDocument!;
            shell.Document.SelectedDocument = before with { Content = before.Content + "\nSynthetic projection update." };
            Dispatcher.UIThread.RunJobs();
            Assert.True(nav.IsEffectivelyVisible);
            Assert.False(documentPane.IsEffectivelyVisible);
        }
        finally
        {
            window.ApproveClose(); window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            await shell.Sources.DisposeWatchersAsync();
        }
        void Press(Button button)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsEffectivelyVisible);
            Assert.True(button.Focus(NavigationMethod.Tab));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Dispatcher.UIThread.RunJobs();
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
