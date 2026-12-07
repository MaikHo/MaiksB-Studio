using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.Search;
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
}
