using System.Reactive;
using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Xunit;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class NotesPresentationHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RefreshAndSelectionPreserveDirtyEditorUntilExplicitDiscard()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), $"maiksb-notes-dirty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var seeded = WorkspaceNote.Create("Persisted source text");
            await store.CreateNoteAsync(seeded, CancellationToken.None);
            var noteStore = new ControlledNoteStore(store);
            var session = new ControlledWorkspaceSession(store, noteStore);
            var presentation = new WorkspacePresentationContext();
            presentation.AdoptWorkspace(session, null, [], workspaceRoot: root);
            var dispatcher = new TestAvaloniaUiDispatcher();
            var operations = new WorkspaceOperationLifecycle(dispatcher);
            operations.Activate();
            var vm = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher);
            var view = new NotesView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            await ClickAsync(view, "NotesRefreshButton");
            var list = view.FindControl<ListBox>("NotesList")!;
            list.SelectedItem = Assert.Single(vm.Notes);
            var editor = view.FindControl<TextBox>("NotesEditor")!;
            editor.Text = "Unsaved edit survives Refresh";
            Assert.Equal(editor.Text, vm.EditorText);
            Assert.True(vm.CanEdit);
            Assert.True(editor.IsEnabled);
            await ClickAsync(view, "NotesRefreshButton");
            Assert.Equal("Unsaved edit survives Refresh", editor.Text);
            Assert.Equal(seeded.Id, vm.SelectedNote!.Id);
            Assert.Equal(seeded.Revision, vm.SelectedNote.Revision);
            Assert.Equal(NotesPresentationState.UnsavedChanges, vm.State);

            // A direct selection change is rejected while the editor carries unsaved text.
            list.SelectedItem = null;
            Assert.Equal(seeded.Id, vm.SelectedNote!.Id);
            Assert.Equal("Unsaved edit survives Refresh", editor.Text);
            await ClickAsync(view, "NotesDiscardButton");
            Assert.Equal("Persisted source text", editor.Text);
            Assert.False(vm.HasUnsavedChanges);

            await ClickAsync(view, "NotesNewButton");
            editor.Text = "Unsaved new draft";
            await ClickAsync(view, "NotesRefreshButton");
            Assert.True(vm.IsDraft);
            Assert.Equal("Unsaved new draft", editor.Text);
            Assert.Equal(NotesPresentationState.Draft, vm.State);
            await ClickAsync(view, "NotesDiscardButton");
            Assert.False(vm.IsDraft);
            Assert.Single(await store.ListNotesAsync());
            window.Close();
            operations.Deactivate();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task PersistedCreateSurvivesListReadbackFailureWithoutBecomingAnotherCreate()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), $"maiksb-notes-readback-fail-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var noteStore = new ControlledNoteStore(store);
            var session = new ControlledWorkspaceSession(store, noteStore);
            var presentation = new WorkspacePresentationContext();
            presentation.AdoptWorkspace(session, null, [], workspaceRoot: root);
            var dispatcher = new TestAvaloniaUiDispatcher();
            var operations = new WorkspaceOperationLifecycle(dispatcher);
            operations.Activate();
            var vm = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher);
            var view = new NotesView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await ClickAsync(view, "NotesRefreshButton");
            await ClickAsync(view, "NotesNewButton");
            var editor = view.FindControl<TextBox>("NotesEditor")!;
            editor.Text = "Commit before list failure";
            noteStore.FailNextList(new WorkspacePersistenceException());
            await ClickAsync(view, "NotesSaveButton");

            var saved = Assert.Single(await store.ListNotesAsync());
            Assert.Equal(NotesPresentationState.Created, vm.State);
            Assert.Equal(NotesListRefreshState.Unavailable, vm.ListRefreshState);
            Assert.False(vm.IsDraft);
            Assert.Equal(saved.Id, vm.SelectedNote!.Id);
            Assert.Equal(saved.Revision, vm.SelectedNote.Revision);
            Assert.Equal("Commit before list failure", editor.Text);

            noteStore.FailNextList(new WorkspacePersistenceException());
            await ClickAsync(view, "NotesSaveButton");
            var afterSecondSave = Assert.Single(await store.ListNotesAsync());
            Assert.Equal(saved.Id, afterSecondSave.Id);
            Assert.Equal(saved.Revision + 1, afterSecondSave.Revision);
            Assert.Equal(afterSecondSave.Id, vm.SelectedNote!.Id);
            Assert.Equal(afterSecondSave.UpdatedAtUtc, vm.SelectedNote!.UpdatedAtUtc);
            Assert.Equal(afterSecondSave.Revision, vm.SelectedNote.Revision);
            Assert.Equal(NotesPresentationState.Updated, vm.State);
            Assert.Equal(NotesListRefreshState.Unavailable, vm.ListRefreshState);
            Assert.Equal(vm.Copy.Updated, vm.Status);
            var listStatus = view.FindControl<TextBlock>("NotesListStatus")!;
            Assert.Equal("Listenaktualisierung fehlgeschlagen.", listStatus.Text);
            presentation.Language = MaiksB.Studio.Localization.UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Notes list refresh failed.", listStatus.Text);
            presentation.Language = MaiksB.Studio.Localization.UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Listenaktualisierung fehlgeschlagen.", listStatus.Text);
            window.Close();
            operations.Deactivate();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task PersistedCreateSurvivesCancelledListReadbackWithoutBecomingAnotherCreate()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), $"maiksb-notes-readback-cancel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var noteStore = new ControlledNoteStore(store);
            var session = new ControlledWorkspaceSession(store, noteStore);
            var presentation = new WorkspacePresentationContext();
            presentation.AdoptWorkspace(session, null, [], workspaceRoot: root);
            var dispatcher = new TestAvaloniaUiDispatcher();
            var operations = new WorkspaceOperationLifecycle(dispatcher);
            operations.Activate();
            var vm = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher);
            var view = new NotesView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await ClickAsync(view, "NotesRefreshButton");
            await ClickAsync(view, "NotesNewButton");
            var editor = view.FindControl<TextBox>("NotesEditor")!;
            editor.Text = "Commit before list cancellation";
            var listStarted = noteStore.PauseNextList();
            var save = ClickAsync(view, "NotesSaveButton");
            await listStarted.WaitAsync(TimeSpan.FromSeconds(10));
            operations.CancelOperationCommand.Execute().Subscribe();
            await save.WaitAsync(TimeSpan.FromSeconds(10));

            var saved = Assert.Single(await store.ListNotesAsync());
            Assert.Equal(NotesPresentationState.Created, vm.State);
            Assert.Equal(NotesListRefreshState.Cancelled, vm.ListRefreshState);
            Assert.False(vm.IsDraft);
            Assert.Equal(saved.Id, vm.SelectedNote!.Id);
            Assert.Equal(saved.Revision, vm.SelectedNote.Revision);
            Assert.Equal("Commit before list cancellation", editor.Text);
            var listStatus = view.FindControl<TextBlock>("NotesListStatus")!;
            Assert.Equal("Listenaktualisierung abgebrochen.", listStatus.Text);
            presentation.Language = MaiksB.Studio.Localization.UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Notes list refresh was cancelled.", listStatus.Text);
            presentation.Language = MaiksB.Studio.Localization.UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Listenaktualisierung abgebrochen.", listStatus.Text);
            await ClickAsync(view, "NotesSaveButton");
            var afterSecondSave = Assert.Single(await store.ListNotesAsync());
            Assert.Equal(saved.Id, afterSecondSave.Id);
            Assert.Equal(saved.Revision + 1, afterSecondSave.Revision);
            Assert.Equal(afterSecondSave.Id, vm.SelectedNote!.Id);
            Assert.Equal(afterSecondSave.Revision, vm.SelectedNote.Revision);
            window.Close();
            operations.Deactivate();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task NotesViewSupportsCreateUpdateRefreshAndRevisionConflict()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), $"maiksb-notes-ui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var otherSession = await WorkspaceStore.OpenAsync(root, id);
            var presentation = new WorkspacePresentationContext();
            presentation.AdoptWorkspace(store, null, [], workspaceRoot: root);
            var dispatcher = new TestAvaloniaUiDispatcher();
            var operations = new WorkspaceOperationLifecycle(dispatcher);
            operations.Activate();
            var vm = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher);
            var view = new NotesView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            await ClickAsync(view, "NotesRefreshButton");
            Assert.Equal(NotesPresentationState.Empty, vm.State);
            Click(view, "NotesNewButton");
            vm.EditorText = "# Café\n\nWorkspace-local note 🌱";
            await ClickAsync(view, "NotesSaveButton");
            Assert.Equal(NotesPresentationState.Created, vm.State);
            var original = Assert.Single(vm.Notes);
            Assert.Equal(id.Value, store.Id);
            Assert.Equal("# Café\n\nWorkspace-local note 🌱", original.Content);

            vm.EditorText = "Updated body";
            await ClickAsync(view, "NotesSaveButton");
            Assert.Equal(NotesPresentationState.Updated, vm.State);
            var updated = Assert.Single(vm.Notes);
            Assert.NotEqual(original.Revision, updated.Revision);

            // A second session changes the authoritative row after the UI captured its snapshot.
            await new NoteOperations().UpdateAsync(id, otherSession, updated, "Changed elsewhere");
            vm.EditorText = "Stale editor text";
            await ClickAsync(view, "NotesSaveButton");
            Assert.Equal(NotesPresentationState.Conflict, vm.State);
            Assert.Equal("Stale editor text", vm.EditorText);
            Assert.False(vm.CanSave);
            Assert.Equal("Changed elsewhere", (await otherSession.GetNoteAsync(updated.Id, CancellationToken.None))!.Content);

            await ClickAsync(view, "NotesRefreshButton");
            Assert.Equal(NotesPresentationState.Conflict, vm.State);
            Assert.Equal("Stale editor text", vm.EditorText);
            await ClickAsync(view, "NotesDiscardButton");
            Assert.Equal("Updated body", vm.EditorText);
            Assert.Equal(NotesPresentationState.Conflict, vm.State);
            await ClickAsync(view, "NotesRefreshButton");
            Assert.Equal(NotesPresentationState.Ready, vm.State);
            Assert.Equal("Changed elsewhere", vm.EditorText);
            Assert.Equal("Notizen", vm.Copy.Heading);
            presentation.Language = MaiksB.Studio.Localization.UiLanguage.English;
            Assert.Equal("Notes", vm.Copy.Heading);

            var current = (await new NoteOperations().GetAsync(id, otherSession, updated.Id)).Note!;
            Assert.Equal(NoteOperationStatus.Completed,
                await new NoteOperations().DeleteAsync(id, otherSession, current));
            await ClickAsync(view, "NotesRemoveButton");
            Assert.Equal(NotesPresentationState.Conflict, vm.State);
            Assert.Single(vm.Notes);
            Assert.False(vm.CanRemove);

            await ClickAsync(view, "NotesRefreshButton");
            Assert.Equal(NotesPresentationState.Empty, vm.State);
            Assert.Empty(vm.Notes);

            Click(view, "NotesNewButton");
            vm.EditorText = "Delete through the view";
            await ClickAsync(view, "NotesSaveButton");
            Assert.Equal(NotesPresentationState.Created, vm.State);
            await ClickAsync(view, "NotesRemoveButton");
            Assert.Equal(NotesPresentationState.Removed, vm.State);
            Assert.Empty(vm.Notes);

            window.Close();
            operations.Deactivate();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CancelledWorkspaceSwitchLeavesPublishedNotesAndOwnerIntact()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), $"maiksb-notes-switch-{Guid.NewGuid():N}");
        var nextRoot = Path.Combine(Path.GetTempPath(), $"maiksb-notes-next-{Guid.NewGuid():N}");
        var thirdRoot = Path.Combine(Path.GetTempPath(), $"maiksb-notes-third-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(nextRoot);
        Directory.CreateDirectory(thirdRoot);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.CreateNoteAsync(WorkspaceNote.Create("Only workspace A"), CancellationToken.None);
            var presentation = new WorkspacePresentationContext();
            presentation.AdoptWorkspace(store, null, [], workspaceRoot: root);
            var dispatcher = new TestAvaloniaUiDispatcher();
            var operations = new WorkspaceOperationLifecycle(dispatcher);
            operations.Activate();
            var notes = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher);
            await Execute(notes.RefreshCommand);
            var ownerBefore = presentation.CaptureOwner();
            Assert.Equal("Only workspace A", Assert.Single(notes.Notes).Content);

            var sessions = new BlockingSessionFactory();
            var open = new MaiksB.Studio.Core.Workspaces.OpenWorkspace(new WorkspaceIdentityResolver(), sessions,
                new ThrowingResourcesFactory());
            var workspace = new WorkspaceViewModel(open, new CreateWorkspaceSnapshot(), new RestoreWorkspaceSnapshot(),
                new WorkspaceSnapshotRestorer(), presentation, operations, dispatcher, _ =>
            {
                notes.ApplyWorkspaceAdoption();
            });
            using var cancellation = new CancellationTokenSource();
            var switchTask = workspace.OpenWorkspaceAsync(nextRoot, cancellation.Token);
            await sessions.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => switchTask);

            var ownerAfter = presentation.CaptureOwner();
            Assert.Same(ownerBefore.Session, ownerAfter.Session);
            Assert.Equal(ownerBefore.WorkspaceEpoch, ownerAfter.WorkspaceEpoch);
            Assert.Equal("Only workspace A", Assert.Single(notes.Notes).Content);

            var identity = await new WorkspaceIdentityResolver().ResolveAsync(thirdRoot, CancellationToken.None);
            var thirdStore = await WorkspaceStore.OpenAsync(thirdRoot, identity.Id);
            await thirdStore.CreateNoteAsync(WorkspaceNote.Create("Only workspace C"), CancellationToken.None);
            var successfulOpen = new MaiksB.Studio.Core.Workspaces.OpenWorkspace(new WorkspaceIdentityResolver(),
                new WorkspaceStoreFactory(), new NoopResourcesFactory());
            var switchingWorkspace = new WorkspaceViewModel(successfulOpen, new CreateWorkspaceSnapshot(),
                new RestoreWorkspaceSnapshot(), new WorkspaceSnapshotRestorer(), presentation, operations, dispatcher,
                _ => notes.ApplyWorkspaceAdoption());
            await switchingWorkspace.OpenWorkspaceAsync(thirdRoot);
            Assert.NotEqual(ownerBefore.WorkspaceEpoch, presentation.CaptureOwner().WorkspaceEpoch);
            Assert.Empty(notes.Notes);
            await Execute(notes.RefreshCommand);
            Assert.Equal("Only workspace C", Assert.Single(notes.Notes).Content);
            operations.Deactivate();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(nextRoot, recursive: true);
            Directory.Delete(thirdRoot, recursive: true);
        }
    }

    private static Task<Unit> Execute(ReactiveUI.ReactiveCommand<Unit, Unit> command) =>
        command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));

    private static Task<Unit> ClickAsync(NotesView view, string name)
    {
        var button = view.FindControl<Button>(name)!;
        Assert.NotNull(button);
        return Execute((ReactiveUI.ReactiveCommand<Unit, Unit>)button.Command!);
    }

    private static void Click(NotesView view, string name)
    {
        var button = view.FindControl<Button>(name)!;
        Assert.NotNull(button);
        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class BlockingSessionFactory : IWorkspaceSessionFactory
    {
        internal TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken)
        {
            OpenStarted.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            throw new InvalidOperationException("Unreachable after cancellation.");
        }
    }

    private sealed class ThrowingResourcesFactory : IWorkspaceResourcesFactory
    {
        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
            CancellationToken cancellationToken) => throw new InvalidOperationException("Cancellation should precede resource creation.");
    }

    private sealed class NoopResourcesFactory : IWorkspaceResourcesFactory
    {
        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
            CancellationToken cancellationToken) => new NoopWorkspaceResources(session);
    }

    private sealed class NoopWorkspaceResources(IWorkspaceSession session) : IWorkspaceResources
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => [];
        public bool IsDisposed { get; private set; }
        public void Retire() { }
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => false;
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() => IsDisposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class ControlledNoteStore(IWorkspaceNoteStore inner) : IWorkspaceNoteStore
    {
        private readonly object _gate = new();
        private Exception? _nextListFailure;
        private ListReadGate? _nextListGate;

        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken = default) =>
            inner.CreateNoteAsync(note, cancellationToken);
        public Task<WorkspaceNote?> GetNoteAsync(string noteId, CancellationToken cancellationToken = default) =>
            inner.GetNoteAsync(noteId, cancellationToken);
        public Task<bool> UpdateNoteAsync(WorkspaceNote note, WorkspaceNote expectedSnapshot,
            CancellationToken cancellationToken = default) => inner.UpdateNoteAsync(note, expectedSnapshot, cancellationToken);
        public Task<bool> DeleteNoteAsync(WorkspaceNote snapshot, CancellationToken cancellationToken = default) =>
            inner.DeleteNoteAsync(snapshot, cancellationToken);

        public void FailNextList(Exception error)
        {
            lock (_gate) _nextListFailure = error;
        }

        public Task PauseNextList()
        {
            var gate = new ListReadGate();
            lock (_gate) _nextListGate = gate;
            return gate.Started.Task;
        }

        public async Task<IReadOnlyList<WorkspaceNote>> ListNotesAsync(CancellationToken cancellationToken = default)
        {
            Exception? failure;
            ListReadGate? gate;
            lock (_gate)
            {
                failure = _nextListFailure;
                _nextListFailure = null;
                gate = _nextListGate;
                _nextListGate = null;
            }
            if (failure is not null) throw failure;
            if (gate is not null)
            {
                gate.Started.TrySetResult();
                await gate.Release.Task.WaitAsync(cancellationToken);
            }
            return await inner.ListNotesAsync(cancellationToken);
        }

        private sealed class ListReadGate
        {
            internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private sealed class ControlledWorkspaceSession(IWorkspaceSession inner, IWorkspaceNoteStore notes) :
        IWorkspaceSession, IWorkspaceNoteStore
    {
        public string Id => inner.Id;
        public string WorkspaceId => Id;
        public IWorkspaceNoteStore Notes => notes;
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) =>
            inner.GetEnabledSourceIdsAsync(workspaceId, cancellationToken);
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) =>
            inner.SearchAsync(workspaceId, query, limit, sourceScope, cancellationToken);
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) =>
            inner.GetSourceGrantsAsync(workspaceId, cancellationToken);
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) =>
            inner.GrantSourceAsync(workspaceId, sourceId, root, cancellationToken);
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken) => inner.IndexCompleteSourceAsync(workspaceId, sourceId, scan, cancellationToken);
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            inner.GetIndexedSourceIdsAsync(workspaceId, cancellationToken);
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) =>
            inner.DisableSourceAsync(sourceId, cancellationToken);
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId,
            CancellationToken cancellationToken = default) => inner.CleanupRevokedSourceAsync(sourceId, cancellationToken);
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference,
            CancellationToken cancellationToken = default) => inner.SaveBookmarkAsync(reference, cancellationToken);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId,
            CancellationToken cancellationToken = default) => inner.ListBookmarksAsync(workspaceId, cancellationToken);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath,
            CancellationToken cancellationToken = default) => inner.RemoveBookmarkAsync(workspaceId, sourceId, relativePath, cancellationToken);
        public Task CreateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken = default) => notes.CreateNoteAsync(note, cancellationToken);
        public Task<WorkspaceNote?> GetNoteAsync(string noteId, CancellationToken cancellationToken = default) => notes.GetNoteAsync(noteId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceNote>> ListNotesAsync(CancellationToken cancellationToken = default) => notes.ListNotesAsync(cancellationToken);
        public Task<bool> UpdateNoteAsync(WorkspaceNote note, WorkspaceNote expectedSnapshot,
            CancellationToken cancellationToken = default) => notes.UpdateNoteAsync(note, expectedSnapshot, cancellationToken);
        public Task<bool> DeleteNoteAsync(WorkspaceNote snapshot, CancellationToken cancellationToken = default) => notes.DeleteNoteAsync(snapshot, cancellationToken);
    }
}
