using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class SearchResultSourceContextHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CollidingSourceSuffixFallbackRemainsUniqueAndRendersTheSelectedOriginalHit()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var temporary = new TemporaryDirectory();
        var workspaceRoot = Path.Combine(temporary.Path, "workspace");
        Directory.CreateDirectory(workspaceRoot);

        var modules = WorkspaceViewModelFixture.Create();
        var (resultsView, window) = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var searchView = new SearchView { DataContext = modules.Search };
            var resultsView = new SearchResultsView { DataContext = modules.Search };
            var root = new StackPanel { Children = { searchView, resultsView } };
            var window = new Window { Content = root, Width = 900, Height = 620 };
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            return (resultsView, window);
        });
        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot);
        var workspaceId = modules.Workspace.Presentation.CaptureOwner().Session!.Id;
        var roots = new[]
        {
            Path.Combine(Path.GetPathRoot(temporary.Path)!, "prefix", "docs"),
            Path.Combine(workspaceRoot, "prefix", "docs"),
            Path.Combine(workspaceRoot, "prefix", "docs (1)"),
            Path.Combine(workspaceRoot, "other", "docs (1)"),
            Path.Combine(workspaceRoot, "prefix", "docs [1]")
        };
        var hits = roots.Select((_, index) => new SearchHit(workspaceId, $"projection-source-{index + 1}",
            "docs/note.md", $"revision-{index + 1}", $"snippet {index + 1}")).ToArray();
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            for (var index = 0; index < roots.Length; index++)
                modules.Workspace.Presentation.AddVisibleSource(new SourceGrant($"projection-source-{index + 1}", roots[index], true));
            foreach (var hit in hits) modules.Search.Results.Add(hit);
        });

        var list = resultsView.FindControl<ListBox>("SearchResultList")!;
        Assert.Same(modules.Search.PresentedResults, list.ItemsSource);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            window.UpdateLayout();
            list.UpdateLayout();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        });

        var rows = modules.Search.PresentedResults.ToArray();
        Assert.Equal(5, rows.Length);
        Assert.All(rows.Zip(hits), pair => Assert.Same(pair.Second, pair.First.Hit));
        Assert.Equal(5, rows.Select(row => row.SourceLabel).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(rows, row => row.SourceLabel == "Quelle: prefix/docs [1]");
        Assert.Contains(rows, row => row.SourceLabel == "Quelle: prefix/docs [2]");
        Assert.Contains(rows, row => row.SourceLabel == "Quelle: prefix/docs (1)");
        Assert.Contains(rows, row => row.SourceLabel == "Quelle: other/docs (1)");
        Assert.Contains(rows, row => row.SourceLabel == "Quelle: docs %5B1%5D");

        var renderedText = await Dispatcher.UIThread.InvokeAsync(() => RenderRowWithXamlTemplate(list, rows[0]));
        Assert.Contains(rows[0].SourceLabel, renderedText);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            modules.Workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        });
        Assert.All(rows, row => Assert.StartsWith("Source:", row.SourceLabel, StringComparison.Ordinal));
        renderedText = await Dispatcher.UIThread.InvokeAsync(() => RenderRowWithXamlTemplate(list, rows[0]));
        Assert.Contains(rows[0].SourceLabel, renderedText);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            modules.Workspace.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        });
        Assert.All(rows, row => Assert.StartsWith("Quelle:", row.SourceLabel, StringComparison.Ordinal));
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            list.SelectedItem = rows[2];
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        });
        Assert.Same(hits[2], modules.Search.SelectedHit);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var mainWindow = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
            mainWindow.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var documentView = mainWindow.FindControl<DocumentView>("DocumentView")!;
            Assert.Same(hits[2], documentView.FindControl<Button>("OpenResultButton")!.CommandParameter);
            mainWindow.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        });
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SamePathAndRootNamesRemainDistinctAcrossSearchOpenRevocationAndWorkspaceChange()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var temporary = new TemporaryDirectory();
        var workspaceRoot = Path.Combine(temporary.Path, "workspace");
        var firstRoot = Path.Combine(temporary.Path, "first", "docs");
        var secondRoot = Path.Combine(temporary.Path, "second", "docs");
        Directory.CreateDirectory(workspaceRoot);
        Directory.CreateDirectory(firstRoot);
        Directory.CreateDirectory(secondRoot);
        await File.WriteAllTextAsync(Path.Combine(firstRoot, "same.md"), "shared search phrase from first source");
        await File.WriteAllTextAsync(Path.Combine(secondRoot, "same.md"), "shared search phrase from second source");

        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot);
        await modules.SourceManager.ImportFolderAsync(firstRoot);
        await modules.SourceManager.ImportFolderAsync(secondRoot);

        var resultsView = window.FindControl<DocumentView>("DocumentView")!
            .FindControl<SearchResultsView>("EmbeddedSearchResultsView")!;
        var list = resultsView.FindControl<ListBox>("SearchResultList")!;
        Assert.Same(modules.Search.PresentedResults, list.ItemsSource);

        modules.Search.SearchQuery = "shared search phrase";
        await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var firstHit = Assert.Single(modules.Search.Results, hit => hit.SourceId == modules.SourceManager.Sources.Single(source => source.Root == firstRoot).SourceId);
        var secondHit = Assert.Single(modules.Search.Results, hit => hit.SourceId == modules.SourceManager.Sources.Single(source => source.Root == secondRoot).SourceId);
        Assert.Equal("same.md", firstHit.RelativePath);
        Assert.Equal(firstHit.RelativePath, secondHit.RelativePath);

        var firstRow = Assert.Single(modules.Search.PresentedResults, row => ReferenceEquals(row.Hit, firstHit));
        var secondRow = Assert.Single(modules.Search.PresentedResults, row => ReferenceEquals(row.Hit, secondHit));
        Assert.NotEqual(firstRow.SourceLabel, secondRow.SourceLabel);
        Assert.Contains("first/docs", firstRow.SourceLabel, StringComparison.Ordinal);
        Assert.Contains("second/docs", secondRow.SourceLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(temporary.Path, firstRow.SourceLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(temporary.Path, secondRow.SourceLabel, StringComparison.Ordinal);

        modules.Workspace.Language = UiLanguage.English;
        Assert.StartsWith("Source:", firstRow.SourceLabel, StringComparison.Ordinal);
        modules.Workspace.Language = UiLanguage.Deutsch;
        Assert.StartsWith("Quelle:", secondRow.SourceLabel, StringComparison.Ordinal);

        var openButton = window.FindControl<DocumentView>("DocumentView")!.FindControl<Button>("OpenResultButton")!;
        list.SelectedItem = firstRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(firstHit, modules.Search.SelectedHit);
        Assert.Same(firstHit, openButton.CommandParameter);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        await ExecuteOpenCommand(openButton, firstHit);
        Assert.Equal("shared search phrase from first source", modules.Document.SelectedDocument?.Content);

        list.SelectedItem = secondRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(secondHit, modules.Search.SelectedHit);
        Assert.Same(secondHit, openButton.CommandParameter);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        await ExecuteOpenCommand(openButton, secondHit);
        Assert.Equal("shared search phrase from second source", modules.Document.SelectedDocument?.Content);

        list.SelectedItem = firstRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(firstHit, modules.Search.SelectedHit);
        modules.SourceManager.SelectedSource = modules.SourceManager.Sources.Single(source => source.SourceId == firstHit.SourceId);
        await modules.SourceManager.RevokeSelectedSourceAsync();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.DoesNotContain(modules.Search.PresentedResults, row => row.Hit.SourceId == firstHit.SourceId);
        Assert.Null(modules.Search.SelectedHit);
        Assert.False(await modules.Document.OpenSelectedHitAsync(firstHit));
        Assert.DoesNotContain("shared search phrase from first source",
            modules.Document.SelectedDocument?.Content ?? string.Empty, StringComparison.Ordinal);

        var nextWorkspace = Path.Combine(temporary.Path, "next-workspace");
        Directory.CreateDirectory(nextWorkspace);
        await modules.Workspace.OpenWorkspaceAsync(nextWorkspace);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Empty(modules.Search.Results);
        Assert.Empty(modules.Search.PresentedResults);
        Assert.Null(modules.Search.SelectedHit);
        Assert.False(await modules.Document.OpenSelectedHitAsync(secondHit));
        Assert.DoesNotContain("shared search phrase from second source",
            modules.Document.SelectedDocument?.Content ?? string.Empty, StringComparison.Ordinal);

        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"maiksb-search-context-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task ExecuteOpenCommand(Button button, SearchHit hit)
    {
        var command = (ReactiveCommand<SearchHit, Unit>)button.Command!;
        await command.CanExecute.FirstAsync(canExecute => canExecute)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(hit, button.CommandParameter);
        Assert.True(button.Command!.CanExecute(hit));
        await command.Execute(hit).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static string?[] RenderRowWithXamlTemplate(ListBox list, SearchResultPresentation row)
    {
        var renderedRow = list.ItemTemplate!.Build(row)!;
        renderedRow.DataContext = row;
        renderedRow.Measure(new Size(900, 120));
        renderedRow.Arrange(new Rect(0, 0, 900, 120));
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(900, 120));
        bitmap.Render(renderedRow);
        return renderedRow.GetVisualDescendants().OfType<TextBlock>().Select(textBlock => textBlock.Text).ToArray();
    }

}
