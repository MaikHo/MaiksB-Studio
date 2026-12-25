using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Styling;
using Avalonia.VisualTree;
using AvaloniaEdit;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class DocumentEditorOpeningHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task RealDocumentButtonOpensWritableDraftAndRequiresExplicitDiscard()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-shell-");
        var workspace = root.CreateSubdirectory("workspace").FullName;
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        const string text = "## unverändert\r\n**Text**\n[Link](a.md)";
        await File.WriteAllTextAsync(path, text);
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.RequestedThemeVariant = ThemeVariant.Dark;
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await OpenDocument(modules.Browser, modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var button = view.FindControl<Button>("OpenMarkdownDraftButton")!;
            var copyPath = Path.Combine(root.FullName, "copy.md");
            view.DraftCopyPickerFactory = _ => new DraftPicker(copyPath);
            Assert.False(button.IsEnabled);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await OpenDocument(modules.Browser, modules.Document);
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsEnabled);
            Assert.Equal("Markdown-Entwurf öffnen", button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            Assert.True(dialog.IsVisible);
            Assert.Equal(ThemeVariant.Dark, dialog.ActualThemeVariant);
            var editor = Assert.Single(dialog.GetVisualDescendants().OfType<TextEditor>());
            Assert.Equal(text, editor.Text);
            Assert.False(editor.IsReadOnly);
            Assert.True(editor.TextArea.Focus());
            editor.CaretOffset = 0;
            dialog.KeyTextInput("!");
            Assert.Equal("!" + text, editor.Text);
            Assert.Equal(text, await File.ReadAllTextAsync(path));
            var copyButton = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Neue Kopie speichern…"));
            Assert.True(copyButton.IsEnabled);
            Assert.False(Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Speichern (Original)")).IsEnabled);
            copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => File.Exists(copyPath) && copyButton.IsEnabled);
            Assert.Equal("!" + text, await File.ReadAllTextAsync(copyPath));
            Assert.Equal(text, await File.ReadAllTextAsync(path));
            Assert.True(Assert.IsType<MarkdownDraftViewModel>(Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>()).DataContext).IsDirty);
            // The very same admission is invoked before the native App shutdown coordinator.
            Assert.False(window.TryAdmitEditorShutdown());
            Dispatcher.UIThread.RunJobs();
            Assert.True(dialog.IsVisible);
            Assert.True(modules.Document.Operations.IsActive);
            window.Close();
            Assert.True(window.IsVisible);
            Assert.True(modules.Document.Operations.IsActive);
            dialog.Close();
            Assert.True(dialog.IsVisible); // Dirty close must not silently dismiss the draft.
            var keep = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Weiter bearbeiten"));
            keep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("!" + text, editor.Text);
            dialog.Close();
            var discard = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Entwurf ausdrücklich verwerfen"));
            discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => !dialog.IsVisible && modules.Document.CanOpenEditorDraft);
            Assert.True(window.TryAdmitEditorShutdown());
            Assert.Equal(text, await File.ReadAllTextAsync(path));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<MarkdownDraftDialog>().ToArray())
            {
                dialog.Close();
                if (dialog.IsVisible) dialog.GetVisualDescendants().OfType<Button>()
                    .Single(b => Equals(b.Content, "Entwurf ausdrücklich verwerfen")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task GrantDowngradeHidesDirtyDraftWithoutSilentlyDiscardingIt()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-freeze-");
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        await File.WriteAllTextAsync(path, "# old");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await OpenDocument(modules.Browser, modules.Document);
            var draft = Assert.IsType<MarkdownDraftViewModel>(await modules.Document.OpenEditorDraftAsync());
            Assert.True(draft.TryUpdateSource("# changed"));
            Assert.True(draft.IsDirty);
            Assert.False(modules.Document.ReleaseEditorDraft(draft, explicitlyDiscarded: false));
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            Assert.False(draft.IsAuthorized);
            Assert.False(draft.CanEdit);
            Assert.Equal(string.Empty, draft.Source);
            Assert.Null(draft.Preview);
            Assert.True(draft.IsDirty);
            Assert.False(draft.TryUpdateSource("new"));
            Assert.False(modules.Document.ReleaseEditorDraft(draft, explicitlyDiscarded: false));
            Assert.Same(draft, await modules.Document.OpenEditorDraftAsync());
            Assert.Equal(string.Empty, draft.Source);
            Assert.True(modules.Document.ReleaseEditorDraft(draft, explicitlyDiscarded: true));
            Assert.Equal("# old", await File.ReadAllTextAsync(path));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            root.Delete(true);
        }
    }

    private sealed class DraftPicker(string path) : IMarkdownNoteSaveFilePicker
    {
        public MarkdownNoteFilePickerOperation PickFileAsync(string title, CancellationToken cancellationToken) =>
            new(Task.FromResult<string?>(path));
    }

    private static async Task OpenDocument(SourceBrowserViewModel browser, DocumentViewModel document)
    {
        await WaitUntil(() => browser.Candidates.Any(c => c.RelativePath == "note.md"));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(document);
        var candidate = Assert.Single(browser.Candidates, c => c.RelativePath == "note.md");
        browser.SelectedCandidate = candidate;
        await browser.OpenDocumentCommand.Execute(candidate).ToTask().WaitAsync(TimeSpan.FromSeconds(10));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(document);
        Assert.Equal(candidate.RelativePath, document.SelectedDocument?.RelativePath);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(10, limit.Token);
        Dispatcher.UIThread.RunJobs();
    }
}
