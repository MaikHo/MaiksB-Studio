using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using Xunit;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class NotesWorkspaceSwitchSerializationHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task BusyNotesRefreshDisablesWorkspaceOpenUntilARefreshFinishes()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), $"notes-workspace-serialization-{Guid.NewGuid():N}");
        var rootA = Path.Combine(root, "workspace-a");
        var rootB = Path.Combine(root, "workspace-b");
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);

        var dispatcher = new TestAvaloniaUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var presentation = new WorkspacePresentationContext();
        var notes = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher);
        var sessionFactory = new ControlledSessionFactory(rootA);
        var resourcesFactory = new WorkspaceResourcesFactory(new MarkdownSourceScanner());
        var open = new OpenWorkspace(new WorkspaceIdentityResolver(), sessionFactory, resourcesFactory);
        var workspace = new WorkspaceViewModel(open, new CreateWorkspaceSnapshot(), new RestoreWorkspaceSnapshot(),
            new WorkspaceSnapshotRestorer(), presentation, operations, dispatcher,
            _ => notes.ApplyWorkspaceAdoption());
        ReadGate? gate = null;
        Task<Unit>? refreshTask = null;
        try
        {
            await SeedWorkspaceAsync(rootA, "marker from workspace A");
            await SeedWorkspaceAsync(rootB, "marker from workspace B");

            var selectedFolder = rootA;
            using var picker = workspace.PickFolder.RegisterHandler(context =>
            {
                context.SetOutput(new FolderPickerOperation(Task.FromResult<string?>(selectedFolder)));
            });

            await Execute(workspace.OpenWorkspaceCommand);
            Assert.Equal(Path.GetFullPath(rootA), workspace.WorkspacePath);
            await Execute(notes.RefreshCommand);
            Assert.Equal("marker from workspace A", Assert.Single(notes.Notes).Content);

            var writesBeforeRefresh = sessionFactory.NoteWrites;
            gate = sessionFactory.PauseNextAListRead();
            refreshTask = notes.RefreshCommand.Execute().ToTask();
            await gate.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await operations.WhenAnyValue(owner => owner.IsBusy)
                .FirstAsync(isBusy => isBusy)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForCanExecute(workspace.OpenWorkspaceCommand, expected: false);

            Assert.True(operations.IsBusy);
            Assert.False(((System.Windows.Input.ICommand)workspace.OpenWorkspaceCommand).CanExecute(Unit.Default));

            gate.ReleaseCapturedSnapshot();
            await refreshTask.WaitAsync(TimeSpan.FromSeconds(10));
            refreshTask = null;
            await WaitForCanExecute(workspace.OpenWorkspaceCommand, expected: true);
            Assert.True(((System.Windows.Input.ICommand)workspace.OpenWorkspaceCommand).CanExecute(Unit.Default));
            Assert.Equal("marker from workspace A", Assert.Single(notes.Notes).Content);
            Assert.Equal(0, sessionFactory.NoteWrites - writesBeforeRefresh);

            selectedFolder = rootB;
            await Execute(workspace.OpenWorkspaceCommand);
            Assert.Equal(Path.GetFullPath(rootB), workspace.WorkspacePath);
            Assert.Empty(notes.Notes);
            Assert.Null(notes.SelectedNote);

            await Execute(notes.RefreshCommand);
            var noteB = Assert.Single(notes.Notes);
            Assert.Equal("marker from workspace B", noteB.Content);
            Assert.DoesNotContain(notes.Notes, note => note.Content.Contains("workspace A", StringComparison.Ordinal));
            notes.SelectedNote = noteB;
            Assert.Same(noteB, notes.SelectedNote);
            Assert.Equal("marker from workspace B", notes.EditorText);
        }
        finally
        {
            gate?.ReleaseCapturedSnapshot();
            if (refreshTask is not null)
            {
                try { await refreshTask.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch { /* Keep cleanup bounded if the test operation failed. */ }
            }

            operations.Deactivate();
            try
            {
                var resources = presentation.CaptureOwner().Resources;
                if (resources is not null) await resources.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static async Task SeedWorkspaceAsync(string root, string content)
    {
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(root, CancellationToken.None);
        var store = await WorkspaceStore.OpenAsync(root, identity.Id);
        await store.CreateNoteAsync(WorkspaceNote.Create(content), CancellationToken.None);
    }

    private static Task<Unit> Execute(ReactiveCommand<Unit, Unit> command) =>
        command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));

    private static Task WaitForCanExecute(ReactiveCommand<Unit, Unit> command, bool expected) =>
        command.CanExecute.FirstAsync(value => value == expected).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    internal sealed class ReadGate
    {
        private IReadOnlyList<WorkspaceNote>? _snapshot;
        private readonly TaskCompletionSource<IReadOnlyList<WorkspaceNote>> _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Capture(IReadOnlyList<WorkspaceNote> snapshot)
        {
            _snapshot = snapshot;
            ReadStarted.TrySetResult();
        }

        internal void ReleaseCapturedSnapshot() => _release.TrySetResult(_snapshot ?? []);

        internal Task<IReadOnlyList<WorkspaceNote>> WaitForReleaseAsync() =>
            _release.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class ControlledSessionFactory(string workspaceAPath) : IWorkspaceSessionFactory
    {
        private ReadGate? _nextAListRead;
        private int _noteWrites;
        internal int NoteWrites => Volatile.Read(ref _noteWrites);

        internal ReadGate PauseNextAListRead()
        {
            var gate = new ReadGate();
            if (Interlocked.CompareExchange(ref _nextAListRead, gate, null) is not null)
                throw new InvalidOperationException("An A note read is already gated.");
            return gate;
        }

        public async Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken)
        {
            var inner = await new WorkspaceStoreFactory().OpenAsync(root, id, cancellationToken);
            IWorkspaceNoteStore notes = Path.GetFullPath(root) == Path.GetFullPath(workspaceAPath)
                ? new ControlledNoteStore(inner.Notes, this)
                : new CountingNoteStore(inner.Notes, this);
            return new ControlledSession(inner, notes);
        }

        private sealed class ControlledNoteStore : CountingNoteStore
        {
            internal ControlledNoteStore(IWorkspaceNoteStore inner, ControlledSessionFactory owner)
                : base(inner, owner) { }

            public override async Task<IReadOnlyList<WorkspaceNote>> ListNotesAsync(CancellationToken cancellationToken = default)
            {
                var snapshot = await Inner.ListNotesAsync(CancellationToken.None);
                var gate = Interlocked.Exchange(ref Owner._nextAListRead, null);
                if (gate is null) return snapshot;
                gate.Capture(snapshot);
                return await gate.WaitForReleaseAsync();
            }
        }

        private class CountingNoteStore : IWorkspaceNoteStore
        {
            internal CountingNoteStore(IWorkspaceNoteStore inner, ControlledSessionFactory owner)
            {
                Inner = inner;
                Owner = owner;
            }

            protected IWorkspaceNoteStore Inner { get; }
            protected ControlledSessionFactory Owner { get; }
            public string WorkspaceId => Inner.WorkspaceId;
            public virtual Task<IReadOnlyList<WorkspaceNote>> ListNotesAsync(CancellationToken cancellationToken = default) =>
                Inner.ListNotesAsync(cancellationToken);
            public Task CreateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref Owner._noteWrites);
                return Inner.CreateNoteAsync(note, cancellationToken);
            }
            public Task<WorkspaceNote?> GetNoteAsync(string noteId, CancellationToken cancellationToken = default) =>
                Inner.GetNoteAsync(noteId, cancellationToken);
            public Task<bool> UpdateNoteAsync(WorkspaceNote note, WorkspaceNote expectedSnapshot,
                CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref Owner._noteWrites);
                return Inner.UpdateNoteAsync(note, expectedSnapshot, cancellationToken);
            }
            public Task<bool> DeleteNoteAsync(WorkspaceNote snapshot, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref Owner._noteWrites);
                return Inner.DeleteNoteAsync(snapshot, cancellationToken);
            }
        }
    }

    private sealed class ControlledSession(IWorkspaceSession inner, IWorkspaceNoteStore notes) :
        IWorkspaceSession, IWorkspaceIndexWriteRetirement
    {
        public string Id => inner.Id;
        public IWorkspaceNoteStore Notes => notes;
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => inner.GetEnabledSourceIdsAsync(workspaceId, cancellationToken);
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit, IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => inner.SearchAsync(workspaceId, query, limit, sourceScope, cancellationToken);
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) => inner.GetSourceGrantsAsync(workspaceId, cancellationToken);
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) => inner.GrantSourceAsync(workspaceId, sourceId, root, cancellationToken);
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) => inner.IndexCompleteSourceAsync(workspaceId, sourceId, scan, cancellationToken);
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) => inner.GetIndexedSourceIdsAsync(workspaceId, cancellationToken);
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => inner.DisableSourceAsync(sourceId, cancellationToken);
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => inner.CleanupRevokedSourceAsync(sourceId, cancellationToken);
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => inner.SaveBookmarkAsync(reference, cancellationToken);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => inner.ListBookmarksAsync(workspaceId, cancellationToken);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => inner.RemoveBookmarkAsync(workspaceId, sourceId, relativePath, cancellationToken);
        void IWorkspaceIndexWriteRetirement.RetireIndexWrites() =>
            ((IWorkspaceIndexWriteRetirement)inner).RetireIndexWrites();
    }
}
