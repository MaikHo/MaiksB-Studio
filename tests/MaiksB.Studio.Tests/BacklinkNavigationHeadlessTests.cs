using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class BacklinkNavigationHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ExplicitGraphShowsDirectedEvidenceAndClearsOnDocumentChange()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, _) = await OpenSearchHitAsync(root);
        try
        {
            var graph = Assert.IsType<MarkdownExplicitLinkGraph>(modules.Document.ExplicitGraph);
            Assert.True(graph.IsComplete);
            Assert.Equal(2, graph.Nodes.Count);
            var edge = Assert.Single(graph.Edges);
            Assert.Equal("origin.md", edge.FromPath);
            Assert.Equal("target.md", edge.ToPath);
            Assert.Equal(1, edge.LinkCount);
            var panel = window.GetVisualDescendants().OfType<Expander>()
                .Single(control => control.Name == "ExplicitLinkGraphPanel");
            Assert.True(panel.IsEffectivelyVisible);
            Assert.False(panel.IsExpanded);
            panel.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            var edges = panel.GetVisualDescendants().OfType<ItemsControl>()
                .Single(control => control.Name == "ExplicitGraphEdges");
            Assert.Same(edge, Assert.Single(edges.Items));
            var nodes = panel.GetVisualDescendants().OfType<ItemsControl>()
                .Single(control => control.Name == "ExplicitGraphNodes");
            Assert.Equal(2, nodes.Items.Count);
            modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Explicit links (graph)", panel.Header);
            Assert.Contains("Nodes: 2, directed edges: 1", modules.Document.GraphSummary);
            modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Explizite Links (Graph)", panel.Header);
            Assert.Contains("Knoten: 2, gerichtete Kanten: 1", modules.Document.GraphSummary);

            await modules.Document.OpenBacklinkCommand.Execute(Assert.Single(modules.Document.Backlinks))
                .ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(modules.Document.ExplicitGraph);
            Assert.False(modules.Document.HasExplicitGraph);
            Assert.False(panel.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task LinkGapEvidenceIsSeparateLocalizedAndClearedOnReindex()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root, selectSource: true,
            targetExtra: "\n[missing](missing.md) [again](missing.md) [outside](../outside.md)");
        try
        {
            var graph = Assert.IsType<MarkdownExplicitLinkGraph>(modules.Document.ExplicitGraph);
            Assert.Equal("missing.md", Assert.Single(graph.GapCandidates).TargetPath);
            Assert.DoesNotContain(graph.Edges, edge => edge.ToPath == "missing.md");
            var panel = window.GetVisualDescendants().OfType<Expander>()
                .Single(control => control.Name == "ExplicitLinkGraphPanel");
            panel.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            var items = panel.GetVisualDescendants().OfType<ItemsControl>()
                .Single(control => control.Name == "ExplicitLinkGapCandidates");
            Assert.Contains("nicht im Scan enthalten, Grund unbekannt (2 Verweise)", Assert.IsType<string>(Assert.Single(items.Items)));
            Assert.Contains("absichtlich ausgeschlossene Ziele", modules.Document.GraphCopy.GapDescription);
            modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("absent from scan, reason unknown (2 links)", Assert.IsType<string>(Assert.Single(items.Items)));
            Assert.Contains("Intentionally excluded targets", modules.Document.GraphCopy.GapDescription);
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "missing.md"), "now present");
            await modules.SourceManager.ReindexAsync();
            Assert.Empty(modules.Document.GapCandidateEvidence);
            Assert.False(panel.IsEffectivelyVisible);
            var hit = Assert.Single(modules.Search.Results);
            modules.Search.SelectedHit = hit;
            Assert.True(await modules.Document.OpenSelectedHitAsync(hit));
            Assert.Empty(modules.Document.GapCandidateEvidence);
            Assert.Contains(modules.Document.ExplicitGraph!.Edges, edge => edge.ToPath == "missing.md");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ExplicitGraphClearsWhenSourceIsReindexedOrRevoked()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, _) = await OpenSearchHitAsync(root);
        try
        {
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            Assert.NotNull(modules.Document.ExplicitGraph);
            var previousScan = modules.Document.LastCompleteScan;
            await modules.SourceManager.ReindexAsync();
            Assert.NotSame(previousScan, modules.Document.LastCompleteScan);
            Assert.Null(modules.Document.ExplicitGraph);
            Assert.False(modules.Document.HasExplicitGraph);
            var hit = Assert.Single(modules.Search.Results);
            modules.Search.SelectedHit = hit;
            Assert.True(await modules.Document.OpenSelectedHitAsync(hit));
            Assert.NotNull(modules.Document.ExplicitGraph);
            await modules.SourceManager.RevokeCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(modules.Document.ExplicitGraph);
            Assert.False(modules.Document.HasExplicitGraph);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ReindexWithdrawsOldBacklinkWhenOnlyLinkOriginChanges()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root, selectSource: true);
        try
        {
            var prior = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            var oldBacklink = Assert.Single(modules.Document.Backlinks);
            var list = window.FindControl<DocumentView>("DocumentView")!
                .FindControl<ItemsControl>("BacklinksList")!;
            Assert.True(list.IsEffectivelyVisible);
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "link removed");
            await modules.SourceManager.ReindexAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(prior, modules.Document.SelectedDocument);
            Assert.False(modules.Document.HasFreshnessEvidence);
            Assert.False(modules.Document.HasExplicitGraph);
            Assert.Empty(modules.Document.Backlinks);
            Assert.False(modules.Document.HasBacklinks);
            Assert.False(list.IsEffectivelyVisible);
            await modules.Document.OpenBacklinkAsync(oldBacklink, CancellationToken.None);
            Assert.Same(prior, modules.Document.SelectedDocument);
            var hit = Assert.Single(modules.Search.Results);
            modules.Search.SelectedHit = hit;
            Assert.True(await modules.Document.OpenSelectedHitAsync(hit));
            Assert.Empty(modules.Document.Backlinks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task BackgroundReconciliationWithdrawsOnlySupersededLinkSnapshot()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var notifier = new ProjectionNotifications();
        var factory = new WorkspaceResourcesFactory(new MarkdownSourceScanner(), (_, _, _) => notifier);
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root, selectSource: true, resourcesFactory: factory);
        try
        {
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var grant = Assert.Single(modules.SourceManager.Sources);
            var prior = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            var baseline = Assert.IsType<MarkdownExplicitLinkGraph>(modules.Document.ExplicitGraph);
            var oldBacklink = Assert.Single(modules.Document.Backlinks);
            var list = window.FindControl<DocumentView>("DocumentView")!
                .FindControl<ItemsControl>("BacklinksList")!;
            var observer = notifier.CaptureObservers();
            Assert.NotNull(observer);
            MarkdownScanResult Scan(string origin, string target, SourceGrant? scannedGrant = null) =>
                new(ScanStatus.Complete, [new("origin.md", origin), new("target.md", target)], SourcePath: grant.Root)
                { WorkspaceId = owner.Session!.Id, Grant = scannedGrant ?? grant };
            void Publish(long generation, MarkdownScanResult scan)
            {
                observer!(new(generation, new(SourceReconciliationDisposition.Indexed, scan)));
                Dispatcher.UIThread.RunJobs();
            }

            // Notice older than this document's catch-up, and wrong authority, cannot supersede the snapshot.
            Publish(0, Scan("removed", prior.Content));
            Publish(1, Scan("removed", prior.Content, grant with { Generation = grant.Generation + 1 }));
            Assert.Same(baseline, modules.Document.ExplicitGraph);
            Publish(1, Scan("[target](target.md)", prior.Content));
            Assert.Same(baseline, modules.Document.ExplicitGraph);
            Assert.True(list.IsEffectivelyVisible);

            await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "removed");
            // A hint arriving between dirty-reset and generation-read can cause two
            // actual scans with one generation. A later result of that generation matters.
            Publish(1, Scan("removed", prior.Content));
            Assert.Same(prior, modules.Document.SelectedDocument);
            Assert.False(modules.Document.HasFreshnessEvidence);
            Assert.Null(modules.Document.ExplicitGraph);
            Assert.Empty(modules.Document.Backlinks);
            Assert.False(list.IsEffectivelyVisible);
            await modules.Document.OpenBacklinkAsync(oldBacklink, CancellationToken.None);
            Assert.Same(prior, modules.Document.SelectedDocument);

            // Reopening reconstructs a new projection; the copied old callback cannot clear it.
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "[target](target.md)");
            var hit = Assert.Single(modules.Search.Results);
            modules.Search.SelectedHit = hit;
            Assert.True(await modules.Document.OpenSelectedHitAsync(hit));
            var reopened = Assert.IsType<MarkdownExplicitLinkGraph>(modules.Document.ExplicitGraph);
            Publish(3, Scan("removed", prior.Content));
            Assert.Same(reopened, modules.Document.ExplicitGraph);
            Assert.Single(modules.Document.Backlinks);

            var currentObserver = notifier.CaptureObservers();
            Assert.NotNull(currentObserver);
            currentObserver!(new(4, new(SourceReconciliationDisposition.IndexFailed)));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(modules.Document.ExplicitGraph);
            Assert.Empty(modules.Document.Backlinks);
            Assert.True(modules.Document.LinkProjectionWithdrawn);
            Assert.False(modules.Document.HasFreshnessEvidence);

            currentObserver(new(5, new(SourceReconciliationDisposition.Indexed,
                Scan("[target](target.md)", "changed target"))));
            Dispatcher.UIThread.RunJobs();
            Assert.True(modules.Document.HasFreshnessEvidence);
            Assert.Contains("target.md", modules.Document.FreshnessEvidence);
            Assert.Null(modules.Document.ExplicitGraph);
            // Older complete notice after a newer result cannot erase revision evidence.
            var evidence = modules.Document.FreshnessEvidence;
            currentObserver(new(4, new(SourceReconciliationDisposition.Indexed,
                Scan("[target](target.md)", prior.Content))));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(evidence, modules.Document.FreshnessEvidence);
            await modules.Workspace.OpenWorkspaceAsync(Directory.CreateDirectory(Path.Combine(root.Path, "workspace2")).FullName);
            Dispatcher.UIThread.RunJobs();
            currentObserver(new(6, new(SourceReconciliationDisposition.Indexed,
                Scan("[target](target.md)", "changed again"))));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(modules.Document.SelectedDocument);
            Assert.False(modules.Document.HasFreshnessEvidence);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task RealWatcherReconcilesFtsAndWithdrawsChangedLinkProjection()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root, selectSource: true);
        try
        {
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var grant = Assert.Single(modules.SourceManager.Sources);
            var watcher = Assert.IsType<MarkdownSourceReconciler>(owner.Resources!.GetReconciler(grant.SourceId));
            var prior = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var notice = view.FindControl<TextBlock>("LinkProjectionNotice")!;
            Assert.False(notice.IsEffectivelyVisible);
            const string replacement = "replacementuniquelinkorigintext";
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), replacement);
            watcher.SignalForReconciliation();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!modules.Document.LinkProjectionWithdrawn)
                await Task.Delay(10, timeout.Token);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(prior, modules.Document.SelectedDocument);
            Assert.False(modules.Document.HasFreshnessEvidence);
            Assert.Null(modules.Document.ExplicitGraph);
            Assert.Empty(modules.Document.Backlinks);
            Assert.True(notice.IsEffectivelyVisible);
            Assert.Contains("erneut öffnen", notice.Text);
            modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Reopen the document", notice.Text);
            modules.Search.SearchQuery = replacement;
            await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("origin.md", Assert.Single(modules.Search.Results).RelativePath);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private sealed class ProjectionNotifications : ISourceReconciler, ISourceReconciliationNotifications
    {
        public event Action<BackgroundReconciliationNotice>? BackgroundReconciled;
        public Action<BackgroundReconciliationNotice>? CaptureObservers() => BackgroundReconciled;
        public long? RequestCatchUp() => 1;
        public void Activate() { }
        public Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourceReconciliationResult(SourceReconciliationDisposition.IndexFailed));
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ReindexShowsChangedRevisionWithoutReplacingDisplayedDocument()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root, selectSource: true);
        try
        {
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var evidence = documentView.FindControl<TextBlock>("DocumentFreshnessEvidence");
            Assert.NotNull(evidence);
            Assert.False(evidence.IsEffectivelyVisible);
            var prior = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            const string changedContent = "changed synthetic target content";
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "target.md"), changedContent);
            await modules.SourceManager.ReindexAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(prior, modules.Document.SelectedDocument);
            Assert.True(evidence.IsEffectivelyVisible);
            Assert.Contains("target.md", evidence.Text);
            Assert.Contains(DocumentRevision.Compute(prior.Content), evidence.Text);
            Assert.Contains(DocumentRevision.Compute(changedContent), evidence.Text);
            modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Latest complete scan", evidence.Text);
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "target.md"), prior.Content);
            await modules.SourceManager.ReindexAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.False(evidence.IsEffectivelyVisible);

            await File.WriteAllTextAsync(Path.Combine(sourcePath, "target.md"), changedContent);
            await modules.SourceManager.ReindexAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.True(evidence.IsEffectivelyVisible);
            await modules.SourceManager.RevokeCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.False(evidence.IsEffectivelyVisible);
            Assert.Equal(string.Empty, evidence.Text);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("incomplete")]
    [InlineData("failed")]
    [InlineData("unbound")]
    [InlineData("foreign-workspace")]
    [InlineData("old-grant")]
    [InlineData("different-format")]
    [InlineData("stale-epoch")]
    public async Task UnprovenScanCannotEraseLastCompleteRevisionEvidence(string variant)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root, selectSource: true);
        try
        {
            var prior = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "target.md"), "changed synthetic target content");
            await modules.SourceManager.ReindexAsync();
            Assert.True(modules.Document.HasFreshnessEvidence);
            var expected = modules.Document.FreshnessEvidence;
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var session = Assert.IsAssignableFrom<IWorkspaceSession>(owner.Session);
            var grant = Assert.Single(modules.SourceManager.Sources);
            var epoch = modules.Workspace.Presentation.SourceEpoch(grant.SourceId);
            var complete = new MarkdownScanResult(ScanStatus.Complete, [prior], SourcePath: grant.Root)
            { Grant = grant, WorkspaceId = session.Id };
            var candidate = variant switch
            {
                "incomplete" => complete with { Status = ScanStatus.Incomplete },
                "failed" => complete with { Status = ScanStatus.Failed },
                "unbound" => complete with { Grant = null, WorkspaceId = null },
                "foreign-workspace" => complete with { WorkspaceId = "foreign" },
                "old-grant" => complete with { Grant = grant with { Generation = grant.Generation + 1 } },
                "different-format" => complete with { Grant = grant with { Formats = SourceFormats.MarkdownAndText } },
                _ => complete
            };
            modules.Document.ApplySourceScan(new SourceScanPresentation(candidate, grant.SourceId, session,
                owner.WorkspaceEpoch, variant == "stale-epoch" ? epoch + 1 : epoch, null, CancellationToken.None));
            Assert.True(modules.Document.HasFreshnessEvidence);
            Assert.Equal(expected, modules.Document.FreshnessEvidence);

            // Deliver a new complete, correctly bound scan through the same seam.
            modules.Document.ApplySourceScan(new SourceScanPresentation(complete, grant.SourceId, session,
                owner.WorkspaceEpoch, epoch, null, CancellationToken.None));
            Assert.False(modules.Document.HasFreshnessEvidence);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task NewSourceScanRejectsFirstPendingGraphAfterBrowseNavigation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var gate = new DelayedGraphScan();
        var (modules, window, _) = await OpenSearchHitAsync(root, openHitScanner: gate, selectSource: true);
        try
        {
            await modules.Document.OpenBacklinkCommand.Execute(Assert.Single(modules.Document.Backlinks))
                .ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("origin.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Null(modules.Document.ExplicitGraph);

            var hit = Assert.Single(modules.Search.Results);
            modules.Search.SelectedHit = hit;
            gate.Armed = true;
            var pending = modules.Document.OpenSelectedHitAsync(hit);
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var prior = modules.Document.LastCompleteScan;
            await modules.SourceManager.ReindexAsync();
            Assert.NotSame(prior, modules.Document.LastCompleteScan);
            gate.Release.TrySetResult();
            Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("origin.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Null(modules.Document.ExplicitGraph);
        }
        finally
        {
            gate.Release.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DisplayedBacklinkCommandOpensThroughSourceBrowser()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, _) = await OpenSearchHitAsync(root);
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            Assert.Equal("origin.md", backlink.RelativePath);
            var button = FindBacklinkButton(window, backlink);
            Assert.True(button.IsEffectivelyVisible);
            Assert.True(button.Bounds.Width > 0 && button.Bounds.Height > 0);
            Assert.Same(modules.Document.OpenBacklinkCommand, button.Command);
            Assert.Same(backlink, button.CommandParameter);
            Assert.True(button.Command!.CanExecute(button.CommandParameter));
            var opened = WaitForSelectedDocumentAsync(modules.Document, "origin.md", "[target](target.md)");
            Click(window, button);
            await opened;

            Assert.Equal("origin.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("[target](target.md)", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task MissingBacklinkCommandBindingInMainWindowDoesNotOpen()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, _) = await OpenSearchHitAsync(root);
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            var button = FindBacklinkButton(window, backlink);
            button.Command = null;
            Assert.Null(button.Command);
            Assert.Same(backlink, button.CommandParameter);

            Click(window, button);
            Assert.Equal("target.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("unique backlink navigation phrase", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task CancelledBacklinkOpenDoesNotProjectTarget()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var browser = new DelayedOriginBrowser();
        var (modules, window, _) = await OpenSearchHitAsync(root, browser);
        using var cancellation = new CancellationTokenSource();
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            cancellation.Cancel();
            browser.ReleaseOpen.TrySetResult();
            await modules.Document.OpenBacklinkAsync(backlink, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0, browser.OriginOpenCalls);
            Assert.Equal("target.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("unique backlink navigation phrase", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            browser.ReleaseOpen.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ChangedDisplayedBacklinkRevisionIsNotProjected()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root);
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "[target](foobar.md)");

            await modules.Document.OpenBacklinkCommand.Execute(backlink).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("target.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.NotEqual("[target](foobar.md)", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DelayedBacklinkResultAfterWorkspaceSwitchIsDiscarded()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var browser = new DelayedOriginBrowser();
        var (modules, window, _) = await OpenSearchHitAsync(root, browser);
        using var nextWorkspace = new TemporaryDirectory();
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            var opening = modules.Document.OpenBacklinkCommand.Execute(backlink).ToTask();
            await browser.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await modules.Workspace.OpenWorkspaceAsync(nextWorkspace.Path);
            Assert.Equal(Path.GetFullPath(nextWorkspace.Path), modules.Workspace.WorkspacePath);
            Assert.Null(modules.Document.SelectedDocument);
            browser.ReleaseOpen.TrySetResult();

            await opening.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(Path.GetFullPath(nextWorkspace.Path), modules.Workspace.WorkspacePath);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Empty(modules.Document.Backlinks);
            Assert.False(modules.Document.HasExplicitGraph);
            Assert.Null(modules.Document.ExplicitGraph);
        }
        finally
        {
            browser.ReleaseOpen.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private static async Task<((DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search,
        SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) Modules,
        MainWindow Window, string SourcePath)>
        OpenSearchHitAsync(TemporaryDirectory root, IMarkdownSourceBrowser? sourceBrowser = null,
        IMarkdownSourceScanner? openHitScanner = null, bool selectSource = false, string targetExtra = "",
        IWorkspaceResourcesFactory? resourcesFactory = null)
    {
        var workspacePath = Path.Combine(root.Path, "workspace");
        var sourcePath = Path.Combine(root.Path, "source");
        Directory.CreateDirectory(workspacePath);
        Directory.CreateDirectory(sourcePath);
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "[target](target.md)");
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "target.md"), "unique backlink navigation phrase" + targetExtra);

        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: sourceBrowser, openHitScanner: openHitScanner, resourcesFactory: resourcesFactory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Width = 1100;
        window.Height = 800;
        window.Show();
        window.Activate();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(workspacePath);
        await modules.SourceManager.ImportFolderAsync(sourcePath);
        if (selectSource)
        {
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        }
        modules.Search.SearchQuery = "unique backlink navigation phrase";
        await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        var hit = Assert.Single(modules.Search.Results);
        modules.Search.SelectedHit = hit;
        Assert.True(await modules.Document.OpenSelectedHitAsync(hit));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Single(modules.Document.Backlinks);
        return (modules, window, sourcePath);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private static Task WaitForSelectedDocumentAsync(DocumentViewModel document, string relativePath, string content)
    {
        if (document.SelectedDocument is { } current && current.RelativePath == relativePath && current.Content == content)
            return Task.CompletedTask;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(DocumentViewModel.SelectedDocument) &&
                document.SelectedDocument is { } selected && selected.RelativePath == relativePath && selected.Content == content)
                ready.TrySetResult();
        }
        document.PropertyChanged += Changed;
        if (document.SelectedDocument is { } afterSubscribe && afterSubscribe.RelativePath == relativePath && afterSubscribe.Content == content)
            ready.TrySetResult();
        return AwaitAndDetachAsync();

        async Task AwaitAndDetachAsync()
        {
            try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
            finally { document.PropertyChanged -= Changed; }
        }
    }

    private static void Click(Window window, Control target)
    {
        Layout(window);
        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
        var focusManager = TopLevel.GetTopLevel(target)?.FocusManager;
        if (ReferenceEquals(target, focusManager?.GetFocusedElement()))
        {
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        }
        else
        {
            var point = target.TranslatePoint(new Avalonia.Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            Assert.True(point.HasValue);
            window.MouseMove(point!.Value, RawInputModifiers.None);
            window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Layout(Window window)
    {
        var size = new Avalonia.Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Avalonia.Rect(0, 0, size.Width, size.Height));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Render);
    }

    private static Button FindBacklinkButton(MainWindow window, MarkdownBacklink backlink)
    {
        Layout(window);
        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var backlinksList = documentView.FindControl<ItemsControl>("BacklinksList")!;
        Assert.Single(backlinksList.Items);
        var buttons = backlinksList.GetVisualDescendants().OfType<Button>().ToArray();
        Assert.True(buttons.Length == 1,
            $"app={Application.Current?.GetType().Name}; styles={Application.Current?.Styles.Count}; items={backlinksList.ItemCount}; panel={backlinksList.ItemsPanelRoot?.GetType().Name}; bounds={backlinksList.Bounds}; buttons={buttons.Length}");
        Assert.NotNull(backlinksList.ContainerFromIndex(0));
        Assert.Same(backlink, buttons[0].CommandParameter);
        return buttons[0];
    }

    private sealed class DelayedGraphScan : IMarkdownSourceScanner
    {
        private readonly MarkdownSourceScanner _scanner = new();
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IMarkdownSourceScanner ForFormats(SourceFormats formats) =>
            formats == SourceFormats.Markdown ? this : throw new NotSupportedException();

        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            var scan = await _scanner.ScanAsync(root, cancellationToken, inspectedEntries);
            if (!Armed) return scan;
            Entered.TrySetResult();
            await Release.Task; // a scan captured before reindex intentionally returns after it
            return scan;
        }
    }

    private sealed class DelayedOriginBrowser : IMarkdownSourceBrowser
    {
        private readonly MarkdownSourceScanner _inner = new();
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _originOpenCalls;
        public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseOpen => _release;
        public int OriginOpenCalls => Volatile.Read(ref _originOpenCalls);

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            _inner.ListAsync(root, cancellationToken);

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            if (candidate.RelativePath == "origin.md") Interlocked.Increment(ref _originOpenCalls);
            var document = await _inner.OpenAsync(root, candidate, CancellationToken.None);
            if (candidate.RelativePath == "origin.md")
            {
                OpenStarted.TrySetResult();
                await _release.Task;
            }
            return document;
        }
    }
}
