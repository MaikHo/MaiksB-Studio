using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class NotesSourceReferenceHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task NotesEntryCapturesAndReopensOnlyAnExplicitlyOpenedDocumentReference()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var temporary = Path.Combine(Path.GetTempPath(), "maiksb-notes-reference-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        var workspaceRoot = Path.Combine(temporary, "workspace");
        var sourceRoot = Path.Combine(temporary, "source");
        Directory.CreateDirectory(workspaceRoot);
        Directory.CreateDirectory(sourceRoot);
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "guide.md"), "synthetic source reference marker");

        var modules = WorkspaceViewModelFixture.Create();
        var notes = new NotesViewModel(new NoteOperations(), modules.Workspace.Presentation,
            modules.Workspace.Operations, new AvaloniaUiDispatcher(), modules.Bookmarks);
        var providers = new LocalModelProviderViewModel(new TextModelProviderCatalog([]));
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager, providers, notes)
        { Width = 900, Height = 640 };
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(workspaceRoot);
            var owner = modules.Workspace.Presentation.CaptureOwner();
            Assert.True(WorkspaceId.TryParse(owner.Session!.Id, out var workspaceId));
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(workspaceId,
                owner.Session!.Notes, "synthetic note body")).Note);
            await modules.SourceManager.ImportFolderAsync(sourceRoot);
            modules.Search.SearchQuery = "reference marker";
            await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(8));
            var hit = Assert.Single(modules.Search.PresentedResults);
            modules.Search.SelectedHit = hit.Hit;
            await modules.Document.OpenResultCommand.Execute(hit.Hit).ToTask().WaitAsync(TimeSpan.FromSeconds(8));
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Equal("synthetic source reference marker", modules.Document.SelectedDocument?.Content);

            var notesToggle = window.FindControl<Button>("NotesToggle")!;
            notesToggle.Command!.Execute(notesToggle.CommandParameter);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            var notesView = window.FindControl<NotesView>("NotesView")!;
            var list = notesView.FindControl<ListBox>("NotesList")!;
            var capture = notesView.FindControl<Button>("NotesSourceReferenceButton")!;
            var open = notesView.FindControl<Button>("NotesOpenSourceReferenceButton")!;
            await notes.RefreshCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            list.SelectedItem = Assert.Single(notes.Notes);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Equal(note.Id, notes.SelectedNote!.Id);
            Assert.True(modules.Bookmarks.CanSave);
            Assert.True(notes.CanChangeSourceReference);
            Assert.True(capture.IsEnabled);
            await ((ReactiveCommand<Unit, Unit>)capture.Command!).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            var saved = Assert.IsType<WorkspaceNote>(await owner.Session.Notes.GetNoteAsync(note.Id));
            Assert.NotNull(saved.SourceReference);
            Assert.Equal("guide.md", saved.SourceReference!.RelativePath);
            Assert.Equal(1, saved.Revision);

            await notes.RefreshCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            list.SelectedItem = Assert.Single(notes.Notes);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.NotNull(notes.SelectedNote?.SourceReference);
            Assert.False(notes.HasUnsavedChanges);
            Assert.True(notes.CanOpenSourceReference);
            await ((ReactiveCommand<Unit, Unit>)open.Command!).CanExecute.FirstAsync(value => value)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(open.IsEnabled);
            await ((ReactiveCommand<Unit, Unit>)open.Command!).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal("synthetic source reference marker", modules.Document.SelectedDocument?.Content);
            Assert.Equal(saved.SourceReference, (await owner.Session.Notes.GetNoteAsync(note.Id))!.SourceReference);

            await owner.Session.DisableSourceAsync(saved.SourceReference.SourceId);
            await ((ReactiveCommand<Unit, Unit>)open.Command!).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Equal(saved.SourceReference, (await owner.Session.Notes.GetNoteAsync(note.Id))!.SourceReference);
        }
        finally
        {
            window.Close();
            await modules.SourceManager.DisposeWatchersAsync();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Directory.Delete(temporary, recursive: true);
        }
    }
}
