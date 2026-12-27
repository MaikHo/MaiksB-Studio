using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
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
using System.Collections.Specialized;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class SearchResultSourceContextHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task WatcherMarksFtsSnapshotWhenDisplayedRevisionIsNoLongerConfirmed()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspace = Directory.CreateDirectory(Path.Combine(root.Path, "workspace")).FullName;
        var source = Directory.CreateDirectory(Path.Combine(root.Path, "source")).FullName;
        var path = Path.Combine(source, "old.md");
        await File.WriteAllTextAsync(path, "olduniqueftsmarker");
        await File.WriteAllTextAsync(Path.Combine(source, "other.md"), "olduniqueftsmarker");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            await modules.SourceManager.ImportFolderAsync(source);
            var grant = Assert.Single(modules.SourceManager.Sources);
            await SearchWorkspaceAsync(modules.Search, "olduniqueftsmarker");
            Assert.Equal(2, modules.Search.Results.Count);
            var original = modules.Search.Results.Single(hit => hit.RelativePath == "old.md");
            var untouched = modules.Search.Results.Single(hit => hit.RelativePath == "other.md");
            // Anchor an explicitly opened document, not the source-manager's automatically
            // refreshed scan preview. A rejected stale hit must leave this identity intact.
            modules.Search.SelectedHit = untouched;
            Assert.True(await modules.Document.OpenSelectedHitAsync(untouched));
            var explicitlyOpened = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            Assert.Equal("other.md", explicitlyOpened.RelativePath);
            Assert.Equal("olduniqueftsmarker", explicitlyOpened.Content);
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var watcher = Assert.IsType<MaiksB.Studio.Infrastructure.Sources.MarkdownSourceReconciler>(
                owner.Resources!.GetReconciler(grant.SourceId));
            await File.WriteAllTextAsync(path, "newuniqueftsmarker");
            watcher.SignalForReconciliation();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!modules.Search.SearchSnapshotNotice.Contains("Erneut suchen", StringComparison.Ordinal))
                await Task.Delay(10, timeout.Token);
            Dispatcher.UIThread.RunJobs();
            var notice = window.FindControl<SearchView>("SearchInputView")!.FindControl<TextBlock>("SearchSnapshotNotice")!;
            Assert.True(notice.IsEffectivelyVisible);
            Assert.Contains("Erneut suchen", notice.Text);
            modules.Workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Search again", notice.Text);
            // The old historical hit is not replaced with the newer revision; unaffected rows remain.
            Assert.Contains(original, modules.Search.Results);
            Assert.Contains(untouched, modules.Search.Results);
            modules.Search.SelectedHit = original;
            Assert.False(await modules.Document.OpenSelectedHitAsync(original));
            Assert.Same(explicitlyOpened, modules.Document.SelectedDocument);
            Assert.Equal("olduniqueftsmarker", modules.Document.SelectedDocument.Content);
            await SearchWorkspaceAsync(modules.Search, "newuniqueftsmarker");
            var refreshed = Assert.Single(modules.Search.Results);
            Assert.Equal("old.md", refreshed.RelativePath);
            Assert.NotEqual(original.Revision, refreshed.Revision);
            Assert.StartsWith("Snapshot of the last search", modules.Search.SearchSnapshotNotice);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }


    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task SnapshotObservationRejectsOldOwnerAndGrantAndNeverRequestsCatchUp()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspace = Directory.CreateDirectory(Path.Combine(root.Path, "workspace")).FullName;
        var source = Directory.CreateDirectory(Path.Combine(root.Path, "source")).FullName;
        const string text = "snapshotmarker";
        await File.WriteAllTextAsync(Path.Combine(source, "a.md"), text);
        var notifier = new SnapshotNotifications();
        var factory = new MaiksB.Studio.Infrastructure.Sources.WorkspaceResourcesFactory(
            new MaiksB.Studio.Infrastructure.Sources.MarkdownSourceScanner(), (_, _, _) => notifier);
        var modules = WorkspaceViewModelFixture.Create(resourcesFactory: factory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            await modules.SourceManager.ImportFolderAsync(source);
            var grant = Assert.Single(modules.SourceManager.Sources);
            var owner = modules.Workspace.Presentation.CaptureOwner();
            await SearchWorkspaceAsync(modules.Search, text);
            var original = Assert.Single(modules.Search.Results);
            var baseline = modules.Search.SearchSnapshotNotice;
            var oldObserver = notifier.CaptureObservers();
            Assert.NotNull(oldObserver);
            MarkdownScanResult Scan(string content, SourceGrant? observed = null) =>
                new(ScanStatus.Complete, [new("a.md", content), new("other.md", "unrelated")], SourcePath: grant.Root)
                    { WorkspaceId = owner.Session!.Id, Grant = observed ?? grant };
            void Publish(Action<MaiksB.Studio.Core.Workspaces.BackgroundReconciliationNotice> observer,
                long generation, MarkdownScanResult scan)
            {
                observer(new(generation, new(SourceReconciliationDisposition.Indexed, scan)));
                Dispatcher.UIThread.RunJobs();
            }

            Publish(oldObserver!, 2, Scan(text));
            Publish(oldObserver!, 1, Scan("changed")); // strictly older result ignored
            Publish(oldObserver!, 2, Scan("changed", grant with { Generation = grant.Generation + 1 }));
            Assert.Equal(baseline, modules.Search.SearchSnapshotNotice);
            Publish(oldObserver!, 2, Scan("changed")); // same generation, distinct result
            Assert.Contains("Erneut suchen", modules.Search.SearchSnapshotNotice);
            Assert.Same(original, Assert.Single(modules.Search.Results));

            await SearchWorkspaceAsync(modules.Search, text);
            Publish(oldObserver!, 3, Scan("changed"));
            Assert.Equal(baseline, modules.Search.SearchSnapshotNotice);
            var currentObserver = notifier.CaptureObservers();
            Assert.NotNull(currentObserver);
            var currentEpoch = modules.Workspace.Presentation.SourceEpoch(grant.SourceId);
            DesktopServices.ApplySourceScan(new SourceScanPresentation(Scan("changed"), grant.SourceId,
                owner.Session, owner.WorkspaceEpoch, currentEpoch + 1, null, CancellationToken.None), modules.Search, modules.Document);
            Assert.Equal(baseline, modules.Search.SearchSnapshotNotice);
            DesktopServices.ApplySourceScan(new SourceScanPresentation(Scan("changed"), grant.SourceId,
                owner.Session, owner.WorkspaceEpoch, currentEpoch, null, CancellationToken.None), modules.Search, modules.Document);
            Assert.Contains("Erneut suchen", modules.Search.SearchSnapshotNotice);

            await SearchWorkspaceAsync(modules.Search, text);
            var activeObserver = notifier.CaptureObservers();
            Assert.NotNull(activeObserver);
            activeObserver!(new(4, new(SourceReconciliationDisposition.IndexFailed)));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("nicht bestätigt", modules.Search.SearchSnapshotNotice);
            Assert.Equal(0, notifier.CatchUps);
            await modules.Workspace.OpenWorkspaceAsync(Directory.CreateDirectory(Path.Combine(root.Path, "workspace2")).FullName);
            Dispatcher.UIThread.RunJobs();
            activeObserver(new(5, new(SourceReconciliationDisposition.IndexFailed)));
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(modules.Search.Results);
            Assert.Empty(modules.Search.SearchSnapshotNotice);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private sealed class SnapshotNotifications : MaiksB.Studio.Core.Workspaces.ISourceReconciler,
        MaiksB.Studio.Core.Workspaces.ISourceReconciliationNotifications
    {
        public event Action<MaiksB.Studio.Core.Workspaces.BackgroundReconciliationNotice>? BackgroundReconciled;
        public Action<MaiksB.Studio.Core.Workspaces.BackgroundReconciliationNotice>? CaptureObservers() => BackgroundReconciled;
        public int CatchUps { get; private set; }
        public long? RequestCatchUp() { CatchUps++; return 1; }
        public void Activate() { }
        public Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourceReconciliationResult(SourceReconciliationDisposition.IndexFailed));
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SearchSourceFilterBindsCurrentChoicesAndLocalizesItsMode()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var temporary = new TemporaryDirectory();
        var workspaceRoot = Path.Combine(temporary.Path, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var modules = WorkspaceViewModelFixture.Create();
        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot);
        var window = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var view = new SearchView { DataContext = modules.Search };
            var window = new Window { Content = view, Width = 640, Height = 300 };
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            return window;
        });
        Window? choicesWindow = null;
        try
        {
            var first = new SourceGrant("filter-source-a", Path.Combine(workspaceRoot, "a", "docs"), true);
            var second = new SourceGrant("filter-source-b", Path.Combine(workspaceRoot, "b", "docs"), true);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                modules.Workspace.Presentation.AddVisibleSource(first);
                modules.Workspace.Presentation.AddVisibleSource(second);
            });
            var searchView = Assert.IsType<SearchView>(window.Content);
            var filterButton = searchView.FindControl<Button>("SearchFilters")!;
            var flyout = Assert.IsType<Flyout>(filterButton.Flyout);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                flyout.ShowAt(filterButton);
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
                Assert.True(flyout.IsOpen);
            });
            var filter = searchView.FindControl<CheckBox>("AllGrantedSources")!;
            var choices = searchView.FindControl<ItemsControl>("SourceFilterOptions")!;
            var sourceScrollViewer = Assert.IsType<ScrollViewer>(flyout.Content);
            var sourceOptionsPanel = Assert.IsType<StackPanel>(sourceScrollViewer.Content);
            choicesWindow = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                sourceOptionsPanel.Children.Remove(choices);
                choices.DataContext = modules.Search;
                choices.Height = 72;
                choices.Template = new FuncControlTemplate<ItemsControl>((_, _) => new ItemsPresenter());
                var host = new Window { Content = choices, Width = 640, Height = 100 };
                host.Show();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
                return host;
            });
            var realizedChoicesWindow = choicesWindow;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                realizedChoicesWindow.Measure(new Size(640, 100));
                realizedChoicesWindow.Arrange(new Rect(0, 0, 640, 100));
                choices.Measure(new Size(640, 72));
                choices.Arrange(new Rect(0, 0, 640, 72));
                Dispatcher.UIThread.RunJobs();
            });

            Assert.Same(modules.Search.SourceOptions, choices.ItemsSource);
            Assert.Equal(2, modules.Search.SourceOptions.Count);
            Assert.Equal("Alle freigegebenen Quellen", filter.Content);
            Assert.Equal("Quelle: a/docs", modules.Search.SourceOptions[0].Label);
            var sourceChoices = await Dispatcher.UIThread.InvokeAsync(() => Enumerable.Range(0, choices.ItemCount)
                .Select(index =>
                {
                    var container = choices.ContainerFromIndex(index);
                    return Assert.IsAssignableFrom<ContentPresenter>(container);
                })
                .Select(container => Assert.IsType<CheckBox>(container.Child))
                .ToArray());
            Assert.Equal(2, sourceChoices.Length);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                filter.IsChecked = false;
                sourceChoices[1].IsChecked = true;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            });
            Assert.False(modules.Search.IsAllSources);
            Assert.False(modules.Search.SourceOptions[0].IsSelected);
            Assert.True(modules.Search.SourceOptions[1].IsSelected);
            Assert.True(sourceChoices[1].IsChecked);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                modules.Workspace.Language = UiLanguage.English;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            });
            Assert.Equal("All granted sources", filter.Content);
            Assert.Equal("Source: b/docs", modules.Search.SourceOptions[1].Label);

        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (choicesWindow?.IsVisible == true) choicesWindow.Close();
                if (window.IsVisible) window.Close();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            });
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ActivationRefreshesSourceLabelsAfterUnobservedSourceChanges()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var temporary = new TemporaryDirectory();
        var workspaceRoot = Path.Combine(temporary.Path, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var modules = WorkspaceViewModelFixture.Create();
        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot);
        var workspaceId = modules.Workspace.Presentation.CaptureOwner().Session!.Id;
        var firstRoot = Path.Combine(workspaceRoot, "first", "docs");
        var secondRoot = Path.Combine(workspaceRoot, "second", "docs");

        modules.Workspace.Presentation.AddVisibleSource(new SourceGrant("preactivation-first", firstRoot, true));
        var hit = new SearchHit(workspaceId, "preactivation-first", "same.md", "revision-a", "synthetic excerpt");
        modules.Search.Results.Add(hit);
        var row = Assert.Single(modules.Search.PresentedResults);
        Assert.Empty(row.SourceLabel);

        // Source changes while inactive do not refresh row state until the view is activated.
        modules.Workspace.Presentation.AddVisibleSource(new SourceGrant("preactivation-second", secondRoot, true));
        Assert.Empty(row.SourceLabel);

        var window = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var searchView = new SearchView { DataContext = modules.Search };
            var window = new Window { Content = searchView, Width = 900, Height = 400 };
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            return window;
        });
        await Dispatcher.UIThread.InvokeAsync(() => Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded));
        Assert.Same(hit, row.Hit);
        Assert.Equal("Quelle: first/docs", row.SourceLabel);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        });
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ReturningToWorkspaceRebuildsSourceLabelsWithoutReimportingItsSources()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var temporary = new TemporaryDirectory();
        var workspaceA = Path.Combine(temporary.Path, "workspace-a");
        var workspaceB = Path.Combine(temporary.Path, "workspace-b");
        var sourceA1 = Path.Combine(temporary.Path, "first", "docs");
        var sourceA2 = Path.Combine(temporary.Path, "second", "docs");
        var sourceB = Path.Combine(temporary.Path, "third", "docs");
        foreach (var path in new[] { workspaceA, workspaceB, sourceA1, sourceA2, sourceB }) Directory.CreateDirectory(path);
        await File.WriteAllTextAsync(Path.Combine(sourceA1, "same.md"), "shared workspace a phrase");
        await File.WriteAllTextAsync(Path.Combine(sourceA2, "same.md"), "shared workspace a phrase");
        await File.WriteAllTextAsync(Path.Combine(sourceB, "same.md"), "workspace b phrase");

        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(workspaceA);
        await modules.SourceManager.ImportFolderAsync(sourceA1);
        await modules.SourceManager.ImportFolderAsync(sourceA2);
        var aSourceIds = modules.SourceManager.Sources.Select(source => source.SourceId).Order(StringComparer.Ordinal).ToArray();

        await SearchWorkspaceAsync(modules.Search, "shared workspace a phrase");
        var aRows = modules.Search.PresentedResults.ToArray();
        Assert.Equal(2, aRows.Length);
        Assert.All(aRows, row => Assert.NotEmpty(row.SourceLabel));
        Assert.Equal(2, aRows.Select(row => row.SourceLabel).Distinct(StringComparer.Ordinal).Count());
        Assert.All(aRows, row => Assert.Equal("same.md", row.RelativePath));
        Assert.All(aRows.Zip(modules.Search.Results), pair => Assert.Same(pair.Second, pair.First.Hit));

        // Change A -> B, add B's source once, and verify that B's visible grant drives its label.
        await modules.Workspace.OpenWorkspaceAsync(workspaceB);
        await modules.SourceManager.ImportFolderAsync(sourceB);
        await SearchWorkspaceAsync(modules.Search, "workspace b phrase");
        var bRow = Assert.Single(modules.Search.PresentedResults);
        Assert.NotEmpty(bRow.SourceLabel);
        Assert.Equal("Quelle: docs", bRow.SourceLabel);

        // Return to the persisted A grant list without importing either source again.
        await modules.Workspace.OpenWorkspaceAsync(workspaceA);
        Assert.Equal(aSourceIds, modules.SourceManager.Sources.Select(source => source.SourceId).Order(StringComparer.Ordinal));
        await SearchWorkspaceAsync(modules.Search, "shared workspace a phrase");
        var returnedRows = modules.Search.PresentedResults.ToArray();
        Assert.Equal(2, returnedRows.Length);
        Assert.All(returnedRows, row => Assert.NotEmpty(row.SourceLabel));
        Assert.Equal(2, returnedRows.Select(row => row.SourceLabel).Distinct(StringComparer.Ordinal).Count());
        Assert.All(returnedRows, row => Assert.Equal("same.md", row.RelativePath));
        Assert.All(returnedRows.Zip(modules.Search.Results), pair => Assert.Same(pair.Second, pair.First.Hit));

        var list = window.FindControl<DocumentView>("DocumentView")!
            .FindControl<SearchResultsView>("EmbeddedSearchResultsView")!
            .FindControl<ListBox>("SearchResultList")!;
        var renderedText = await Dispatcher.UIThread.InvokeAsync(() => RenderRowWithXamlTemplate(list, returnedRows[0]));
        Assert.Contains(returnedRows[0].SourceLabel, renderedText);
        Assert.DoesNotContain(temporary.Path, string.Join(" ", returnedRows.Select(row => row.SourceLabel)), StringComparison.Ordinal);

        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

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

        modules.Search.IsAllSources = false;
        modules.Search.SourceOptions.Single(option => option.SourceId == secondHit.SourceId).IsSelected = true;
        Assert.Empty(modules.Search.Results);
        modules.Search.SearchQuery = "shared search phrase";
        await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        var filteredHit = Assert.Single(modules.Search.Results);
        Assert.Equal(secondHit.SourceId, filteredHit.SourceId);
        var filteredRow = Assert.Single(modules.Search.PresentedResults);
        Assert.Same(filteredHit, filteredRow.Hit);
        list.SelectedItem = filteredRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(filteredHit, modules.Search.SelectedHit);
        Assert.Same(filteredHit, openButton.CommandParameter);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        await ExecuteOpenCommand(openButton, filteredHit);
        Assert.Equal("shared search phrase from second source", modules.Document.SelectedDocument?.Content);
        Assert.False(await modules.Document.OpenSelectedHitAsync(firstHit));
        Assert.Equal("shared search phrase from second source", modules.Document.SelectedDocument?.Content);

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

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SearchOpenedDocumentBookmarkSurvivesWorkspaceSessionAndCanBeReopenedAndRemoved()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var temporary = new TemporaryDirectory();
        var workspaceRoot = Path.Combine(temporary.Path, "workspace");
        var sourceRoot = Path.Combine(temporary.Path, "source");
        Directory.CreateDirectory(workspaceRoot);
        Directory.CreateDirectory(sourceRoot);
        const string content = "synthetic saved bookmark from search";
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "guide.md"), content);

        var listingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseListing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var listCalls = 0;
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        sessionFactory.ListBookmarks = async (session, id, token) =>
        {
            if (Interlocked.Increment(ref listCalls) == 1)
            {
                listingStarted.TrySetResult();
                await releaseListing.Task.WaitAsync(token);
            }
            return await session.ListBookmarksAsync(id, token);
        };
        var modules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(workspaceRoot);
            await modules.SourceManager.ImportFolderAsync(sourceRoot);
            modules.Search.SearchQuery = "saved bookmark search";
            await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var tabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            var resultView = documentView.FindControl<SearchResultsView>("EmbeddedSearchResultsView")!;
            var results = resultView.FindControl<ListBox>("SearchResultList")!;
            var row = Assert.Single(modules.Search.PresentedResults);
            results.SelectedItem = row;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var openResultButton = documentView.FindControl<Button>("OpenResultButton")!;
            Assert.Same(row.Hit, openResultButton.CommandParameter);
            await ExecuteOpenCommand(openResultButton, row.Hit);
            Assert.Equal(content, modules.Document.SelectedDocument?.Content);
            Assert.True(modules.Bookmarks.CanSave);

            var refreshStarted = modules.Bookmarks.RefreshCommand.IsExecuting
                .FirstAsync(isExecuting => isExecuting).ToTask();
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var bookmarkView = documentView.FindControl<BookmarkView>("BookmarkView")!;
            var saveButton = bookmarkView.FindControl<Button>("SaveBookmarkButton")!;
            Assert.Same(modules.Bookmarks.SaveCommand, saveButton.Command);
            await refreshStarted.WaitAsync(TimeSpan.FromSeconds(5));
            await listingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(modules.Workspace.Operations.IsBusy);
            Assert.False(saveButton.Command!.CanExecute(saveButton.CommandParameter));
            Assert.False(saveButton.IsEffectivelyEnabled);
            Assert.Empty(modules.Bookmarks.Items);

            var saveReady = modules.Bookmarks.SaveCommand.CanExecute.FirstAsync(canExecute => canExecute).ToTask();
            var saveButtonReady = saveButton.WhenAnyValue(button => button.IsEffectivelyEnabled)
                .FirstAsync(isEnabled => isEnabled).ToTask();
            releaseListing.TrySetResult();
            await saveReady.WaitAsync(TimeSpan.FromSeconds(5));
            await saveButtonReady.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(saveButton.Command.CanExecute(saveButton.CommandParameter));
            await ((ReactiveCommand<Unit, Unit>)saveButton.Command).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, listCalls);
            var saved = Assert.Single(modules.Bookmarks.Items);
            Assert.Equal("guide.md", saved.RelativePath);
            Assert.Equal("Lesezeichen gespeichert.", bookmarkView.FindControl<TextBlock>("BookmarkStatus")!.Text);

            var list = bookmarkView.FindControl<ListBox>("BookmarkList")!;
            list.SelectedItem = saved;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Same(modules.Bookmarks.OpenCommand, bookmarkView.FindControl<Button>("OpenBookmarkButton")!.Command);

            var sawEmpty = false;
            var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            NotifyCollectionChangedEventHandler changed = (_, _) =>
            {
                if (modules.Bookmarks.Items.Count == 0) sawEmpty = true;
                else if (sawEmpty && modules.Bookmarks.Items.Count == 1) reloaded.TrySetResult();
            };
            modules.Bookmarks.Items.CollectionChanged += changed;
            try
            {
                await modules.Workspace.OpenWorkspaceAsync(workspaceRoot);
                Assert.Null(modules.Document.SelectedDocument);
                tabs.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
                tabs.SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
                await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally { modules.Bookmarks.Items.CollectionChanged -= changed; }

            var restored = Assert.Single(modules.Bookmarks.Items);
            Assert.Equal(saved, restored);
            list = bookmarkView.FindControl<ListBox>("BookmarkList")!;
            list.SelectedItem = restored;
            var openBookmarkButton = bookmarkView.FindControl<Button>("OpenBookmarkButton")!;
            using (var selectionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                try
                {
                    await modules.Bookmarks.WhenAnyValue(viewModel => viewModel.SelectedBookmark)
                        .FirstAsync(selected => Equals(selected, restored)).ToTask(selectionTimeout.Token);
                }
                catch (OperationCanceledException exception) when (selectionTimeout.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"Expected bookmark selection was not published to the view model; selectedMatchesExpected={Equals(modules.Bookmarks.SelectedBookmark, restored)}, selectedPresent={modules.Bookmarks.SelectedBookmark is not null}, itemPresent={modules.Bookmarks.Items.Contains(restored)}.",
                        exception);
                }
            }

            using (var openButtonTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                try
                {
                    await openBookmarkButton.WhenAnyValue(button => button.IsEffectivelyEnabled)
                        .FirstAsync(isEnabled => isEnabled).ToTask(openButtonTimeout.Token);
                }
                catch (OperationCanceledException exception) when (openButtonTimeout.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"Selected bookmark exists, but the bound Open button never became enabled; selected={Equals(modules.Bookmarks.SelectedBookmark, restored)}, busy={modules.Workspace.Operations.IsBusy}, canExecute={openBookmarkButton.Command?.CanExecute(openBookmarkButton.CommandParameter)}, effectivelyEnabled={openBookmarkButton.IsEffectivelyEnabled}.",
                        exception);
                }
            }

            Assert.Equal(restored, modules.Bookmarks.SelectedBookmark);
            Assert.True(openBookmarkButton.Command!.CanExecute(openBookmarkButton.CommandParameter));
            Assert.True(openBookmarkButton.IsEffectivelyEnabled);
            await ((ReactiveCommand<Unit, Unit>)openBookmarkButton.Command).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(content, modules.Document.SelectedDocument?.Content);
            Assert.Equal("Gespeicherte Revision geöffnet.", bookmarkView.FindControl<TextBlock>("BookmarkStatus")!.Text);

            var removeButton = bookmarkView.FindControl<Button>("RemoveBookmarkButton")!;
            await ((ReactiveCommand<Unit, Unit>)removeButton.Command!).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(modules.Bookmarks.Items);
            Assert.Equal("Lesezeichen entfernt.", bookmarkView.FindControl<TextBlock>("BookmarkStatus")!.Text);
        }
        finally
        {
            releaseListing.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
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

    private static async Task SearchWorkspaceAsync(SearchViewModel search, string query)
    {
        search.SearchQuery = query;
        await search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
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
