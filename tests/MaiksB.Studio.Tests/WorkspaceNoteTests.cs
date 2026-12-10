using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

/// <summary>Verifies independent note CRUD, workspace isolation, reopen durability and index separation.</summary>
public sealed class WorkspaceNoteTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task EqualCreationTicksUseNoteIdAsStableOrderingTieBreak()
    {
        var dataRoot = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var fixedTicks = new DateTimeOffset(2026, 12, 10, 12, 30, 0, TimeSpan.Zero).UtcTicks;
            const string firstId = "00000000000000000000000000000001";
            const string secondId = "00000000000000000000000000000002";
            Assert.True(WorkspaceNote.TryCreateStored(secondId, "second by ID", fixedTicks, fixedTicks, out var second));
            Assert.True(WorkspaceNote.TryCreateStored(firstId, "first by ID", fixedTicks, fixedTicks, out var first));

            await store.Notes.CreateNoteAsync(second!);
            await store.Notes.CreateNoteAsync(first!);

            var ordered = await store.Notes.ListNotesAsync();
            Assert.Equal(new[] { firstId, secondId }, ordered.Select(note => note.Id));
            Assert.All(ordered, note => Assert.Equal(fixedTicks, note.CreatedAtUtc.UtcTicks));
        }
        finally { Directory.Delete(dataRoot, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task NotesHaveIndependentIdsPersistAcrossReopenAndRemainAfterIndexRebuild()
    {
        var dataRoot = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var otherWorkspaceId = WorkspaceId.Create();
            var firstSession = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var firstStore = ((IWorkspaceSession)firstSession).Notes;
            var operations = new NoteOperations();

            var firstCreate = await operations.CreateAsync(workspaceId, firstStore, "first note");
            var secondCreate = await operations.CreateAsync(workspaceId, firstStore, "second note");
            Assert.Equal(NoteOperationStatus.Completed, firstCreate.Status);
            Assert.Equal(NoteOperationStatus.Completed, secondCreate.Status);
            var first = Assert.IsType<WorkspaceNote>(firstCreate.Note);
            var second = Assert.IsType<WorkspaceNote>(secondCreate.Note);
            Assert.NotEqual(first.Id, second.Id);

            var displayed = await operations.GetAsync(workspaceId, firstStore, first.Id);
            Assert.Equal(NoteOperationStatus.Completed, displayed.Status);
            Assert.Equal("first note", displayed.Note!.Content);
            Assert.Equal(first.Id, displayed.Note.Id);

            var listed = await operations.ListAsync(workspaceId, firstStore);
            Assert.Equal(NoteOperationStatus.Completed, listed.Status);
            Assert.Equal(new[] { first.Id, second.Id }.OrderBy(id => id, StringComparer.Ordinal),
                listed.Notes.Select(note => note.Id).OrderBy(id => id, StringComparer.Ordinal));

            Assert.Equal(NoteOperationStatus.Completed,
                await operations.UpdateAsync(workspaceId, firstStore, first.Id, "edited note"));
            var edited = (await operations.GetAsync(workspaceId, firstStore, first.Id)).Note!;
            Assert.Equal(first.Id, edited.Id);
            Assert.Equal(first.CreatedAtUtc, edited.CreatedAtUtc);
            Assert.True(edited.UpdatedAtUtc >= edited.CreatedAtUtc);
            Assert.Equal("edited note", edited.Content);

            Assert.Equal(NoteOperationStatus.Completed,
                await operations.DeleteAsync(workspaceId, firstStore, second.Id));
            Assert.Equal(NoteOperationStatus.NotFound,
                (await operations.GetAsync(workspaceId, firstStore, second.Id)).Status);
            Assert.Equal(NoteOperationStatus.NotFound,
                await operations.DeleteAsync(workspaceId, firstStore, second.Id));

            var reopenedSession = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var reopenedStore = reopenedSession.Notes;
            var afterRestart = Assert.Single((await operations.ListAsync(workspaceId, reopenedStore)).Notes);
            Assert.Equal(first.Id, afterRestart.Id);
            Assert.Equal("edited note", afterRestart.Content);

            await reopenedSession.RebuildIndexAsync();
            var afterIndexRebuild = Assert.Single((await operations.ListAsync(workspaceId, reopenedStore)).Notes);
            Assert.Equal(first.Id, afterIndexRebuild.Id);
            Assert.Equal("edited note", afterIndexRebuild.Content);

            var otherSession = await WorkspaceStore.OpenAsync(dataRoot, otherWorkspaceId);
            var otherStore = otherSession.Notes;
            Assert.Empty((await operations.ListAsync(otherWorkspaceId, otherStore)).Notes);
            Assert.Equal(NoteOperationStatus.NotFound,
                (await operations.GetAsync(otherWorkspaceId, otherStore, first.Id)).Status);
            Assert.Equal(NoteOperationStatus.WorkspaceMismatch,
                (await operations.ListAsync(workspaceId, otherStore)).Status);
        }
        finally { Directory.Delete(dataRoot, recursive: true); }
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-note-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return Path.GetFullPath(path);
    }
}
