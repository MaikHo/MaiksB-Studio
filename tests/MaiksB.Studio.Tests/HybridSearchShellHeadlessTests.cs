using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class HybridSearchShellHeadlessTests
{
    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("hybrid")]
    [InlineData("open-semantic")]
    [InlineData("open-stale")]
    [InlineData("open-watcher-stale")]
    [InlineData("open-revoked")]
    [InlineData("open-filter")]
    [InlineData("open-query")]
    [InlineData("open-forged")]
    [InlineData("open-fts")]
    [InlineData("open-language")]
    [InlineData("open-late-selection")]
    [InlineData("open-late-query")]
    [InlineData("open-late-revoke")]
    [InlineData("open-late-cancel")]
    [InlineData("failure")]
    [InlineData("dimension")]
    [InlineData("revoke")]
    [InlineData("query")]
    [InlineData("profile")]
    [InlineData("cancel")]
    [InlineData("filter")]
    [InlineData("pre-revoke")]
    public async Task OptInQueryTransfersOnlyQueryAndKeepsFtsIndependent(string action)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new Controlled();
        var gate = new OpenScanGate(new MarkdownSourceScanner());
        using var services = DesktopServices.CreateProvider(null, provider, gate);
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            var source = root.CreateSubdirectory("source").FullName;
            await File.WriteAllTextAsync(Path.Combine(source, "semantic.md"), "orchard fruit");
            await File.WriteAllTextAsync(Path.Combine(source, "lexical.md"), "apple");
            await shell.Sources.ImportFolderAsync(source);
            var search = shell.Search;
            search.SearchQuery = "orchard";
            await search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            search.SelectedHit = Assert.Single(search.Results);
            search.EmbeddingModel = "synthetic-embed";
            search.EmbeddingRevision = "synthetic-v1";
            search.EmbeddingDimensions = "2";
            await search.EmbedSelectedCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, provider.Calls);
            search.SearchQuery = "apple";
            await search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            var original = Assert.Single(search.Results);
            Assert.Equal("lexical.md", original.RelativePath);
            Assert.Equal(1, provider.Calls);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            view.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 1;
            var results = view.FindControl<SearchResultsView>("EmbeddedSearchResultsView")!;
            results.FindControl<Expander>("EmbeddingExpander")!.IsExpanded = true;
            Assert.Same(search.HybridSearchCommand, results.FindControl<Button>("HybridSearchButton")!.Command);
            Assert.Empty(search.HybridRows);
            provider.Action = action;
            if (action == "pre-revoke")
            {
                await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(original.SourceId);
                await search.HybridSearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(1, provider.Calls);
                Assert.Empty(search.HybridRows);
                return;
            }
            var run = search.HybridSearchCommand.Execute().ToTask();
            await provider.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, provider.Calls);
            Assert.Equal("apple", Assert.Single(provider.Request!.Inputs));
            if (action == "revoke") await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(original.SourceId);
            if (action == "query") search.SearchQuery = "different";
            if (action == "profile") search.EmbeddingRevision = "different";
            if (action == "filter") search.IsAllSources = false;
            if (action == "cancel") await shell.Operations.CancelOperationCommand.Execute().ToTask();
            if (action is "cancel" or "query" or "profile" or "filter") Assert.True(provider.Token.IsCancellationRequested);
            provider.Release.TrySetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(10));
            if (action == "filter") Assert.Empty(search.Results);
            else Assert.Same(original, Assert.Single(search.Results)); // the independent FTS list is not replaced
            if (action == "hybrid" || action.StartsWith("open-", StringComparison.Ordinal))
            {
                Assert.Contains("Hybride Rangliste", search.HybridStatus);
                Assert.Contains(search.HybridRows, r => r.Display.Contains("semantic.md") && r.Display.Contains("Semantisch (Cache)") && r.Display.Contains("RRF"));
                Assert.Contains(search.HybridRows, r => r.Display.Contains("lexical.md") && r.Display.Contains("Volltext"));
                Assert.Contains("Keine Aussage zur Gesamtabdeckung", results.FindControl<TextBlock>("HybridStatus")!.Text);
                Assert.Equal(2, search.HybridRows.Count);
            }
            else if (action is "failure" or "dimension")
            {
                Assert.Contains("Nur Volltext", search.HybridStatus);
                Assert.Contains("lexical.md", Assert.Single(search.HybridRows).Display);
            }
            else
            {
                Assert.Empty(search.HybridRows);
                Assert.DoesNotContain("Hybride Rangliste", search.HybridStatus);
            }
            if (action.StartsWith("open-", StringComparison.Ordinal))
            {
                var list = results.FindControl<ListBox>("HybridResults")!;
                var button = results.FindControl<Button>("OpenHybridResultButton")!;
                Assert.Same(search.OpenHybridResultCommand, button.Command);
                Assert.Null(search.SelectedHybridResult);
                Assert.False(await search.OpenHybridResultCommand.CanExecute.FirstAsync().ToTask());
                var desired = action == "open-fts" ? "lexical.md" : "semantic.md";
                var selected = search.HybridRows.Single(row => row.Result.Hit.RelativePath == desired);
                list.SelectedItem = selected;
                Assert.Same(selected, search.SelectedHybridResult);
                var before = shell.Document.SelectedDocument;
                if (action == "open-stale") await File.WriteAllTextAsync(Path.Combine(source, "semantic.md"), "changed revision");
                if (action == "open-watcher-stale")
                {
                    await File.WriteAllTextAsync(Path.Combine(source, "semantic.md"), "changed revision");
                    var owner = shell.Presentation.CaptureOwner();
                    var watcher = Assert.IsType<MarkdownSourceReconciler>(owner.Resources!.GetReconciler(selected.Result.Hit.SourceId));
                    watcher.SignalForReconciliation();
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    while (!search.HybridSnapshotNotice.Contains("Erneut suchen", StringComparison.Ordinal))
                        await Task.Delay(10, timeout.Token);
                    var snapshotNotice = results.FindControl<TextBlock>("HybridSnapshotNotice")!;
                    Assert.True(snapshotNotice.IsEffectivelyVisible);
                    Assert.Contains("Erneut suchen", snapshotNotice.Text);
                    Assert.Equal(2, provider.Calls);
                    Assert.Same(original, Assert.Single(search.Results));
                    Assert.Contains(selected, search.HybridRows);
                }
                if (action == "open-revoked") await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(selected.Result.Hit.SourceId);
                if (action == "open-filter") search.IsAllSources = false;
                if (action == "open-query") search.SearchQuery = "new request";
                if (action == "open-forged") search.SelectedHybridResult = new MaiksB.Studio.ViewModels.HybridResultPresentation(selected.Result, selected.Display);
                if (action == "open-language") shell.Presentation.Language = MaiksB.Studio.Localization.UiLanguage.English;
                if (action is "open-filter" or "open-query" or "open-forged" or "open-language")
                {
                    Assert.Null(search.SelectedHybridResult);
                    Assert.False(await search.OpenHybridResultCommand.CanExecute.FirstAsync().ToTask());
                    // A stale row may not be rebound after an invalidation or language refresh.
                    if (action != "open-forged") search.SelectedHybridResult = selected;
                    Assert.Null(search.SelectedHybridResult);
                }
                else
                {
                    if (action.StartsWith("open-late-", StringComparison.Ordinal))
                    {
                        gate.Armed = true;
                        var opening = search.OpenHybridResultCommand.Execute().ToTask();
                        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        if (action == "open-late-selection")
                        {
                            list.SelectedItem = search.HybridRows.Single(row => row.Result.Hit.RelativePath == "lexical.md");
                            list.SelectedItem = selected; // A-B-A must not restore authority to the old operation.
                        }
                        if (action == "open-late-query") search.SearchQuery = "different";
                        if (action == "open-late-revoke") await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(selected.Result.Hit.SourceId);
                        if (action == "open-late-cancel") await shell.Operations.CancelOperationCommand.Execute().ToTask();
                        if (action != "open-late-revoke") Assert.True(gate.Token.IsCancellationRequested);
                        gate.Release.TrySetResult();
                        await opening.WaitAsync(TimeSpan.FromSeconds(10));
                    }
                    else await search.OpenHybridResultCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
                    if (action is "open-semantic" or "open-fts")
                    {
                        Assert.Equal(desired, shell.Document.SelectedDocument?.RelativePath);
                        Assert.Equal(desired == "semantic.md" ? "orchard fruit" : "apple", shell.Document.SelectedDocument?.Content);
                        Assert.Contains("geöffnet", search.HybridOpenStatus);
                    }
                    else
                    {
                        Assert.Same(before, shell.Document.SelectedDocument);
                        Assert.DoesNotContain("Fundstelle geöffnet.", search.HybridOpenStatus);
                    }
                }
                Assert.Equal(2, provider.Calls);
                if (action != "open-filter") Assert.Same(original, Assert.Single(search.Results));
            }
            // Ordinary FTS never calls the embedding adapter, even after hybrid search.
            if (action == "hybrid")
            {
                await search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(2, provider.Calls);
                Assert.Empty(search.HybridRows);
            }
        }
        finally
        {
            provider.Release.TrySetResult();
            gate.Release.TrySetResult();
            if (window.IsVisible) window.Close();
            var owner = shell.Presentation.CaptureOwner().Resources;
            if (owner is not null) await owner.DisposeAsync();
            root.Delete(true);
        }
    }

    private sealed class OpenScanGate(IMarkdownSourceScanner scanner) : IMarkdownSourceScanner
    {
        internal bool Armed { get; set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken Token { get; private set; }
        public IMarkdownSourceScanner ForFormats(SourceFormats formats) => formats == SourceFormats.Markdown
            ? this : throw new NotSupportedException(); // fixture only grants Markdown
        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            var scan = await scanner.ScanAsync(root, cancellationToken, inspectedEntries);
            if (!Armed) return scan;
            Token = cancellationToken;
            Entered.TrySetResult();
            await Release.Task; // deliberate late complete scan despite cancellation
            return scan;
        }
    }

    private sealed class Controlled : ILocalEmbeddingProvider
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string? Action { get; set; }
        internal int Calls { get; private set; }
        internal EmbeddingProbeRequest? Request { get; private set; }
        internal CancellationToken Token { get; private set; }
        public async Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken)
        {
            Request = request; Token = cancellationToken; Calls++;
            if (Calls > 1)
            {
                Entered.TrySetResult();
                await Release.Task; // a delayed provider deliberately ignores cancellation
                if (Action == "failure") throw new EmbeddingProviderException(EmbeddingProviderErrorKind.ConnectionFailed);
            }
            return new(request.ModelId, request.Inputs.Select(_ => (IReadOnlyList<float>)
                (Action == "dimension" ? new float[] { 1, 0, 0 } : new float[] { 1, 0 })).ToArray());
        }
    }
}
