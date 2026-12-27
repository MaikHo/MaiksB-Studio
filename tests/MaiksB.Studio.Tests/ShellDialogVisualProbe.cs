using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

/// <summary>Render the existing setup, backup, search and bookmarks using only a synthetic workspace.</summary>
[Collection("Avalonia headless")]
public sealed class ShellDialogVisualProbe
{
    [Fact, Trait("Suite", "Visual")]
    public async Task CaptureShellDialogs()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(VisualLayoutProbe.SkiaApplication));
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.True(await session.Dispatch(async () => { await CaptureAsync(); return true; }, timeout.Token));
        }
        finally { await Task.Run(session.Dispose); }
    }

    private static async Task CaptureAsync()
    {
        var root = Directory.CreateTempSubdirectory("b-studio-shell-dialogs-");
        var workspace = root.CreateSubdirectory("Example-Workspace");
        var source = root.CreateSubdirectory("Synthetic-Source");
        var relative = "A deliberately very long synthetic Markdown document with an accessible complete name.md";
        const string markdown = "# Example documentation\n\nSynthetic content.\n";
        var file = Path.Combine(source.FullName, relative);
        await File.WriteAllTextAsync(file, markdown);
        var output = Environment.GetEnvironmentVariable("B_STUDIO_VISUAL_CAPTURE_DIR") ?? root.CreateSubdirectory("Screenshots").FullName;
        Directory.CreateDirectory(output);
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        try
        {
            window.Width = 560; window.Height = 400;
            window.Show();
            shell.SelectedThemeIndex = 0;
            shell.Workspace.Language = UiLanguage.English;
            Capture(window, "system-empty-min");
            Assert.Equal(0, window.FindControl<ComboBox>("ThemeModeSelector")!.SelectedIndex);
            Press(window.FindControl<Button>("WelcomeSetupButton")!);
            Capture(window, "setup-system-min");
            Assert.True(shell.Setup.IsOpen);
            Press(window.FindControl<Button>("SetupCloseButton")!);
            Assert.True(shell.Setup.IsClosed);
            await shell.Workspace.OpenWorkspaceAsync(workspace.FullName);
            await shell.Sources.ImportFolderAsync(source.FullName);
            shell.Sources.SelectedSource = Assert.Single(shell.Sources.Sources);
            var browser = shell.Document.Browser!;
            await WaitFor(() => browser.Candidates.Count > 0);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(shell.Document);
            browser.SelectedCandidate = Assert.Single(browser.Candidates);
            await browser.OpenDocumentCommand.Execute(browser.SelectedCandidate).ToTask();
            Assert.NotNull(shell.Document.SelectedDocument);
            var original = shell.Document.SelectedDocument;
            shell.SelectedThemeIndex = 2;
            var search = window.FindControl<SearchView>("SearchInputView")!;
            search.FindControl<TextBox>("SearchBox")!.Text = "doesnotexist";
            Press(search.FindControl<Button>("SearchButton")!);
            await WaitFor(() => !shell.Operations.IsBusy && shell.Search.Status.Length > 0);
            var doc = window.FindControl<DocumentView>("DocumentView")!;
            Press(doc.FindControl<Button>("SearchResultsNavigationButton")!);
            Capture(window, "search-nohits-min");
            Assert.Equal(1, doc.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex);
            Assert.Same(original, shell.Document.SelectedDocument);
            Assert.Empty(shell.Search.Results);
            Assert.Equal(shell.Search.SearchPlaceholder, Avalonia.Automation.AutomationProperties.GetName(search.FindControl<TextBox>("SearchBox")!));
            Assert.False(doc.FindControl<Button>("OpenResultButton")!.IsEffectivelyVisible);
            search.FindControl<TextBox>("SearchBox")!.Text = "synthetic";
            Press(search.FindControl<Button>("SearchButton")!);
            await WaitFor(() => shell.Search.Results.Count == 1 && !shell.Operations.IsBusy);
            var results = doc.FindControl<SearchResultsView>("EmbeddedSearchResultsView")!;
            results.FindControl<ListBox>("SearchResultList")!.SelectedItem = Assert.Single(shell.Search.PresentedResults);
            var openResult = doc.FindControl<Button>("OpenResultButton")!;
            await WaitFor(() => openResult.IsEffectivelyVisible && openResult.IsEffectivelyEnabled);
            var resultList = results.FindControl<ListBox>("SearchResultList")!;
            resultList.BringIntoView();
            Capture(window,"search-long-hit-min");
            Assert.True(doc.FindControl<ScrollViewer>("DocumentNavigationScroll")!.Offset.Y > 0);
            openResult.BringIntoView();
            Capture(window,"search-open-hit-min");
            Press(openResult);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(shell.Document);
            Assert.Equal(relative, shell.Document.SelectedDocument?.RelativePath);
            // Compact explicit open returns to the document; make navigation visible for bookmark actions later.
            var navigation = doc.FindControl<ToggleButton>("NavigationToggle")!;
            if (navigation.IsChecked != true) Press(navigation);
            var workspaceView = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
            var backup = workspaceView.FindControl<Button>("WorkspaceBackupRestoreToggle")!;
            Press(backup);
            var save = workspaceView.FindControl<Button>("SaveWorkspaceSnapshotButton")!;
            await WaitFor(() => save.IsEffectivelyVisible && TopLevel.GetTopLevel(save) is not null);
            var popup = TopLevel.GetTopLevel(save)!;
            Capture(popup, "backup-popup-en-dark");
            Assert.True(save.IsEffectivelyVisible);
            Assert.True(workspaceView.FindControl<Button>("RestoreWorkspaceSnapshotButton")!.IsEffectivelyVisible);
            backup.Flyout?.Hide();
            Capture(window, "backup-closed-min");

            doc.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 2;
            var bookmark = doc.FindControl<BookmarkView>("BookmarkView")!;
            var saveBookmark = bookmark.FindControl<Button>("SaveBookmarkButton")!;
            await WaitFor(() => saveBookmark.IsEffectivelyVisible && saveBookmark.IsEffectivelyEnabled);
            saveBookmark.BringIntoView();
            Capture(window, "bookmark-save-min");
            Press(saveBookmark);
            await WaitFor(() => shell.Document.Bookmarks!.Items.Count == 1);
            bookmark.FindControl<ListBox>("BookmarkList")!.SelectedItem = Assert.Single(shell.Document.Bookmarks!.Items);
            var openBookmark = bookmark.FindControl<Button>("OpenBookmarkButton")!;
            openBookmark.BringIntoView();
            Capture(window,"bookmark-open-min");
            Assert.True(openBookmark.IsEffectivelyEnabled);
            window.Width = 1920; window.Height = 1080;
            shell.Workspace.Language = UiLanguage.Deutsch;
            shell.SelectedThemeIndex = 1;
            Capture(window, "bookmark-wide-de-light");
            Assert.Equal(relative, shell.Document.Bookmarks!.Items.Single().RelativePath);
            Assert.Equal(markdown, await File.ReadAllTextAsync(file));
        }
        finally
        {
            window.ApproveClose(); window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            await shell.Sources.DisposeWatchersAsync();
            Directory.Delete(root.FullName, true);
        }

        void Capture(TopLevel top, string name)
        {
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            if (top is Window win)
            {
                var size = new Size(win.Width, win.Height);
                win.Measure(size); win.Arrange(new Rect(size));
            }
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = top.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame");
            Assert.True(bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0);
            bitmap.Save(Path.Combine(output, name + ".png"));
        }

        void Press(Button button)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
            Assert.True(button.Focus(NavigationMethod.Tab));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task WaitFor(Func<bool> ready)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < limit) await Task.Delay(20);
        Assert.True(ready());
    }
}
