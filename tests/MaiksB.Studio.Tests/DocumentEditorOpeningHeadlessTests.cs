using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.Styling;
using Avalonia.VisualTree;
using AvaloniaEdit;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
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
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(source, "notes")).FullName, "note.md");
        const string text = "## unverändert\r\n**Text**\n[Link](a.md)\n[Abschnitt](note.md#heading) [Kodiert](note%2Emd) [Extern](https://example.invalid/path)";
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
            await OpenDocument(modules.Browser, modules.Document, "notes/note.md");
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var button = view.FindControl<Button>("OpenMarkdownDraftButton")!;
            var copyPath = Path.Combine(root.FullName, "copy.md");
            view.DraftCopyPickerFactory = _ => new DraftPicker(copyPath);
            Assert.False(button.IsEnabled);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await OpenDocument(modules.Browser, modules.Document, "notes/note.md");
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsEnabled);
            Assert.Equal("Markdown-Entwurf öffnen", Assert.IsType<TextBlock>(button.Content).Text);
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
            var draft = Assert.IsType<MarkdownDraftViewModel>(Assert.Single(dialog.GetVisualDescendants()
                .OfType<MarkdownDraftView>()).DataContext);
            var notes = modules.Workspace.Presentation.CaptureOwner().Session!.Notes;
            var note = WorkspaceNote.Create("private-note-body");
            await notes.CreateNoteAsync(note);
            Assert.True(BookmarkReference.TryCapture(draft.Snapshot!.Identity, out var reference));
            Assert.True(await notes.UpdateNoteAsync(note.WithSourceReference(reference), note));
            var impact = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Auswirkungen prüfen…"));
            impact.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => dialog.OwnedWindows.OfType<MarkdownImpactDialog>().Any());
            var preview = Assert.Single(dialog.OwnedWindows.OfType<MarkdownImpactDialog>());
            var calculate = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Vorschau berechnen"));
            Assert.Single(preview.GetVisualDescendants().OfType<ComboBox>()).SelectedIndex = 1;
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => calculate.IsEnabled);
            Assert.Contains(preview.GetVisualDescendants().OfType<TextBlock>(), block =>
                block.Text?.Contains("ungespeicherten Änderungen", StringComparison.Ordinal) == true);
            Assert.Contains(preview.GetVisualDescendants().OfType<TextBlock>(), block =>
                block.Text?.Contains("Nicht ausgewertete Markdown-Linkziele im Scan: 3", StringComparison.Ordinal) == true &&
                !block.Text.Contains("https://example.invalid/path", StringComparison.Ordinal));
            Assert.Contains(preview.GetVisualDescendants().OfType<TextBlock>(), block =>
                block.Text?.Contains("Aktuelle Notizreferenzen: 1", StringComparison.Ordinal) == true &&
                block.Text.Contains($"notes/note.md · {reference!.Revision}", StringComparison.Ordinal) &&
                !block.Text.Contains(note.Content, StringComparison.Ordinal));
            var folder = Assert.Single(preview.GetVisualDescendants().OfType<CheckBox>());
            Assert.Equal("Gesamten Ordner prüfen: notes", folder.Content);
            folder.IsChecked = true;
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => calculate.IsEnabled);
            Assert.Contains(preview.GetVisualDescendants().OfType<TextBlock>(), block =>
                block.Text?.Contains("notes/note.md → –", StringComparison.Ordinal) == true);
            Assert.Single(preview.GetVisualDescendants().OfType<ComboBox>()).SelectedIndex = 0;
            Assert.Single(preview.GetVisualDescendants().OfType<TextBox>(), box =>
                box.Watermark == "Relativer Zielordner, z. B. Archiv/Notizen").Text = "archive";
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => calculate.IsEnabled);
            Assert.Contains(preview.GetVisualDescendants().OfType<TextBlock>(), block =>
                block.Text?.Contains("notes/note.md → archive/note.md", StringComparison.Ordinal) == true &&
                block.Text.Contains("Aktuelle Notizreferenzen: 1", StringComparison.Ordinal));
            Assert.Equal(reference, (await notes.GetNoteAsync(note.Id))!.SourceReference);
            Assert.False(Directory.Exists(Path.Combine(source, "archive")));
            Assert.Equal("!" + text, editor.Text);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            preview.Close();
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            // Reopen the same hypothetical preview in English, not a second source or a mutation.
            draft.Language = UiLanguage.English;
            var englishPreview = new MarkdownImpactDialog(modules.Document, draft);
            try
            {
                englishPreview.Show(dialog);
                Dispatcher.UIThread.RunJobs();
                var englishCalculate = Assert.Single(englishPreview.GetVisualDescendants().OfType<Button>(),
                    b => Equals(b.Content, "Calculate preview"));
                Assert.Single(englishPreview.GetVisualDescendants().OfType<ComboBox>()).SelectedIndex = 1;
                englishCalculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntil(() => englishCalculate.IsEnabled);
                Assert.Contains(englishPreview.GetVisualDescendants().OfType<TextBlock>(), block =>
                    block.Text?.Contains("Unexamined Markdown link targets in scan: 3", StringComparison.Ordinal) == true &&
                    !block.Text.Contains("https://example.invalid/path", StringComparison.Ordinal));
            }
            finally
            {
                englishPreview.Close();
                draft.Language = UiLanguage.Deutsch;
            }
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            Assert.Equal(text, await File.ReadAllTextAsync(path));
            var copyButton = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Neue Kopie speichern…"));
            Assert.True(copyButton.IsEnabled);
            Assert.Equal(UnixMarkdownTarget.IsSupported, Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Speichern (Original)")).IsEnabled);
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

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(false, "\n", "\n")]
    [InlineData(true, "\n", "\n")]
    [InlineData(false, "\r\n", "\r\n")]
    [InlineData(true, "\r\n", "\r\n")]
    [InlineData(false, "\r\n", "\n")]
    [InlineData(true, "\r\n", "\n")]
    public async Task SeparateCopyPreservesRawEditorBytesAndOriginal(bool bom, string firstEol, string secondEol)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-bytes-");
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        var copyPath = Path.Combine(root.FullName, "copy.md");
        var raw = $"## Größe{firstEol}:::unknown{secondEol}[Link](a.md) 😀 e\u0301\t";
        byte[] Bytes(string value) => (bom ? new byte[] { 0xEF, 0xBB, 0xBF } : Array.Empty<byte>())
            .Concat(System.Text.Encoding.UTF8.GetBytes(value)).ToArray();
        var originalBytes = Bytes(raw);
        await File.WriteAllBytesAsync(path, originalBytes);
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await OpenDocument(modules.Browser, modules.Document);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await OpenDocument(modules.Browser, modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            view.DraftCopyPickerFactory = _ => new DraftPicker(copyPath);
            view.FindControl<Button>("OpenMarkdownDraftButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var draftView = Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>());
            var draft = Assert.IsType<MarkdownDraftViewModel>(draftView.DataContext);
            var editor = Assert.Single(draftView.GetVisualDescendants().OfType<TextEditor>());
            Assert.Equal(raw, editor.Text);
            Assert.Equal(bom, draft.Snapshot!.HasUtf8Bom);
            Assert.False(draft.IsDirty);
            Assert.True(editor.TextArea.Focus());
            editor.CaretOffset = 0;
            const string edit = "新📝 ";
            dialog.KeyTextInput(edit);
            var authored = edit + raw;
            Assert.Equal(authored, editor.Text);
            Assert.Equal(authored, draft.Source);
            Assert.True(draft.IsDirty);
            draftView.FindControl<Button>("PreviewMode")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            draftView.FindControl<Button>("SplitMode")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(authored, editor.Text);
            Assert.Equal(authored, draft.Source);
            Assert.Equal(UnixMarkdownTarget.IsSupported, Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Speichern (Original)")).IsEnabled);
            var copy = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Neue Kopie speichern…"));
            Assert.True(copy.IsEnabled);
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => copy.IsEnabled);
            if (OperatingSystem.IsWindows())
            {
                Assert.False(File.Exists(copyPath));
                Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), b =>
                    b.Text?.Contains("unterstützt diese sichere Kopie nicht", StringComparison.Ordinal) == true);
            }
            else
            {
                Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), b =>
                    b.Text?.StartsWith("Kopie gespeichert.", StringComparison.Ordinal) == true);
                Assert.Equal(Bytes(authored), await File.ReadAllBytesAsync(copyPath));
            }
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(path));
            Assert.True(draft.IsDirty);
            Assert.Equal(authored, editor.Text);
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
    public async Task OriginalCheckDetectsSameTextReplacementWithoutSavingOrDiscardingDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-original-check-");
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        const string original = "# Originalprüfmarker";
        const string authored = "# Ungespeichert";
        await File.WriteAllTextAsync(path, original);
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
            window.FindControl<DocumentView>("DocumentView")!.FindControl<Button>("OpenMarkdownDraftButton")!
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var draft = Assert.IsType<MarkdownDraftViewModel>(Assert.Single(dialog.GetVisualDescendants()
                .OfType<MarkdownDraftView>()).DataContext);
            Assert.True(draft.TryUpdateSource(authored));
            var check = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Originalzustand prüfen"));
            Assert.True(check.IsEnabled);
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => check.IsEnabled);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), b =>
                b.Text?.Contains("Keine Schreibfreigabe", StringComparison.Ordinal) == true);
            Assert.Null(draft.ObservedConflict);
            // An atomic external replacement with equal text leaves the search revision unchanged.
            // If native identity is not supported, exercise a byte change instead.
            var replacement = Path.Combine(source, "replacement.tmp");
            if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                System.Runtime.InteropServices.Architecture.X64 ||
                OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture is
                    System.Runtime.InteropServices.Architecture.X64 or System.Runtime.InteropServices.Architecture.Arm64)
                Assert.NotNull(draft.Snapshot!.NativeIdentity);
            var external = draft.Snapshot!.NativeIdentity is null ? original + "!" : original;
            await File.WriteAllTextAsync(replacement, external);
            File.Move(replacement, path, overwrite: true);
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => check.IsEnabled && draft.ObservedConflict == SourceRevisionDifferenceKind.Changed);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), b =>
                b.Text?.Contains("Originalzustand stimmt nicht mehr überein", StringComparison.Ordinal) == true);
            Assert.Equal(external, await File.ReadAllTextAsync(path));
            Assert.True(draft.IsDirty);
            Assert.Equal(authored, draft.Source);
            Assert.False(Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Speichern (Original)")).IsEnabled);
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

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OriginalCheckDoesNotPublishMatchAfterNewerReconciliation(bool conflict)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-stale-original-");
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        await File.WriteAllTextAsync(path, "# original");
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
            var dialog = new MarkdownDraftDialog(draft, modules.Document);
            dialog.Show(window);
            Dispatcher.UIThread.RunJobs();
            var check = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Originalzustand prüfen"));
            Assert.True(draft.TryUpdateSource("# edited"));
            bool HasMatch() => dialog.GetVisualDescendants().OfType<TextBlock>().Any(b =>
                b.Text?.Contains("Keine Schreibfreigabe", StringComparison.Ordinal) == true);
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => check.IsEnabled);
            Assert.True(HasMatch());

            // Operation completion raises the owner property synchronously before the
            // awaiting dialog can publish the old positive result.
            var notified = false;
            void AfterCheck(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (notified || args.PropertyName != nameof(DocumentViewModel.CanOpenEditorDraft) ||
                    !modules.Document.CanCheckEditorOriginal(draft)) return;
                notified = true;
                draft.ObserveReconciliation(conflict ? SourceRevisionDifferenceKind.Changed : null, conflict);
            }
            modules.Document.PropertyChanged += AfterCheck;
            try
            {
                check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntil(() => check.IsEnabled);
            }
            finally { modules.Document.PropertyChanged -= AfterCheck; }
            Assert.True(notified);
            Assert.False(HasMatch());
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), b =>
                b.Text?.Contains("Originalzustand erneut prüfen", StringComparison.Ordinal) == true);
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => check.IsEnabled);
            Assert.True(HasMatch());
            Assert.Equal(conflict ? SourceRevisionDifferenceKind.Changed : (SourceRevisionDifferenceKind?)null,
                draft.ObservedConflict);
            Assert.Equal(!conflict, draft.ReconciliationUnconfirmed);
            Assert.True(draft.IsDirty);
            Assert.Equal("# edited", draft.Source);
            Assert.Equal(!conflict && UnixMarkdownTarget.IsSupported, Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Speichern (Original)")).IsEnabled);
            Assert.Equal("# original", await File.ReadAllTextAsync(path));
            draft.ObserveReconciliation(null, false);
            Assert.False(HasMatch());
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
            Assert.Null(await modules.Document.InspectImpactAsync(draft, MarkdownFileImpactKind.Delete, null, default));
            Assert.False(draft.IsAuthorized);
            Assert.False(draft.CanEdit);
            Assert.Equal(MarkdownSavePreparationDisposition.NotAuthorized, await modules.Document.CheckEditorOriginalAsync(draft));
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

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImpactDropsLateResultAndAllowsExplicitRetry(bool conflict)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-impact-");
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
            var preview = new MarkdownImpactDialog(modules.Document, draft);
            preview.Show(window);
            Dispatcher.UIThread.RunJobs();
            var calculate = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Vorschau berechnen"));
            Assert.Single(preview.GetVisualDescendants().OfType<ComboBox>()).SelectedIndex = 1;
            void Notify() => draft.ObserveReconciliation(conflict ? SourceRevisionDifferenceKind.Changed : null, conflict);
            bool HasResult() => preview.GetVisualDescendants().OfType<TextBlock>().Any(block =>
                block.Text?.Contains("Betroffene Lesezeichen", StringComparison.Ordinal) == true);

            // Re-enter synchronously after the read completes, just before the dialog publishes its result.
            var notified = false;
            void BeforePublication(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs args)
            {
                if (args.Property != Button.IsEnabledProperty || !calculate.IsEnabled) return;
                notified = true;
                Notify();
            }
            calculate.PropertyChanged += BeforePublication;
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => calculate.IsEnabled);
            calculate.PropertyChanged -= BeforePublication;
            Assert.True(notified);
            Assert.False(HasResult());

            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => calculate.IsEnabled);
            Assert.True(HasResult());
            Notify();
            Assert.False(HasResult());
            preview.Close();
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

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ImpactCannotFollowDraftIntoAnotherWorkspace()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-impact-");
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
            var preview = await modules.Document.InspectImpactAsync(draft, MarkdownFileImpactKind.Relocate, "other.md", default);
            Assert.Equal(MarkdownFileImpactStatus.Observed, preview?.Status);
            await modules.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("other-workspace").FullName);
            Assert.NotEqual(draft.Snapshot!.Identity.WorkspaceId, modules.Workspace.Presentation.CaptureOwner().Session!.Id);
            Assert.Null(await modules.Document.InspectImpactAsync(draft, MarkdownFileImpactKind.Relocate, "other.md", default));
            Assert.False(File.Exists(Path.Combine(source, "other.md")));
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

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ExternalFolderMoveWithEqualBytesRemainsMissingUntilExplicitlyReopened()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-folder-move-");
        var source = root.CreateSubdirectory("source").FullName;
        var oldFolder = Directory.CreateDirectory(Path.Combine(source, "notes")).FullName;
        var newFolder = Path.Combine(source, "archive");
        var file = Path.Combine(oldFolder, "note.md");
        const string original = "# Originalmovemarker";
        const string authored = "# Unsavedmovemarker";
        await File.WriteAllTextAsync(file, original);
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
            await OpenDocument(modules.Browser, modules.Document, "notes/note.md");
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var button = view.FindControl<Button>("OpenMarkdownDraftButton")!;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var draftView = Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>());
            var draft = Assert.IsType<MarkdownDraftViewModel>(draftView.DataContext);
            var originalIdentity = draft.Snapshot!.Identity;
            Assert.True(draft.TryUpdateSource(authored));
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var session = owner.Session!;
            var grant = Assert.Single(modules.SourceManager.Sources);
            var watcher = Assert.IsType<MarkdownSourceReconciler>(owner.Resources!.GetReconciler(grant.SourceId));

            Directory.Move(oldFolder, newFolder); // external synthetic change, not a B-Studio mutation
            watcher.SignalForReconciliation(); // deterministic bounded catch-up; no native event delivery assertion
            await WaitUntil(() => draft.ObservedConflict == SourceRevisionDifferenceKind.Missing &&
                !draft.ReconciliationUnconfirmed);
            Assert.Contains("fehlt", draftView.FindControl<TextBlock>("OriginalConflictStatus")!.Text);
            Assert.Equal(originalIdentity, draft.Snapshot!.Identity);
            Assert.Equal(authored, draft.Source);
            Assert.True(draft.IsDirty);
            Assert.False(Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Speichern (Original)")).IsEnabled);
            Assert.False(File.Exists(file));
            Assert.Equal(original, await File.ReadAllTextAsync(Path.Combine(newFolder, "note.md")));
            var moved = Assert.Single(await session.SearchAsync(session.Id, "Originalmovemarker", 10, [grant.SourceId], default));
            Assert.Equal(Path.Combine("archive", "note.md"), moved.RelativePath);
            Assert.Equal(originalIdentity.Revision, moved.Revision);
            Assert.Empty(await session.SearchAsync(session.Id, "Unsavedmovemarker", 10, [grant.SourceId], default));
            Assert.Null(await modules.Document.InspectImpactAsync(draft, MarkdownFileImpactKind.Delete, null, default));

            // Only conscious discard and a new explicit explorer open can replace the old draft.
            dialog.Close();
            Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b =>
                Equals(b.Content, "Entwurf ausdrücklich verwerfen")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => !dialog.IsVisible && !modules.Document.HasEditorDraft);
            await modules.Browser.BrowseSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            await OpenDocument(modules.Browser, modules.Document, "archive/note.md");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var reopened = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>(), item => item.IsVisible);
            var fresh = Assert.IsType<MarkdownDraftViewModel>(Assert.Single(reopened.GetVisualDescendants()
                .OfType<MarkdownDraftView>()).DataContext);
            Assert.NotSame(draft, fresh);
            Assert.Equal("archive/note.md", fresh.Snapshot!.Identity.RelativePath);
            Assert.Equal(original, fresh.Source);
            Assert.False(fresh.IsDirty);
            Assert.Null(fresh.ObservedConflict);
            reopened.Close();
            await WaitUntil(() => !reopened.IsVisible && !modules.Document.HasEditorDraft);
            Assert.Equal(original, await File.ReadAllTextAsync(Path.Combine(newFolder, "note.md")));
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
    public async Task WatcherReconciliationShowsConflictAndFailureWithoutReplacingDirtyDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-editor-external-");
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        const string original = "# Originalmarker";
        const string external = "# Externalmarker";
        const string authored = "# Authoredmarker";
        await File.WriteAllTextAsync(path, original);
        var scanner = new MaiksB.Studio.Infrastructure.Sources.MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 64));
        var modules = WorkspaceViewModelFixture.Create(scanner: scanner);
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
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var copyPath = Path.Combine(root.FullName, "copy-after-conflict.md");
            view.DraftCopyPickerFactory = _ => new DraftPicker(copyPath);
            view.FindControl<Button>("OpenMarkdownDraftButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var draftView = Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>());
            var draft = Assert.IsType<MarkdownDraftViewModel>(draftView.DataContext);
            var warning = draftView.FindControl<TextBlock>("OriginalConflictStatus")!;
            var sourceManagerView = window.FindControl<SourceManagerView>("SourceManagerView")!;
            var backgroundStatus = sourceManagerView.FindControl<TextBlock>("BackgroundIndexStatus")!;
            Assert.True(draft.TryUpdateSource(authored));
            var session = modules.Workspace.Presentation.CaptureOwner().Session!;
            var grant = Assert.Single(modules.SourceManager.Sources);
            Assert.Null(draft.ObservedConflict);
            var oversized = Path.Combine(source, "oversized.md");
            await File.WriteAllTextAsync(oversized, new string('x', 100));
            await WaitUntil(() => draft.ReconciliationUnconfirmed && warning.IsVisible);
            Assert.Contains("nicht bestätigt", warning.Text);
            await WaitUntil(() => backgroundStatus.Text?.Contains("Suchstand kann veraltet sein", StringComparison.Ordinal) == true);
            Assert.Null(draft.ObservedConflict);
            Assert.Single(await session.SearchAsync(session.Id, "Originalmarker", 10, [grant.SourceId], default));

            // The modal draft must offer a retry without requiring the dirty text to be discarded.
            var retry = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Abgleich erneut anfordern"));
            Assert.True(retry.IsVisible);
            Assert.True(retry.IsEnabled);
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var watcher = Assert.IsType<MarkdownSourceReconciler>(owner.Resources!.GetReconciler(grant.SourceId));
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Observed(BackgroundReconciliationNotice notice)
            {
                if (notice.Result.Disposition != SourceReconciliationDisposition.Indexed) completed.TrySetResult();
            }
            watcher.BackgroundReconciled += Observed;
            try
            {
                retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(retry.IsEnabled);
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await WaitUntil(() => retry.IsEnabled);
                Assert.True(draft.ReconciliationUnconfirmed);
                Assert.Equal(authored, draft.Source);
                Assert.True(draft.IsDirty);
                Assert.Equal(original, await File.ReadAllTextAsync(path));
            }
            finally { watcher.BackgroundReconciled -= Observed; }

            await File.WriteAllTextAsync(path, external);
            File.Delete(oversized);
            await WaitUntil(() => draft.ObservedConflict == SourceRevisionDifferenceKind.Changed && !draft.ReconciliationUnconfirmed);
            Assert.Null(await modules.Document.InspectImpactAsync(draft, MarkdownFileImpactKind.Delete, null, default));
            Assert.Contains("Konflikt", warning.Text);
            Assert.False(retry.IsVisible);
            Assert.Contains("im Explorer erneut öffnen", warning.Text);
            draft.Language = UiLanguage.English;
            Assert.Contains("reopen the file in the explorer", warning.Text);
            draft.Language = UiLanguage.Deutsch;
            await WaitUntil(() => backgroundStatus.Text?.Contains("keine Live-Aktualitätsgarantie", StringComparison.Ordinal) == true);
            Assert.Equal(authored, draft.Source);
            Assert.Equal(authored, Assert.Single(dialog.GetVisualDescendants().OfType<TextEditor>()).Text);
            Assert.True(draft.IsDirty);
            Assert.Empty(await session.SearchAsync(session.Id, "Originalmarker", 10, [grant.SourceId], default));
            Assert.Single(await session.SearchAsync(session.Id, "Externalmarker", 10, [grant.SourceId], default));
            Assert.Empty(await session.SearchAsync(session.Id, "Authoredmarker", 10, [grant.SourceId], default));

            // The real dialog still offers a deliberate, separate new copy after confirmed external changes.
            // On supported Unix it must leave the external revision, pending draft and FTS unchanged.
            var copyButton = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Neue Kopie speichern…"));
            var originalSave = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Speichern (Original)"));
            Assert.False(originalSave.IsEnabled);
            if (UnixMarkdownTarget.IsSupported)
            {
                Assert.True(copyButton.IsEnabled);
                copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntil(() => File.Exists(copyPath) && copyButton.IsEnabled);
                Assert.Equal(authored, await File.ReadAllTextAsync(copyPath));
                Assert.Equal(external, await File.ReadAllTextAsync(path));
                Assert.True(draft.IsDirty);
                Assert.Equal(SourceRevisionDifferenceKind.Changed, draft.ObservedConflict);
                Assert.Single(await session.SearchAsync(session.Id, "Externalmarker", 10, [grant.SourceId], default));
                Assert.Empty(await session.SearchAsync(session.Id, "Authoredmarker", 10, [grant.SourceId], default));

                // Explicit choice of a new source-internal destination must not become a hidden create action.
                copyPath = Path.Combine(source, "forbidden-copy.md");
                copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntil(() => copyButton.IsEnabled && dialog.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text?.Contains("außerhalb verwalteter Daten", StringComparison.Ordinal) == true));
                Assert.False(File.Exists(copyPath));
                Assert.Equal(external, await File.ReadAllTextAsync(path));
                Assert.True(draft.IsDirty);
            }

            // A subsequent equal text scan cannot silently clear the observed conflict.
            await File.WriteAllTextAsync(path, original);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!(await session.SearchAsync(session.Id, "Originalmarker", 10, [grant.SourceId], timeout.Token)).Any())
                await Task.Delay(20, timeout.Token);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SourceRevisionDifferenceKind.Changed, draft.ObservedConflict);
            Assert.Equal(authored, draft.Source);
            Assert.Equal(original, await File.ReadAllTextAsync(path));

            // A deleted original is a distinct confirmed conflict, not a rebinding.
            File.Delete(path);
            await WaitUntil(() => draft.ObservedConflict == SourceRevisionDifferenceKind.Missing);
            Assert.Contains("fehlt", warning.Text);
            Assert.Equal(authored, draft.Source);
            Assert.Empty(await session.SearchAsync(session.Id, "Originalmarker", 10, [grant.SourceId], default));
            if (UnixMarkdownTarget.IsSupported)
            {
                copyPath = Path.Combine(root.FullName, "copy-after-delete.md");
                Assert.True(copyButton.IsEnabled);
                copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntil(() => File.Exists(copyPath) && copyButton.IsEnabled);
                Assert.Equal(authored, await File.ReadAllTextAsync(copyPath));
                Assert.False(File.Exists(path)); // no recreation of the missing original
                Assert.False(originalSave.IsEnabled);
                Assert.Equal(SourceRevisionDifferenceKind.Missing, draft.ObservedConflict);
                Assert.True(draft.IsDirty);
                Assert.Empty(await session.SearchAsync(session.Id, "Authoredmarker", 10, [grant.SourceId], default));
            }

            // Explicitly reread through the existing browse boundary, never by rebinding the dirty draft.
            const string recreated = "# Recreatedmarker";
            await File.WriteAllTextAsync(path, recreated);
            await WaitUntil(() => draft.ObservedConflict == SourceRevisionDifferenceKind.Changed && !draft.ReconciliationUnconfirmed);
            Assert.Equal(authored, draft.Source);
            dialog.Close();
            Assert.True(dialog.IsVisible);
            Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Weiter bearbeiten"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(authored, draft.Source);
            dialog.Close();
            Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Entwurf ausdrücklich verwerfen"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => !dialog.IsVisible && !modules.Document.HasEditorDraft);
            Assert.False(draft.IsAuthorized);
            // Old selected revision is not silently rebound, including after the previous file disappeared.
            var openDraftButton = view.FindControl<Button>("OpenMarkdownDraftButton")!;
            openDraftButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => view.FindControl<TextBlock>("MarkdownDraftOpenStatus")!.Text?.Contains(
                "Quelle und Revision erneut prüfen", StringComparison.Ordinal) == true);
            Assert.False(modules.Document.HasEditorDraft);
            Assert.DoesNotContain(window.OwnedWindows.OfType<MarkdownDraftDialog>(), item => item.IsVisible);
            await modules.Browser.BrowseSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            await OpenDocument(modules.Browser, modules.Document);
            openDraftButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var reopened = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>(), item => item.IsVisible);
            var fresh = Assert.IsType<MarkdownDraftViewModel>(Assert.Single(reopened.GetVisualDescendants().OfType<MarkdownDraftView>()).DataContext);
            Assert.NotSame(draft, fresh);
            Assert.Equal(recreated, fresh.Source);
            Assert.Equal(recreated, Assert.Single(reopened.GetVisualDescendants().OfType<TextEditor>()).Text);
            Assert.False(fresh.IsDirty);
            Assert.Null(fresh.ObservedConflict);
            reopened.Close();
            await WaitUntil(() => !reopened.IsVisible && !modules.Document.HasEditorDraft);
            Assert.Equal(recreated, await File.ReadAllTextAsync(path));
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
    public async Task SourceManagerRejectsQueuedOldSourceAndOldWorkspaceIndexNotices()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-index-status-owner-");
        var first = root.CreateSubdirectory("first").FullName;
        var second = root.CreateSubdirectory("second").FullName;
        await File.WriteAllTextAsync(Path.Combine(first, "one.md"), "# one");
        await File.WriteAllTextAsync(Path.Combine(second, "two.md"), "# two");
        var scanner = new MarkdownSourceScanner();
        var notifiers = new Dictionary<string, TestReconciliationNotifications>();
        var factory = new WorkspaceResourcesFactory(scanner, (_, grant, _) =>
        {
            var notifier = new TestReconciliationNotifications();
            notifiers[grant.SourceId] = notifier;
            return notifier;
        });
        var modules = WorkspaceViewModelFixture.Create(scanner: scanner, resourcesFactory: factory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            await modules.SourceManager.ImportFolderAsync(first);
            await modules.SourceManager.ImportFolderAsync(second);
            var firstGrant = Assert.Single(modules.SourceManager.Sources, g => g.Root == first);
            var secondGrant = Assert.Single(modules.SourceManager.Sources, g => g.Root == second);
            var view = window.FindControl<SourceManagerView>("SourceManagerView")!;
            var status = view.FindControl<TextBlock>("BackgroundIndexStatus")!;
            modules.SourceManager.SelectedSource = firstGrant;
            Dispatcher.UIThread.RunJobs();
            var oldObserver = notifiers[firstGrant.SourceId].CaptureObservers();
            Assert.NotNull(oldObserver);
            modules.SourceManager.SelectedSource = secondGrant;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Noch kein", status.Text);
            // Simulates a callback that was already copied by a worker before subscription removal.
            oldObserver!(new(1, new(SourceReconciliationDisposition.IndexFailed)));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Noch kein", status.Text);

            var currentObserver = notifiers[secondGrant.SourceId].CaptureObservers();
            Assert.NotNull(currentObserver);
            currentObserver!(new(1, new(SourceReconciliationDisposition.IndexFailed)));
            await WaitUntil(() => status.Text?.Contains("Suchstand kann veraltet sein", StringComparison.Ordinal) == true);
            await modules.Workspace.ToggleLanguage.Execute().ToTask();
            Assert.Contains("search data may be stale", status.Text);
            await modules.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace2").FullName);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(modules.SourceManager.SelectedSource);
            currentObserver(new(2, new(SourceReconciliationDisposition.IndexFailed)));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, modules.SourceManager.BackgroundIndexStatus);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DraftRetryRejectsOlderNotificationsAndDoesNotSurviveGrantDowngrade()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-draft-retry-");
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        await File.WriteAllTextAsync(path, "# old");
        var scanner = new MarkdownSourceScanner();
        var notifiers = new Dictionary<string, TestReconciliationNotifications>();
        var factory = new WorkspaceResourcesFactory(scanner, (_, grant, _) =>
        {
            var notifier = new TestReconciliationNotifications(incrementGeneration: true);
            notifiers[grant.SourceId] = notifier;
            return notifier;
        });
        var modules = WorkspaceViewModelFixture.Create(scanner: scanner, resourcesFactory: factory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        MarkdownDraftDialog? dialog = null;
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
            Assert.True(draft.TryUpdateSource("# dirty"));
            dialog = new MarkdownDraftDialog(draft, modules.Document);
            dialog.Show(window);
            Dispatcher.UIThread.RunJobs();
            var retry = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Abgleich erneut anfordern"));
            var grant = Assert.Single(modules.SourceManager.Sources);
            var notifier = notifiers[grant.SourceId];
            var observe = notifier.CaptureObservers()!;
            var before = notifier.RequestCount;
            var failed = new SourceReconciliationResult(SourceReconciliationDisposition.IndexFailed);
            observe(new(before, failed));
            await WaitUntil(() => retry.IsVisible && retry.IsEnabled);
            draft.Language = UiLanguage.English;
            Assert.Equal("Request reconciliation again", retry.Content);
            Assert.False(await Task.Run(() => modules.Document.RetryDraftReconciliation(draft)));
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(before + 1, notifier.RequestCount);
            Assert.True(draft.ReconciliationRetryPending);
            Assert.False(retry.IsEnabled);
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(before + 1, notifier.RequestCount);
            observe(new(before, failed));
            Dispatcher.UIThread.RunJobs();
            Assert.True(draft.ReconciliationRetryPending);
            Assert.False(retry.IsEnabled);
            observe(new(before + 1, failed));
            await WaitUntil(() => retry.IsEnabled);
            Assert.False(draft.ReconciliationRetryPending);
            Assert.True(draft.ReconciliationUnconfirmed);
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(draft.ReconciliationRetryPending);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            Assert.False(draft.IsAuthorized);
            Assert.False(retry.IsVisible);
            Assert.False(draft.ReconciliationRetryPending);
            observe(new(before + 2, failed));
            Dispatcher.UIThread.RunJobs();
            Assert.False(modules.Document.RetryDraftReconciliation(draft));
            Assert.False(retry.IsVisible);
            Assert.True(draft.IsDirty);
            Assert.Equal("# old", await File.ReadAllTextAsync(path));
        }
        finally
        {
            if (dialog is not null)
            {
                dialog.Close();
                if (dialog.IsVisible) dialog.GetVisualDescendants().OfType<Button>()
                    .Single(b => Equals(b.Content, "Entwurf ausdrücklich verwerfen")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if (modules.Document.HasEditorDraft && await modules.Document.OpenEditorDraftAsync() is { } draft)
                modules.Document.ReleaseEditorDraft(draft, explicitlyDiscarded: true);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task OriginalSaveButtonPersistsRawTextAndRefreshesTheSameDraftAndIndex()
    {
        if (!UnixMarkdownTarget.IsSupported) return;
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-original-save-shell-");
        var workspace = root.CreateSubdirectory("workspace").FullName;
        var source = root.CreateSubdirectory("source").FullName;
        var path = Path.Combine(source, "note.md");
        const string original = "# Originalmarker\r\n**Grüße**";
        await File.WriteAllTextAsync(path, original);
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await OpenDocument(modules.Browser, modules.Document);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await OpenDocument(modules.Browser, modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var openButton = view.FindControl<Button>("OpenMarkdownDraftButton")!;
            await WaitUntil(() => openButton.IsEnabled);
            openButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var draftView = Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>());
            var draft = Assert.IsType<MarkdownDraftViewModel>(draftView.DataContext);
            var editor = Assert.Single(draftView.GetVisualDescendants().OfType<TextEditor>());
            var button = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Speichern (Original)"));
            Assert.False(button.IsEnabled);
            var prior = draft.Snapshot!.Identity;
            Assert.True(editor.TextArea.Focus());
            editor.Select(0, editor.Text.Length);
            const string first = "# Authoredmarker\r\n:::unknown 😀";
            dialog.KeyTextInput(first);
            Assert.Equal(first, draft.Source);
            await WaitUntil(() => button.IsEnabled);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => !draft.IsDirty);
            Assert.Equal(first, await File.ReadAllTextAsync(path));
            Assert.Equal(first, draft.Source);
            Assert.NotEqual(prior.Revision, draft.Snapshot!.Identity.Revision);
            Assert.Null(draft.ObservedConflict);
            Assert.True(draft.IsAuthorized);
            await WaitUntil(() => !draft.ReconciliationUnconfirmed);
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var session = owner.Session!;
            var grant = Assert.Single(modules.SourceManager.Sources);
            Assert.Empty(await session.SearchAsync(session.Id, "Originalmarker", 10, [grant.SourceId], default));
            Assert.Single(await session.SearchAsync(session.Id, "Authoredmarker", 10, [grant.SourceId], default));
            Assert.Equal(first, modules.Document.SelectedDocument?.Content);
            // Repeated save uses the new observed identity and revision, not the pre-save snapshot.
            editor.CaretOffset = editor.Text.Length;
            dialog.KeyTextInput(" Secondmarker");
            await WaitUntil(() => button.IsEnabled);
            dialog.KeyPress(Key.S, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.S, "s");
            await WaitUntil(() => !draft.IsDirty && !draft.ReconciliationUnconfirmed);
            Assert.Equal(first + " Secondmarker", await File.ReadAllTextAsync(path));
            Assert.Single(await session.SearchAsync(session.Id, "Secondmarker", 10, [grant.SourceId], default));
            Assert.Equal(2, Directory.GetFiles(workspace, "original.bin", SearchOption.AllDirectories).Length);
            dialog.Close();
            await WaitUntil(() => !dialog.IsVisible && !modules.Document.HasEditorDraft);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<MarkdownDraftDialog>().ToArray())
            {
                dialog.Close();
                Dispatcher.UIThread.RunJobs();
                var discard = dialog.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(b => Equals(b.Content, "Entwurf ausdrücklich verwerfen") && b.IsVisible);
                discard?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            window.Close();
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ConfirmedMoveFromImpactPreviewKeepsOldReferencesAndRefreshesIndex()
    {
        if (!UnixMarkdownTarget.IsSupported) return;
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-move-shell-");
        var workspace = root.CreateSubdirectory("workspace").FullName;
        var source = root.CreateSubdirectory("source").FullName;
        var origin = Path.Combine(source, "note.md");
        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(source, "archive")).FullName, "renamed.md");
        const string text = "# Relocationmarker";
        await File.WriteAllTextAsync(origin, text);
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await OpenDocument(modules.Browser, modules.Document);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await OpenDocument(modules.Browser, modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var open = view.FindControl<Button>("OpenMarkdownDraftButton")!;
            await WaitUntil(() => open.IsEnabled);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var draft = Assert.IsType<MarkdownDraftViewModel>(Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>()).DataContext);
            var oldIdentity = draft.Snapshot!.Identity;
            Assert.True(BookmarkReference.TryCapture(oldIdentity, out var reference));
            var session = modules.Workspace.Presentation.CaptureOwner().Session!;
            var note = WorkspaceNote.Create("unchanged reference");
            await session.Notes.CreateNoteAsync(note);
            Assert.True(await session.Notes.UpdateNoteAsync(note.WithSourceReference(reference), note));
            Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Auswirkungen prüfen…"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => dialog.OwnedWindows.OfType<MarkdownImpactDialog>().Any());
            var preview = Assert.Single(dialog.OwnedWindows.OfType<MarkdownImpactDialog>());
            var path = Assert.Single(preview.GetVisualDescendants().OfType<TextBox>(), box => box.Watermark == "Relativer Zielpfad, z. B. Archiv/Notiz.md");
            var calculate = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Vorschau berechnen"));
            var move = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Verschieben ausdrücklich bestätigen"));
            Assert.False(move.IsVisible);
            path.Text = "archive/renamed.md";
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => move.IsVisible && move.IsEnabled);
            Assert.True(File.Exists(origin));
            Assert.False(File.Exists(target));
            // A changed target invalidates explicit confirmation; recalculation is necessary.
            path.Text = "other.md";
            Assert.False(move.IsVisible);
            path.Text = "archive/renamed.md";
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => move.IsVisible && move.IsEnabled);
            move.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => preview.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text?.StartsWith("Verschoben nach", StringComparison.Ordinal) == true));
            Assert.False(File.Exists(origin));
            Assert.Equal(text, await File.ReadAllTextAsync(target));
            Assert.Equal(oldIdentity, draft.Snapshot!.Identity);
            Assert.False(draft.CanEdit);
            Assert.NotNull(draft.ObservedConflict);
            Assert.False(move.IsVisible);
            Assert.Equal(reference, (await session.Notes.GetNoteAsync(note.Id))!.SourceReference);
            await WaitUntil(() => !draft.ReconciliationRetryPending);
            Assert.Contains(preview.GetVisualDescendants().OfType<TextBlock>(), b => b.Text?.StartsWith("Verschoben nach", StringComparison.Ordinal) == true);
            var grant = Assert.Single(modules.SourceManager.Sources);
            var hit = Assert.Single(await session.SearchAsync(session.Id, "Relocationmarker", 10, [grant.SourceId], default));
            Assert.Equal("archive/renamed.md", hit.RelativePath);
            preview.Close();
            dialog.Close();
            await WaitUntil(() => !dialog.IsVisible && !modules.Document.HasEditorDraft);
            await OpenDocument(modules.Browser, modules.Document, "archive/renamed.md");
            Assert.Equal(text, modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<MarkdownDraftDialog>().ToArray())
            {
                foreach (var preview in dialog.OwnedWindows.OfType<MarkdownImpactDialog>().ToArray()) preview.Close();
                dialog.Close();
            }
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ConfirmedSingleFileRemovalRetainsRecoveryAndDoesNotRedirectReference()
    {
        if (!UnixMarkdownTarget.IsSupported) return;
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = EditorTestPaths.CreateDirectory("maiksb-remove-shell-");
        var workspace = root.CreateSubdirectory("workspace").FullName;
        var source = root.CreateSubdirectory("source").FullName;
        var origin = Path.Combine(source, "note.md");
        const string text = "# Removemarker";
        await File.WriteAllTextAsync(origin, text);
        await File.WriteAllTextAsync(Path.Combine(source, "neighbor.md"), "# Neighbor");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await OpenDocument(modules.Browser, modules.Document);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await OpenDocument(modules.Browser, modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!;
            var open = view.FindControl<Button>("OpenMarkdownDraftButton")!;
            await WaitUntil(() => open.IsEnabled);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => window.OwnedWindows.OfType<MarkdownDraftDialog>().Any(item => item.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<MarkdownDraftDialog>());
            var draft = Assert.IsType<MarkdownDraftViewModel>(Assert.Single(dialog.GetVisualDescendants().OfType<MarkdownDraftView>()).DataContext);
            var oldIdentity = draft.Snapshot!.Identity;
            Assert.True(BookmarkReference.TryCapture(oldIdentity, out var reference));
            var session = modules.Workspace.Presentation.CaptureOwner().Session!;
            var note = WorkspaceNote.Create("unchanged reference");
            await session.Notes.CreateNoteAsync(note);
            Assert.True(await session.Notes.UpdateNoteAsync(note.WithSourceReference(reference), note));
            Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Auswirkungen prüfen…"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => dialog.OwnedWindows.OfType<MarkdownImpactDialog>().Any());
            var preview = Assert.Single(dialog.OwnedWindows.OfType<MarkdownImpactDialog>());
            var calculate = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Vorschau berechnen"));
            var remove = Assert.Single(preview.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Datei ausdrücklich entfernen"));
            Assert.Single(preview.GetVisualDescendants().OfType<ComboBox>()).SelectedIndex = 1;
            Assert.False(remove.IsVisible);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => remove.IsVisible && remove.IsEnabled);
            Assert.True(File.Exists(origin));
            Assert.Empty(Directory.GetFiles(workspace, "original.bin", SearchOption.AllDirectories));
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => preview.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text?.StartsWith("Datei aus Quelle entfernt.", StringComparison.Ordinal) == true));
            Assert.False(File.Exists(origin));
            Assert.Equal(text, await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(workspace, "original.bin", SearchOption.AllDirectories))));
            Assert.Equal("# Neighbor", await File.ReadAllTextAsync(Path.Combine(source, "neighbor.md")));
            Assert.Equal(oldIdentity, draft.Snapshot!.Identity);
            Assert.False(draft.CanEdit);
            Assert.Equal(reference, (await session.Notes.GetNoteAsync(note.Id))!.SourceReference);
            await WaitUntil(() => !draft.ReconciliationRetryPending);
            var grant = Assert.Single(modules.SourceManager.Sources);
            Assert.Empty(await session.SearchAsync(session.Id, "Removemarker", 10, [grant.SourceId], default));
            await WaitUntil(() => modules.Browser.Candidates.All(c => c.RelativePath != "note.md"));
            Assert.Contains(modules.Browser.Candidates, c => c.RelativePath == "neighbor.md");
            preview.Close();
            dialog.Close();
            await WaitUntil(() => !dialog.IsVisible && !modules.Document.HasEditorDraft);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<MarkdownDraftDialog>().ToArray())
            {
                foreach (var preview in dialog.OwnedWindows.OfType<MarkdownImpactDialog>().ToArray()) preview.Close();
                dialog.Close();
            }
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            root.Delete(true);
        }
    }

    private sealed class TestReconciliationNotifications(bool incrementGeneration = false) : ISourceReconciler, ISourceReconciliationNotifications
    {
        public event Action<BackgroundReconciliationNotice>? BackgroundReconciled;
        public Action<BackgroundReconciliationNotice>? CaptureObservers() => BackgroundReconciled;
        public int RequestCount { get; private set; }
        public long? RequestCatchUp()
        {
            RequestCount++;
            return incrementGeneration ? RequestCount : 1;
        }
        public void Activate() { }
        public Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourceReconciliationResult(SourceReconciliationDisposition.IndexFailed));
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class DraftPicker(string path) : IMarkdownNoteSaveFilePicker
    {
        public MarkdownNoteFilePickerOperation PickFileAsync(string title, CancellationToken cancellationToken) =>
            new(Task.FromResult<string?>(path));
    }

    private static async Task OpenDocument(SourceBrowserViewModel browser, DocumentViewModel document, string relative = "note.md")
    {
        await WaitUntil(() => browser.Candidates.Any(c => c.RelativePath == relative));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(document);
        var candidate = Assert.Single(browser.Candidates, c => c.RelativePath == relative);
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
