using System.Reactive;
using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Xunit;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class NotesPresentationHeadlessTests
{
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
            var workspace = new WorkspaceViewModel(open, presentation, operations, dispatcher, _ =>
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
            var switchingWorkspace = new WorkspaceViewModel(successfulOpen, presentation, operations, dispatcher,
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
}
