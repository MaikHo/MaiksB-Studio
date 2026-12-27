using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceNoteReferenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task BoundedReferenceReadDistinguishesEmptyFromIncompleteAndHonorsCancellation()
    {
        var root = Directory.CreateTempSubdirectory("maiksb-note-limit-");
        try
        {
            var store = await WorkspaceStore.OpenAsync(root.FullName, WorkspaceId.Create());
            var notes = store.Notes;
            for (var index = 0; index < IWorkspaceNoteStore.ReferenceScanLimit; index++)
                await notes.CreateNoteAsync(WorkspaceNote.Create("synthetic"));
            Assert.Empty((await notes.ReadNoteReferencesAsync(default))!);
            await notes.CreateNoteAsync(WorkspaceNote.Create("overflow"));
            Assert.Null(await notes.ReadNoteReferencesAsync(default));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                notes.ReadNoteReferencesAsync(new CancellationToken(true)));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task NewNoteCannotStartWithASourceReference()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-note-reference-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            Assert.True(BookmarkReference.TryCreate(id, Guid.NewGuid().ToString("N"), "chapter.md",
                new string('c', 64), out var reference));
            var bound = WorkspaceNote.Create("synthetic").WithSourceReference(reference);

            await Assert.ThrowsAsync<ArgumentException>(() => store.Notes.CreateNoteAsync(bound));
            Assert.Empty(await store.Notes.ListNotesAsync());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExplicitReferencePersistsAndTextEditRetainsIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-note-reference-" + Guid.NewGuid().ToString("N"));
        var output = Path.Combine(Path.GetTempPath(), "maiksb-note-reference-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(output);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "synthetic note")).Note);
            var source = Guid.NewGuid().ToString("N");
            var sourceRoot = Path.Combine(root, "synthetic-source");
            Directory.CreateDirectory(sourceRoot);
            await store.GrantSourceAsync(source, sourceRoot);
            Assert.True(BookmarkReference.TryCreate(id, source, "chapter.md", new string('a', 64), out var reference));

            var operations = new NoteOperations();
            var bound = await operations.SetSourceReferenceAsync(id, store.Notes, note, reference);
            Assert.Equal(NoteOperationStatus.Completed, bound.Status);
            var reopened = Assert.IsType<WorkspaceNote>(await store.Notes.GetNoteAsync(note.Id));
            Assert.Equal(reference, reopened.SourceReference);
            Assert.Equal(1, reopened.Revision);

            var edited = await operations.UpdateWithResultAsync(id, store.Notes, reopened, "edited synthetic note");
            Assert.Equal(NoteOperationStatus.Completed, edited.Status);
            var persisted = Assert.IsType<WorkspaceNote>(await store.Notes.GetNoteAsync(note.Id));
            Assert.Equal("edited synthetic note", persisted.Content);
            Assert.Equal(reference, persisted.SourceReference);
            Assert.Equal(2, persisted.Revision);

            var snapshot = Path.Combine(output, "reference-snapshot.sqlite");
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(id, (IWorkspaceSnapshotStore)store, snapshot)).Status);
            using var snapshotConnection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = snapshot,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            snapshotConnection.Open();
            using var command = snapshotConnection.CreateCommand();
            command.CommandText = "SELECT source_workspace_id,source_id,source_relative_path,source_revision,revision FROM notes WHERE note_id=$id;";
            command.Parameters.AddWithValue("$id", note.Id);
            using var reader = command.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(id.Value, reader.GetString(0));
            Assert.Equal(source, reader.GetString(1));
            Assert.Equal("chapter.md", reader.GetString(2));
            Assert.Equal(new string('a', 64), reader.GetString(3));
            Assert.Equal(2L, reader.GetInt64(4));

            var malformed = Path.Combine(output, "partial-reference.sqlite");
            File.Copy(snapshot, malformed);
            using (var malformedConnection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = malformed,
                Pooling = false
            }.ToString()))
            {
                malformedConnection.Open();
                using var malformedCommand = malformedConnection.CreateCommand();
                malformedCommand.CommandText = "PRAGMA ignore_check_constraints=ON; UPDATE notes SET source_id=NULL WHERE note_id=$id;";
                malformedCommand.Parameters.AddWithValue("$id", note.Id);
                malformedCommand.ExecuteNonQuery();
            }
            Assert.Throws<WorkspaceDatabaseException>(() => WorkspaceDatabaseFiles.ValidateWorkspaceSnapshotReadOnly(malformed, id));
        }
        finally { Directory.Delete(root, recursive: true); Directory.Delete(output, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CompareAndSwapRejectsStaleBindingAndRevokedGrantAndWrongWorkspace()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-note-reference-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "synthetic")).Note);
            var otherSnapshot = Assert.IsType<WorkspaceNote>(await store.Notes.GetNoteAsync(note.Id));
            var source = Guid.NewGuid().ToString("N");
            var sourceRoot = Path.Combine(root, "source");
            Directory.CreateDirectory(sourceRoot);
            await store.GrantSourceAsync(source, sourceRoot);
            Assert.True(BookmarkReference.TryCreate(id, source, "one.md", new string('b', 64), out var reference));

            Assert.Equal(NoteOperationStatus.Completed,
                await new NoteOperations().UpdateAsync(id, store.Notes, note, "winner"));
            Assert.Equal(NoteOperationStatus.Conflict,
                (await new NoteOperations().SetSourceReferenceAsync(id, store.Notes, otherSnapshot, reference)).Status);

            var current = Assert.IsType<WorkspaceNote>(await store.Notes.GetNoteAsync(note.Id));
            await store.DisableSourceAsync(source);
            Assert.NotEqual(NoteOperationStatus.Completed,
                (await new NoteOperations().SetSourceReferenceAsync(id, store.Notes, current, reference)).Status);

            var wrongWorkspace = await new NoteOperations().SetSourceReferenceAsync(WorkspaceId.Create(), store.Notes,
                current, reference);
            Assert.Equal(NoteOperationStatus.WorkspaceMismatch, wrongWorkspace.Status);
            Assert.Null((await store.Notes.GetNoteAsync(note.Id))!.SourceReference);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task TextEditRetainsRevokedReferenceAndExplicitRemovalStillWorks()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-note-reference-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var operations = new NoteOperations();
            var note = Assert.IsType<WorkspaceNote>((await operations.CreateAsync(id, store.Notes, "synthetic")).Note);
            var source = Guid.NewGuid().ToString("N");
            var sourceRoot = Path.Combine(root, "source");
            Directory.CreateDirectory(sourceRoot);
            await store.GrantSourceAsync(source, sourceRoot);
            Assert.True(BookmarkReference.TryCreate(id, source, "chapter.md", new string('d', 64), out var reference));

            var bound = await operations.SetSourceReferenceAsync(id, store.Notes, note, reference);
            Assert.Equal(NoteOperationStatus.Completed, bound.Status);
            var current = Assert.IsType<WorkspaceNote>(await store.Notes.GetNoteAsync(note.Id));
            await store.DisableSourceAsync(source);

            // The comparison model may be stale; the persisted row decides whether this is a new binding.
            Assert.True(WorkspaceNote.TryCreateStored(current.Id, current.Content, current.CreatedAtUtc.UtcTicks,
                current.UpdatedAtUtc.UtcTicks, current.Revision, out var comparisonSnapshot));
            var replacement = current.WithContent("edited after revoke");
            Assert.True(await store.Notes.UpdateNoteAsync(replacement, comparisonSnapshot!));

            var edited = Assert.IsType<WorkspaceNote>(await store.Notes.GetNoteAsync(note.Id));
            Assert.Equal("edited after revoke", edited.Content);
            Assert.Equal(reference, edited.SourceReference);
            Assert.Equal(current.Revision + 1, edited.Revision);

            var removed = await operations.SetSourceReferenceAsync(id, store.Notes, edited, null);
            Assert.Equal(NoteOperationStatus.Completed, removed.Status);
            var unbound = Assert.IsType<WorkspaceNote>(await store.Notes.GetNoteAsync(note.Id));
            Assert.Null(unbound.SourceReference);
            Assert.Equal(edited.Revision + 1, unbound.Revision);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
