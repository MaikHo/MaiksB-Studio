using System.Diagnostics;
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
            Assert.True(WorkspaceNote.TryCreateStored(secondId, "second by ID", fixedTicks, fixedTicks, 0, out var second));
            Assert.True(WorkspaceNote.TryCreateStored(firstId, "first by ID", fixedTicks, fixedTicks, 0, out var first));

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
                await operations.UpdateAsync(workspaceId, firstStore, displayed.Note!, "edited note"));
            var edited = (await operations.GetAsync(workspaceId, firstStore, first.Id)).Note!;
            Assert.Equal(first.Id, edited.Id);
            Assert.Equal(first.CreatedAtUtc, edited.CreatedAtUtc);
            Assert.True(edited.UpdatedAtUtc >= edited.CreatedAtUtc);
            Assert.Equal("edited note", edited.Content);
            Assert.Equal(1L, edited.Revision);

            Assert.Equal(NoteOperationStatus.Completed,
                await operations.DeleteAsync(workspaceId, firstStore, second));
            Assert.Equal(NoteOperationStatus.NotFound,
                (await operations.GetAsync(workspaceId, firstStore, second.Id)).Status);
            Assert.Equal(NoteOperationStatus.Conflict,
                await operations.DeleteAsync(workspaceId, firstStore, second));

            var reopenedSession = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var reopenedStore = reopenedSession.Notes;
            var afterRestart = Assert.Single((await operations.ListAsync(workspaceId, reopenedStore)).Notes);
            Assert.Equal(first.Id, afterRestart.Id);
            Assert.Equal("edited note", afterRestart.Content);
            Assert.Equal(edited.Revision, afterRestart.Revision);

            await reopenedSession.RebuildIndexAsync();
            var afterIndexRebuild = Assert.Single((await operations.ListAsync(workspaceId, reopenedStore)).Notes);
            Assert.Equal(first.Id, afterIndexRebuild.Id);
            Assert.Equal("edited note", afterIndexRebuild.Content);
            Assert.Equal(edited.Revision, afterIndexRebuild.Revision);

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

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task NotePersistsAcrossWriterAndReaderTestHostProcesses()
    {
        const string roleVariable = "MAIKSB_NOTE_PROCESS_ROLE";
        var childRole = Environment.GetEnvironmentVariable(roleVariable);
        if (childRole is not null)
        {
            var dataRoot = Environment.GetEnvironmentVariable("MAIKSB_NOTE_PROCESS_ROOT")!;
            var workspaceId = WorkspaceId.Parse(Environment.GetEnvironmentVariable("MAIKSB_NOTE_PROCESS_WORKSPACE_ID")!);
            var noteId = Environment.GetEnvironmentVariable("MAIKSB_NOTE_PROCESS_NOTE_ID")!;
            var witnessToken = Environment.GetEnvironmentVariable("MAIKSB_NOTE_PROCESS_WITNESS")!;
            const string content = "synthetic note written before process exit";
            var store = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);

            if (childRole == "write")
            {
                var ticks = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero).UtcTicks;
                Assert.True(WorkspaceNote.TryCreateStored(noteId, content, ticks, ticks, 0, out var note));
                await store.Notes.CreateNoteAsync(note!);
                var writeReadBack = await new NoteOperations().GetAsync(workspaceId, store.Notes, noteId);
                Assert.Equal(NoteOperationStatus.Completed, writeReadBack.Status);
                Assert.Equal(noteId, writeReadBack.Note!.Id);
                Assert.Equal(content, writeReadBack.Note.Content);
                await WriteExecutionWitnessAsync(dataRoot, childRole, witnessToken);
                return;
            }

            Assert.Equal("read", childRole);
            var result = await new NoteOperations().GetAsync(workspaceId, store.Notes, noteId);
            Assert.Equal(NoteOperationStatus.Completed, result.Status);
            Assert.Equal(noteId, result.Note!.Id);
            Assert.Equal(content, result.Note.Content);
            await WriteExecutionWitnessAsync(dataRoot, childRole, witnessToken);
            return;
        }

        var root = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var noteId = Guid.NewGuid().ToString("N");
            var writeWitness = CreateWitnessToken();
            var writeWitnessPath = ExecutionWitnessPath(root, "write");
            Assert.False(File.Exists(writeWitnessPath));

            await RunNoteTestHostAsync("write", root, workspaceId.Value, noteId, writeWitness);
            AssertChildHostSucceeded(0, string.Empty, string.Empty, writeWitnessPath, writeWitness);

            // The writer host has exited successfully before the reader host is started.
            var readWitness = CreateWitnessToken();
            var readWitnessPath = ExecutionWitnessPath(root, "read");
            Assert.False(File.Exists(readWitnessPath));
            await RunNoteTestHostAsync("read", root, workspaceId.Value, noteId, readWitness);
            AssertChildHostSucceeded(0, string.Empty, string.Empty, readWitnessPath, readWitness);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public void ChildHostSuccessWithoutExecutionWitnessIsRejected()
    {
        var root = NewRoot();
        try
        {
            var witnessPath = ExecutionWitnessPath(root, "read");
            Assert.False(File.Exists(witnessPath));

            var error = Assert.Throws<InvalidOperationException>(() =>
                AssertChildHostSucceeded(0, string.Empty, string.Empty, witnessPath, CreateWitnessToken()));

            Assert.Contains("execution witness", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task TwoSessionsUseRevisionPreconditionsForUpdateAndDeleteConflicts()
    {
        var dataRoot = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var firstSession = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var secondSession = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var firstStore = ((IWorkspaceSession)firstSession).Notes;
            var secondStore = ((IWorkspaceSession)secondSession).Notes;
            var operations = new NoteOperations();
            var fixedTicks = new DateTimeOffset(2026, 12, 10, 12, 30, 0, TimeSpan.Zero).UtcTicks;

            const string updateConflictId = "10000000000000000000000000000001";
            Assert.True(WorkspaceNote.TryCreateStored(updateConflictId, "before", fixedTicks, fixedTicks, 0,
                out var updateConflictNote));
            await firstStore.CreateNoteAsync(updateConflictNote!);
            var firstSnapshot = (await operations.GetAsync(workspaceId, firstStore, updateConflictId)).Note!;
            var staleSnapshot = (await operations.GetAsync(workspaceId, secondStore, updateConflictId)).Note!;
            Assert.Equal(firstSnapshot.UpdatedAtUtc, staleSnapshot.UpdatedAtUtc);
            Assert.Equal(firstSnapshot.Revision, staleSnapshot.Revision);
            Assert.Equal(NoteOperationStatus.Completed,
                await operations.UpdateAsync(workspaceId, firstStore, firstSnapshot, "first write"));
            Assert.Equal(NoteOperationStatus.Conflict,
                await operations.UpdateAsync(workspaceId, secondStore, staleSnapshot, "stale overwrite"));

            const string deleteConflictId = "10000000000000000000000000000002";
            Assert.True(WorkspaceNote.TryCreateStored(deleteConflictId, "before delete", fixedTicks, fixedTicks, 0,
                out var deleteConflictNote));
            await firstStore.CreateNoteAsync(deleteConflictNote!);
            var deleteSnapshot = (await operations.GetAsync(workspaceId, firstStore, deleteConflictId)).Note!;
            var staleUpdateSnapshot = (await operations.GetAsync(workspaceId, secondStore, deleteConflictId)).Note!;
            Assert.Equal(deleteSnapshot.UpdatedAtUtc, staleUpdateSnapshot.UpdatedAtUtc);
            Assert.Equal(NoteOperationStatus.Completed,
                await operations.DeleteAsync(workspaceId, firstStore, deleteSnapshot));
            Assert.Equal(NoteOperationStatus.Conflict,
                await operations.UpdateAsync(workspaceId, secondStore, staleUpdateSnapshot, "must not resurrect"));

            const string updateDeleteConflictId = "10000000000000000000000000000003";
            Assert.True(WorkspaceNote.TryCreateStored(updateDeleteConflictId, "before edit", fixedTicks, fixedTicks, 0,
                out var updateDeleteNote));
            await firstStore.CreateNoteAsync(updateDeleteNote!);
            var winningUpdate = (await operations.GetAsync(workspaceId, firstStore, updateDeleteConflictId)).Note!;
            var staleDelete = (await operations.GetAsync(workspaceId, secondStore, updateDeleteConflictId)).Note!;
            Assert.Equal(winningUpdate.UpdatedAtUtc, staleDelete.UpdatedAtUtc);
            Assert.Equal(NoteOperationStatus.Completed,
                await operations.UpdateAsync(workspaceId, firstStore, winningUpdate, "kept edit"));
            Assert.Equal(NoteOperationStatus.Conflict,
                await operations.DeleteAsync(workspaceId, secondStore, staleDelete));

            var reopened = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var reopenedNotes = await reopened.Notes.ListNotesAsync();
            Assert.Equal("first write", Assert.Single(reopenedNotes, note => note.Id == updateConflictId).Content);
            Assert.DoesNotContain(reopenedNotes, note => note.Id == deleteConflictId);
            Assert.Equal("kept edit", Assert.Single(reopenedNotes, note => note.Id == updateDeleteConflictId).Content);
        }
        finally { Directory.Delete(dataRoot, recursive: true); }
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [Trait("Suite", "Integration")]
    public async Task StoredHigherRevisionRejectsStaleUpdateWhenUpdatedAtIsEqualOrEarlier(long tickOffset)
    {
        var dataRoot = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var firstSession = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var secondSession = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var firstStore = ((IWorkspaceSession)firstSession).Notes;
            var secondStore = ((IWorkspaceSession)secondSession).Notes;
            var operations = new NoteOperations();
            var createdTicks = new DateTimeOffset(2026, 12, 9, 12, 30, 0, TimeSpan.Zero).UtcTicks;
            var originalUpdatedTicks = new DateTimeOffset(2026, 12, 10, 12, 30, 0, TimeSpan.Zero).UtcTicks;
            const string noteId = "30000000000000000000000000000001";
            Assert.True(WorkspaceNote.TryCreateStored(noteId, "original", createdTicks, originalUpdatedTicks, 0,
                out var note));
            await firstStore.CreateNoteAsync(note!);

            var winningSnapshot = (await operations.GetAsync(workspaceId, firstStore, noteId)).Note!;
            var staleSnapshot = (await operations.GetAsync(workspaceId, secondStore, noteId)).Note!;
            Assert.Equal(winningSnapshot.UpdatedAtUtc, staleSnapshot.UpdatedAtUtc);
            Assert.Equal(winningSnapshot.Revision, staleSnapshot.Revision);
            Assert.Equal(NoteOperationStatus.Completed,
                await operations.UpdateAsync(workspaceId, firstStore, winningSnapshot, "committed newer revision"));

            // Infrastructure fixture changes only the persisted clock value after the committed revision.
            // No production clock hook or timing assumption is involved.
            var workspacePath = Path.Combine(dataRoot, workspaceId.Value, "workspace.sqlite");
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE notes SET updated_utc_ticks=$updated WHERE note_id=$id AND revision=$revision;";
                command.Parameters.AddWithValue("$updated", originalUpdatedTicks + tickOffset);
                command.Parameters.AddWithValue("$id", noteId);
                command.Parameters.AddWithValue("$revision", winningSnapshot.Revision + 1);
                Assert.Equal(1, command.ExecuteNonQuery());
            }

            var storedNewer = (await operations.GetAsync(workspaceId, firstStore, noteId)).Note!;
            Assert.True(storedNewer.Revision > staleSnapshot.Revision);
            Assert.Equal(originalUpdatedTicks + tickOffset, storedNewer.UpdatedAtUtc.UtcTicks);
            Assert.Equal(tickOffset == 0
                    ? staleSnapshot.UpdatedAtUtc
                    : staleSnapshot.UpdatedAtUtc.AddTicks(tickOffset),
                storedNewer.UpdatedAtUtc);

            Assert.Equal(NoteOperationStatus.Conflict,
                await operations.UpdateAsync(workspaceId, secondStore, staleSnapshot, "stale overwrite"));
            var persisted = (await operations.GetAsync(workspaceId, firstStore, noteId)).Note!;
            Assert.Equal("committed newer revision", persisted.Content);
            Assert.Equal(storedNewer.Revision, persisted.Revision);
            Assert.Equal(storedNewer.UpdatedAtUtc, persisted.UpdatedAtUtc);
        }
        finally { Directory.Delete(dataRoot, recursive: true); }
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-note-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return Path.GetFullPath(path);
    }

    private static async Task RunNoteTestHostAsync(string role, string root, string workspaceId, string noteId,
        string witnessToken)
    {
        // Run this exact assembly from its actual output directory, regardless of whether the parent is Debug or Release.
        var testAssemblyPath = typeof(WorkspaceNoteTests).Assembly.Location;
        Assert.True(File.Exists(testAssemblyPath));
        var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("vstest");
        startInfo.ArgumentList.Add(testAssemblyPath);
        startInfo.ArgumentList.Add(
            $"--TestCaseFilter:FullyQualifiedName={typeof(WorkspaceNoteTests).FullName}.{nameof(NotePersistsAcrossWriterAndReaderTestHostProcesses)}");
        startInfo.Environment["MAIKSB_NOTE_PROCESS_ROLE"] = role;
        startInfo.Environment["MAIKSB_NOTE_PROCESS_ROOT"] = root;
        startInfo.Environment["MAIKSB_NOTE_PROCESS_WORKSPACE_ID"] = workspaceId;
        startInfo.Environment["MAIKSB_NOTE_PROCESS_NOTE_ID"] = noteId;
        startInfo.Environment["MAIKSB_NOTE_PROCESS_WITNESS"] = witnessToken;
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["AVALONIA_TELEMETRY_OPTOUT"] = "1";

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start the {role} note test host.");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw new TimeoutException($"The {role} note test host exceeded its 90-second timeout.");
        }

        var output = await outputTask;
        var error = await errorTask;
        AssertChildHostSucceeded(process.ExitCode, output, error, ExecutionWitnessPath(root, role), witnessToken);
    }

    private static string ExecutionWitnessPath(string root, string role) =>
        Path.Combine(root, $"{role}.execution-witness");

    private static string CreateWitnessToken() => Guid.NewGuid().ToString("N");

    private static async Task WriteExecutionWitnessAsync(string root, string role, string witnessToken)
    {
        var path = ExecutionWitnessPath(root, role);
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 4096, options: FileOptions.Asynchronous);
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(witnessToken);
    }

    private static void AssertChildHostSucceeded(int exitCode, string output, string error, string witnessPath,
        string expectedWitness)
    {
        if (exitCode != 0)
            throw new InvalidOperationException($"A note test host exited with {exitCode}.\n{output}\n{error}");
        if (!File.Exists(witnessPath))
            throw new InvalidOperationException("A child test host exited successfully without an execution witness.");

        var actualWitness = File.ReadAllText(witnessPath);
        if (!string.Equals(actualWitness, expectedWitness, StringComparison.Ordinal))
            throw new InvalidOperationException("A child test host produced a missing or mismatched execution witness.");
    }

}
