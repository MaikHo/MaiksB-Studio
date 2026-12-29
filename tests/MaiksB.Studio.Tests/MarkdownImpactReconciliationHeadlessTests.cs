using System.Reactive.Threading.Tasks;
using ReactiveUI;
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

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedFolderPreviewShowsScannedTextAndBookmarkWithoutChangingFiles(bool externallyChanged)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-impact-mixed-");
        var source = root.CreateSubdirectory("source");
        var notes = source.CreateSubdirectory("notes");
        var target = Path.Combine(notes.FullName, "note.md");
        var plain = Path.Combine(notes.FullName, "plain.TXT");
        var incoming = Path.Combine(source.FullName, "incoming.md");
        const string markdown = "## original";
        const string text = "[literal](note.md)";
        await File.WriteAllTextAsync(target, markdown);
        await File.WriteAllTextAsync(plain, text);
        await File.WriteAllTextAsync(incoming, "[actual](notes/plain.TXT)");
        var modules = WorkspaceViewModelFixture.Create();
        var manager = modules.SourceManager;
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, manager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        MarkdownImpactDialog? preview = null;
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            using var picker = manager.PickFolder.RegisterHandler(context =>
                context.SetOutput(new FolderPickerOperation(Task.FromResult<string?>(source.FullName))));
            await manager.ImportTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            manager.SelectedSource = Assert.Single(manager.Sources);
            Assert.Equal(SourceFormats.MarkdownAndText, Assert.Single(manager.Sources).Formats);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            await manager.PrepareAccessModeCommand.Execute().ToTask();
            await manager.ConfirmAccessModeCommand.Execute().ToTask();
            Assert.Equal(SourceAccessMode.ReadWrite, Assert.Single(manager.Sources).AccessMode);
            await Until(() => modules.Browser.Candidates.Any(c => c.RelativePath == "notes/plain.TXT"));
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

            async Task OpenAsync(string path)
            {
                var candidate = Assert.Single(modules.Browser.Candidates, c => c.RelativePath == path);
                modules.Browser.SelectedCandidate = candidate;
                await modules.Browser.OpenDocumentCommand.Execute(candidate).ToTask().WaitAsync(TimeSpan.FromSeconds(10));
                await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
                Assert.Equal(path, modules.Document.SelectedDocument?.RelativePath);
            }

            await OpenAsync("notes/plain.TXT");
            Assert.True(modules.Bookmarks.CanSave);
            await modules.Bookmarks.SaveCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("notes/plain.TXT", Assert.Single(modules.Bookmarks.Items).RelativePath);
            Assert.False(modules.Document.CanOpenEditorDraft);
            var actualText = externallyChanged ? text + " externally changed" : text;
            if (externallyChanged) await File.WriteAllTextAsync(plain, actualText);
            await OpenAsync("notes/note.md");
            var draft = Assert.IsType<MarkdownDraftViewModel>(await modules.Document.OpenEditorDraftAsync());
            preview = new MarkdownImpactDialog(modules.Document, draft);
            preview.Show(window);
            Dispatcher.UIThread.RunJobs();
            var folder = Assert.Single(preview.GetVisualDescendants().OfType<CheckBox>());
            folder.IsChecked = true;
            Assert.Single(preview.GetVisualDescendants().OfType<ComboBox>()).SelectedIndex = 1;
            var calculate = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Vorschau berechnen"));
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => calculate.IsEnabled);
            var result = Assert.Single(preview.GetVisualDescendants().OfType<TextBlock>(), b =>
                b.Text?.Contains("Geänderte Links und Rückverweise:", StringComparison.Ordinal) == true);
            Assert.Contains("Betroffene Dateien im Scan: 2", result.Text);
            Assert.Contains("notes/plain.TXT → –", result.Text);
            Assert.Contains("Betroffene Lesezeichen: 1", result.Text);
            Assert.Contains("notes/plain.TXT ·", result.Text);
            if (externallyChanged)
            {
                Assert.Contains("Nicht bestätigte angezeigte Lesezeichen: 1", result.Text);
                Assert.Contains("(Pfad oder Revision nicht bestätigt)", result.Text);
            }
            else
            {
                Assert.DoesNotContain("Nicht bestätigte angezeigte Lesezeichen:", result.Text);
                Assert.DoesNotContain("(Pfad oder Revision nicht bestätigt)", result.Text);
            }
            Assert.Contains("Andere Quellen sowie wörtliche Referenzen in Lernpfaden, Rechercheexperimenten und Gesprächen sind nicht ausgewertet.", result.Text);
            Assert.Contains("Geänderte Links und Rückverweise: 1", result.Text);
            Assert.Contains("incoming.md", result.Text);
            Assert.Equal(markdown, await File.ReadAllTextAsync(target));
            Assert.Equal(actualText, await File.ReadAllTextAsync(plain));
            Assert.True(File.Exists(incoming));
            Assert.Equal("notes/plain.TXT", Assert.Single(modules.Bookmarks.Items).RelativePath);
        }
        finally
        {
            preview?.Close();
            if (modules.Document.HasEditorDraft && await modules.Document.OpenEditorDraftAsync() is { } draft)
                modules.Document.ReleaseEditorDraft(draft, explicitlyDiscarded: true);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await manager.DisposeWatchersAsync();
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
