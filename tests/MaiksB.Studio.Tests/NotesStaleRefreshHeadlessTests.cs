using System.Reactive;
using System.Reactive.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using Xunit;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class NotesStaleRefreshHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateWorkspaceARefreshCannotReplaceNotesAfterSuccessfulSwitchToB()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var rootA = Path.Combine(Path.GetTempPath(), $"notes-stale-a-{Guid.NewGuid():N}");
        var rootB = Path.Combine(Path.GetTempPath(), $"notes-stale-b-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);
        var dispatcher = new TestAvaloniaUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        try
        {
            var idA = WorkspaceId.Create();
            var storeA = await WorkspaceStore.OpenAsync(rootA, idA);
            await storeA.CreateNoteAsync(WorkspaceNote.Create("marker from workspace A"), CancellationToken.None);
            var delayedNotesA = new DelayedNoteStore(storeA);
            var sessionA = new ControlledSession(storeA, delayedNotesA);
            var presentation = new WorkspacePresentationContext();
            presentation.AdoptWorkspace(sessionA, null, [], workspaceRoot: rootA);
            var notes = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher);
            await Execute(notes.RefreshCommand);
            Assert.Equal("marker from workspace A", Assert.Single(notes.Notes).Content);

            var readStarted = delayedNotesA.PauseNextRead();
            var oldRefresh = notes.RefreshCommand.Execute().ToTask();
            await readStarted.WaitAsync(TimeSpan.FromSeconds(10));

            var identityB = await new WorkspaceIdentityResolver().ResolveAsync(rootB, CancellationToken.None);
            var idB = identityB.Id;
            var storeB = await WorkspaceStore.OpenAsync(rootB, idB);
            await storeB.CreateNoteAsync(WorkspaceNote.Create("marker from workspace B"), CancellationToken.None);
            var open = new OpenWorkspace(new WorkspaceIdentityResolver(), new WorkspaceStoreFactory(),
                new NoopResourcesFactory());
            var workspace = new WorkspaceViewModel(open, presentation, operations, dispatcher,
                _ => notes.ApplyWorkspaceAdoption());
            await workspace.OpenWorkspaceAsync(rootB);

            Assert.Equal(idB.Value, presentation.CaptureOwner().Session!.Id);
            Assert.Equal(rootB, presentation.WorkspaceRoot);
            Assert.Empty(notes.Notes);
            Assert.Null(notes.SelectedNote);
            Assert.Equal(NotesListRefreshState.NotLoaded, notes.ListRefreshState);

            delayedNotesA.ReleaseRead();
            await oldRefresh.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Empty(notes.Notes);
            Assert.Null(notes.SelectedNote);
            Assert.DoesNotContain(notes.Notes, note => note.Content.Contains("workspace A", StringComparison.Ordinal));
            Assert.Equal(1, delayedNotesA.ReadCount);
            Assert.Equal(0, delayedNotesA.WriteCount);
        }
        finally
        {
            operations.Deactivate();
            Directory.Delete(rootA, recursive: true);
            Directory.Delete(rootB, recursive: true);
        }
    }

    private static Task<Unit> Execute(ReactiveUI.ReactiveCommand<Unit, Unit> command) =>
        command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));

    private sealed class DelayedNoteStore(IWorkspaceNoteStore inner) : IWorkspaceNoteStore
    {
        private TaskCompletionSource? _started;
        private TaskCompletionSource? _release;
        public string WorkspaceId => inner.WorkspaceId;
        public int ReadCount { get; private set; }
        public int WriteCount { get; private set; }
        public Task PauseNextRead()
        {
            _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _started.Task;
        }
        public void ReleaseRead() => _release!.TrySetResult();
        public Task CreateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken = default)
        { WriteCount++; return inner.CreateNoteAsync(note, cancellationToken); }
        public Task<WorkspaceNote?> GetNoteAsync(string noteId, CancellationToken cancellationToken = default) =>
            inner.GetNoteAsync(noteId, cancellationToken);
        public async Task<IReadOnlyList<WorkspaceNote>> ListNotesAsync(CancellationToken cancellationToken = default)
        {
            ReadCount++;
            var started = Interlocked.Exchange(ref _started, null);
            var release = Interlocked.Exchange(ref _release, null);
            if (started is not null && release is not null)
            {
                started.TrySetResult();
                await release.Task.WaitAsync(cancellationToken);
            }
            return await inner.ListNotesAsync(cancellationToken);
        }
        public Task<bool> UpdateNoteAsync(WorkspaceNote note, WorkspaceNote expectedSnapshot,
            CancellationToken cancellationToken = default)
        { WriteCount++; return inner.UpdateNoteAsync(note, expectedSnapshot, cancellationToken); }
        public Task<bool> DeleteNoteAsync(WorkspaceNote snapshot, CancellationToken cancellationToken = default)
        { WriteCount++; return inner.DeleteNoteAsync(snapshot, cancellationToken); }
    }

    private sealed class ControlledSession(IWorkspaceSession inner, IWorkspaceNoteStore notes) : IWorkspaceSession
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
    }

    private sealed class NoopResourcesFactory : IWorkspaceResourcesFactory
    {
        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants, CancellationToken cancellationToken) => new NoopResources(session);
    }

    private sealed class NoopResources(IWorkspaceSession session) : IWorkspaceResources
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
