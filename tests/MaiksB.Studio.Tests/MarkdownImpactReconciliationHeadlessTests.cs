using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class MarkdownImpactReconciliationHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ChangedIncomingLinkWithdrawsOnlyImpactEvidenceWhileDirtyDraftRemains()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-impact-watcher-");
        var source = root.CreateSubdirectory("source").FullName;
        var target = Path.Combine(source, "note.md");
        var origin = Path.Combine(source, "incoming.md");
        const string original = "## original";
        const string authored = "## ungespeichert";
        await File.WriteAllTextAsync(target, original);
        await File.WriteAllTextAsync(origin, "[incoming](note.md)");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        MarkdownImpactDialog? preview = null;
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            Assert.Equal(SourceAccessMode.ReadWrite, Assert.Single(modules.SourceManager.Sources).AccessMode);
            await Until(() => modules.Browser.Candidates.Any(c => c.RelativePath == "note.md"));
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            var candidate = Assert.Single(modules.Browser.Candidates, c => c.RelativePath == "note.md");
            modules.Browser.SelectedCandidate = candidate;
            await modules.Browser.OpenDocumentCommand.Execute(candidate).ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            Assert.Equal("note.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.True(modules.Document.CanOpenEditorDraft);
            var draft = Assert.IsType<MarkdownDraftViewModel>(await modules.Document.OpenEditorDraftAsync());
            Assert.True(draft.TryUpdateSource(authored));
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var grant = Assert.Single(modules.SourceManager.Sources);
            var watcher = Assert.IsType<MarkdownSourceReconciler>(owner.Resources!.GetReconciler(grant.SourceId));
            // Wait for a real complete watcher scan and for its already posted UI callback.
            async Task ConfirmScanAsync(Func<MarkdownScanResult, bool> predicate)
            {
                var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Observed(BackgroundReconciliationNotice notice)
                {
                    if (notice.Result is { Disposition: SourceReconciliationDisposition.Indexed, Scan: { } scan } && predicate(scan))
                        completed.TrySetResult();
                }
                watcher.BackgroundReconciled += Observed;
                try
                {
                    watcher.SignalForReconciliation();
                    await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Dispatcher.UIThread.RunJobs();
                }
                finally { watcher.BackgroundReconciled -= Observed; }
            }
            await ConfirmScanAsync(scan => scan.Documents.Any(x => x.RelativePath == "incoming.md" && x.Content == "[incoming](note.md)"));
            preview = new MarkdownImpactDialog(modules.Document, draft);
            preview.Show(window);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(preview.GetVisualDescendants().OfType<ComboBox>()).SelectedIndex = 1;
            var calculate = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Vorschau berechnen"));
            bool ShowsCount(int count) => preview.GetVisualDescendants().OfType<TextBlock>().Any(b =>
                b.Text?.Contains($"Geänderte Links und Rückverweise: {count} (", StringComparison.Ordinal) == true);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => calculate.IsEnabled && ShowsCount(1));
            Assert.Null(await Task.Run(() => modules.Document.InspectImpactAsync(draft, MarkdownFileImpactKind.Delete, null, default)));
            await ConfirmScanAsync(scan => scan.Documents.Any(x => x.RelativePath == "incoming.md" && x.Content == "[incoming](note.md)"));
            Assert.True(ShowsCount(1)); // identical complete rescan must not discard current evidence

            const string replacement = "replacementwithoutlink";
            await File.WriteAllTextAsync(origin, replacement);
            await ConfirmScanAsync(scan => scan.Documents.Any(x => x.RelativePath == "incoming.md" && x.Content == replacement));
            Assert.False(ShowsCount(1)); // original document unchanged, other file's backlink is gone
            Assert.Contains(preview.GetVisualDescendants().OfType<TextBlock>(), b =>
                b.Text?.Contains("Bitte Vorschau neu berechnen", StringComparison.Ordinal) == true);
            Assert.Null(draft.ObservedConflict);
            Assert.True(draft.IsDirty);
            Assert.Equal(authored, draft.Source);
            Assert.Equal(original, await File.ReadAllTextAsync(target));
            Assert.Equal("incoming.md", Assert.Single(await owner.Session!.SearchAsync(owner.Session.Id, replacement, 10, [grant.SourceId], default)).RelativePath);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => calculate.IsEnabled && ShowsCount(0));
            Assert.True(draft.IsDirty);
        }
        finally
        {
            preview?.Close();
            if (modules.Document.HasEditorDraft && await modules.Document.OpenEditorDraftAsync() is { } draft)
                modules.Document.ReleaseEditorDraft(draft, explicitlyDiscarded: true);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            root.Delete(true);
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(10, limit.Token);
        Dispatcher.UIThread.RunJobs();
    }
}
