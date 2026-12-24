using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

/// <summary>Exercises only a detached, synthetic restore probe; it is not a product restore workflow.</summary>
public sealed class WorkspaceRestoreProbeTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DetachedRestoreRejectsBadSnapshotsPreservesExistingStateAndRebuildsFromFreshGrant()
    {
        var root = NewRoot();
        var liveRoot = Path.Combine(root, "live");
        var snapshotPath = Path.Combine(root, "snapshot.sqlite");
        var existingRoot = Path.Combine(root, "existing-target");
        var restoredRoot = Path.Combine(root, "detached-target");
        var sourceRoot = Path.Combine(root, "fresh-synthetic-source");
        Directory.CreateDirectory(liveRoot);
        Directory.CreateDirectory(sourceRoot);
        sourceRoot = ResolvePhysicalPath(sourceRoot);

        try
        {
            var workspaceId = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(liveRoot, workspaceId);
            var secondWorkspaceId = WorkspaceId.Create();
            var secondWorkspace = await WorkspaceStore.OpenAsync(liveRoot, secondWorkspaceId);
            await live.SetAsync("profile", "snapshot-value");
            var snapshotConversation = await new ConversationOperations().SaveAsync(workspaceId,
                live.Conversations,
                [new ConversationMessage(ConversationSpeaker.User, "snapshot question café"),
                 new ConversationMessage(ConversationSpeaker.Assistant, "snapshot answer 🙂")]);
            var secondWorkspaceConversation = await new ConversationOperations().SaveAsync(secondWorkspaceId,
                secondWorkspace.Conversations,
                [new ConversationMessage(ConversationSpeaker.User, "other workspace question"),
                 new ConversationMessage(ConversationSpeaker.Assistant, "other workspace answer")]);
            var createdNote = await new NoteOperations().CreateAsync(workspaceId,
                live.Notes, "synthetic note retained by snapshot probe");
            var snapshotNote = Assert.IsType<WorkspaceNote>(createdNote.Note);
            var inheritedSourceId = Guid.NewGuid().ToString("N");
            await live.GrantSourceAsync(inheritedSourceId, Path.Combine(root, "old-source-root"));
            Assert.True(BookmarkReference.TryCreate(workspaceId, inheritedSourceId, "old.md", new string('c', 64), out var inheritedReference));
            Assert.Equal(NoteOperationStatus.Completed,
                (await new NoteOperations().SetSourceReferenceAsync(workspaceId, live.Notes, snapshotNote, inheritedReference)).Status);
            snapshotNote = Assert.IsType<WorkspaceNote>(await live.Notes.GetNoteAsync(snapshotNote.Id));
            await live.SetIndexEntryAsync("old-index-only", "must-not-be-restored");

            var snapshot = await new CreateWorkspaceSnapshot().ExecuteAsync(workspaceId,
                (IWorkspaceSnapshotStore)live, snapshotPath);
            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshot.Status);

            var laterConversation = await new ConversationOperations().SaveAsync(workspaceId,
                live.Conversations,
                [new ConversationMessage(ConversationSpeaker.User, "later question"),
                 new ConversationMessage(ConversationSpeaker.Assistant, "later answer")]);

            var originalWorkspaceBytes = await File.ReadAllBytesAsync(live.WorkspaceFilePath);
            var snapshotBytes = await File.ReadAllBytesAsync(snapshotPath);
            Assert.True(IsValidWorkspaceSnapshotReadOnly(snapshotPath, workspaceId));
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath));

            // An already populated target models current state. Every rejection below must leave both roles byte-identical.
            var existing = await WorkspaceStore.OpenAsync(existingRoot, workspaceId);
            await existing.SetAsync("profile", "keep-current-value");
            await existing.SetIndexEntryAsync("existing-index", "keep-derived-state");
            var existingWorkspacePath = existing.WorkspaceFilePath;
            var existingIndexPath = Path.Combine(existingRoot, workspaceId.Value, "index.sqlite");
            var existingWorkspaceBytes = await File.ReadAllBytesAsync(existingWorkspacePath);
            var existingIndexBytes = await File.ReadAllBytesAsync(existingIndexPath);

            Assert.Equal(RestoreProbeDisposition.ExistingTarget,
                await RestoreProbeAsync(snapshotPath, workspaceId, existingRoot));

            var wrongIdentity = WorkspaceId.Create();
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(snapshotPath, wrongIdentity, existingRoot));

            var wrongRolePath = Path.Combine(liveRoot, workspaceId.Value, "index.sqlite");
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(wrongRolePath, workspaceId, existingRoot));

            var incompletePath = Path.Combine(root, "incomplete.sqlite");
            await File.WriteAllBytesAsync(incompletePath, snapshotBytes[..Math.Min(96, snapshotBytes.Length)]);
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(incompletePath, workspaceId, existingRoot));

            var collidedPath = Path.Combine(root, "collided.sqlite");
            File.Copy(snapshotPath, collidedPath);
            using (var collision = SqliteTestConnectionFactory.Open(collidedPath))
            using (var command = collision.CreateCommand())
            {
                command.CommandText = "CREATE TABLE unexpected_restore_collision (value TEXT);";
                command.ExecuteNonQuery();
            }
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(collidedPath, workspaceId, existingRoot));

            // A future schema must be rejected during the read-only preflight, before any target
            // directory or staging area exists. The input artifact is never normalized in place.
            var futureSchemaPath = Path.Combine(root, "future-schema.sqlite");
            File.Copy(snapshotPath, futureSchemaPath);
            using (var futureSchema = SqliteTestConnectionFactory.Open(futureSchemaPath))
            using (var command = futureSchema.CreateCommand())
            {
                command.CommandText = "PRAGMA user_version = 999;";
                command.ExecuteNonQuery();
            }
            var futureSchemaBytes = await File.ReadAllBytesAsync(futureSchemaPath);
            var futureTargetRoot = Path.Combine(root, "future-schema-target");
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(futureSchemaPath, workspaceId, futureTargetRoot));
            Assert.False(Directory.Exists(futureTargetRoot));
            Assert.Empty(Directory.EnumerateFileSystemEntries(root,
                Path.GetFileName(futureTargetRoot) + ".restore-staging-*"));
            Assert.Equal(futureSchemaBytes, await File.ReadAllBytesAsync(futureSchemaPath));

            Assert.Equal(existingWorkspaceBytes, await File.ReadAllBytesAsync(existingWorkspacePath));
            Assert.Equal(existingIndexBytes, await File.ReadAllBytesAsync(existingIndexPath));
            Assert.Equal(originalWorkspaceBytes, await File.ReadAllBytesAsync(live.WorkspaceFilePath));
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath));

            // This probe clones into an unmarked, separate test root with the embedded ID intact.
            // It deliberately does not call OpenWorkspace or create resources/watchers.
            var restored = await RestoreProbeAsync(snapshotPath, workspaceId, restoredRoot);
            Assert.Equal(RestoreProbeDisposition.Restored, restored);
            Assert.False(File.Exists(Path.Combine(restoredRoot, ".maiksb-workspace-id")));

            var target = await WorkspaceStore.OpenAsync(restoredRoot, workspaceId);
            Assert.Equal("snapshot-value", await target.GetAsync("profile"));
            var conversationOperations = new ConversationOperations();
            var copiedConversation = await conversationOperations.GetAsync(workspaceId, target.Conversations,
                snapshotConversation.Conversation!.Id);
            Assert.Equal(ConversationOperationStatus.Completed, copiedConversation.Status);
            Assert.Equal(snapshotConversation.Conversation.Messages, copiedConversation.Conversation!.Messages);
            Assert.Equal(ConversationOperationStatus.NotFound,
                (await conversationOperations.GetAsync(workspaceId, target.Conversations,
                    laterConversation.Conversation!.Id)).Status);
            Assert.Equal(ConversationOperationStatus.NotFound,
                (await conversationOperations.GetAsync(workspaceId, target.Conversations,
                    secondWorkspaceConversation.Conversation!.Id)).Status);
            var restoredNote = Assert.Single(await target.Notes.ListNotesAsync());
            Assert.Equal(snapshotNote.Id, restoredNote.Id);
            Assert.Equal(snapshotNote.Content, restoredNote.Content);
            Assert.Equal(snapshotNote.Revision, restoredNote.Revision);
            Assert.Equal(inheritedReference, restoredNote.SourceReference);
            Assert.Null(await target.GetIndexEntryAsync("old-index-only"));
            var inheritedGrants = await ((ISourceGrantStore)target).GetSourceGrantsAsync(workspaceId.Value,
                CancellationToken.None);
            Assert.False(Assert.Single(inheritedGrants).IsEnabled);
            Assert.Equal(inheritedSourceId, restoredNote.SourceReference!.SourceId);
            Assert.Empty(await target.GetEnabledSourceIdsAsync(workspaceId.Value, CancellationToken.None));
            Assert.Empty(await target.GetIndexedSourceIdsAsync(workspaceId.Value, CancellationToken.None));

            await target.RebuildIndexAsync();
            restoredNote = Assert.Single(await target.Notes.ListNotesAsync());
            Assert.Equal(snapshotNote.Id, restoredNote.Id);
            Assert.Equal(snapshotNote.Content, restoredNote.Content);
            Assert.Equal(snapshotNote.Revision, restoredNote.Revision);

            var freshSourceId = Guid.NewGuid().ToString("N");
            const string documentContent = "newly authorized restore reconstruction marker";
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "restored.md"), documentContent);
            var freshGrant = new SourceGrant(freshSourceId, sourceRoot, IsEnabled: true);
            await target.GrantSourceAsync(freshGrant.SourceId, freshGrant.Root);
            var reconciled = await new ReconcileSource(new MarkdownSourceScanner())
                .ExecuteAsync(target, workspaceId.Value, freshGrant);

            Assert.Equal(SourceReconciliationDisposition.Indexed, reconciled.Disposition);
            Assert.Equal([freshSourceId], await target.GetIndexedSourceIdsAsync(workspaceId.Value, CancellationToken.None));
            var hits = await target.SearchAsync(workspaceId.Value, "newly authorized restore reconstruction marker", 10,
                [freshSourceId], CancellationToken.None);
            Assert.Equal("restored.md", Assert.Single(hits).RelativePath);
            Assert.Equal(originalWorkspaceBytes, await File.ReadAllBytesAsync(live.WorkspaceFilePath));
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<RestoreProbeDisposition> RestoreProbeAsync(string snapshotPath, WorkspaceId workspaceId,
        string targetRoot)
    {
        if (!IsValidWorkspaceSnapshotReadOnly(snapshotPath, workspaceId))
            return RestoreProbeDisposition.Rejected;
        if (Directory.Exists(targetRoot))
            return RestoreProbeDisposition.ExistingTarget;

        var parent = Path.GetDirectoryName(Path.GetFullPath(targetRoot))!;
        Directory.CreateDirectory(parent);
        var stagingRoot = targetRoot + ".restore-staging-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stagingRoot);
        try
        {
            var workspaceDirectory = Path.Combine(stagingRoot, workspaceId.Value);
            Directory.CreateDirectory(workspaceDirectory);
            File.Copy(snapshotPath, Path.Combine(workspaceDirectory, "workspace.sqlite"), overwrite: false);

            // Direct store opening is only the persistence fixture. The normal OpenWorkspace/resources path is excluded.
            var staged = await WorkspaceStore.OpenAsync(stagingRoot, workspaceId);
            var grants = await ((ISourceGrantStore)staged).GetSourceGrantsAsync(workspaceId.Value,
                CancellationToken.None);
            foreach (var grant in grants.Where(grant => grant.IsEnabled))
                await staged.DisableSourceAsync(grant.SourceId);

            var rechecked = await ((ISourceGrantStore)staged).GetSourceGrantsAsync(workspaceId.Value,
                CancellationToken.None);
            if (rechecked.Any(grant => grant.IsEnabled))
                throw new InvalidOperationException("Inherited grants were not disabled in the detached probe.");

            Directory.Move(stagingRoot, targetRoot);
            return RestoreProbeDisposition.Restored;
        }
        catch
        {
            if (Directory.Exists(stagingRoot))
                Directory.Delete(stagingRoot, recursive: true);
            throw;
        }
    }

    private static bool IsValidWorkspaceSnapshotReadOnly(string path, WorkspaceId workspaceId)
    {
        try
        {
            // The shared Infrastructure verifier is read-only and rejects non-current schema, wrong role/ID,
            // incomplete table sets and unexpected schema objects before the fixture copies any input bytes.
            WorkspaceDatabaseFiles.ValidateWorkspaceSnapshotReadOnly(path, workspaceId);
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 2
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check;";
            return string.Equals(command.ExecuteScalar()?.ToString(), "ok", StringComparison.Ordinal);
        }
        catch (Exception error) when (error is WorkspaceDatabaseException or SqliteException or IOException or
                                           UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-restore-probe-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string ResolvePhysicalPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var current = Path.GetPathRoot(fullPath)!;
        foreach (var component in Path.GetRelativePath(current, fullPath)
                     .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                         StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(current, component);
            current = new DirectoryInfo(candidate).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? candidate;
        }

        return current;
    }

    private enum RestoreProbeDisposition
    {
        Rejected,
        ExistingTarget,
        Restored
    }
}
