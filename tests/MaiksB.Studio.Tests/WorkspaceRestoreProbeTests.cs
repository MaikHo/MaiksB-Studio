using MaiksB.Studio.Core.Sources;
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
            var live = await WorkspaceStore.OpenAsync(liveRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            await live.SetAsync("profile", "snapshot-value", cancellationToken: TestContext.Current.CancellationToken);
            var inheritedSourceId = Guid.NewGuid().ToString("N");
            await live.GrantSourceAsync(inheritedSourceId, Path.Combine(root, "old-source-root"), cancellationToken: TestContext.Current.CancellationToken);
            await live.SetIndexEntryAsync("old-index-only", "must-not-be-restored", cancellationToken: TestContext.Current.CancellationToken);

            var snapshot = await new CreateWorkspaceSnapshot().ExecuteAsync(workspaceId,
                (IWorkspaceSnapshotStore)live, snapshotPath, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshot.Status);

            var originalWorkspaceBytes = await File.ReadAllBytesAsync(live.WorkspaceFilePath, cancellationToken: TestContext.Current.CancellationToken);
            var snapshotBytes = await File.ReadAllBytesAsync(snapshotPath, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(IsValidWorkspaceSnapshotReadOnly(snapshotPath, workspaceId));
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath, cancellationToken: TestContext.Current.CancellationToken));

            // An already populated target models current state. Every rejection below must leave both roles byte-identical.
            var existing = await WorkspaceStore.OpenAsync(existingRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            await existing.SetAsync("profile", "keep-current-value", cancellationToken: TestContext.Current.CancellationToken);
            await existing.SetIndexEntryAsync("existing-index", "keep-derived-state", cancellationToken: TestContext.Current.CancellationToken);
            var existingWorkspacePath = existing.WorkspaceFilePath;
            var existingIndexPath = Path.Combine(existingRoot, workspaceId.Value, "index.sqlite");
            var existingWorkspaceBytes = await File.ReadAllBytesAsync(existingWorkspacePath, cancellationToken: TestContext.Current.CancellationToken);
            var existingIndexBytes = await File.ReadAllBytesAsync(existingIndexPath, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(RestoreProbeDisposition.ExistingTarget,
                await RestoreProbeAsync(snapshotPath, workspaceId, existingRoot));

            var wrongIdentity = WorkspaceId.Create();
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(snapshotPath, wrongIdentity, existingRoot));

            var wrongRolePath = Path.Combine(liveRoot, workspaceId.Value, "index.sqlite");
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(wrongRolePath, workspaceId, existingRoot));

            var incompletePath = Path.Combine(root, "incomplete.sqlite");
            await File.WriteAllBytesAsync(incompletePath, snapshotBytes[..Math.Min(96, snapshotBytes.Length)], cancellationToken: TestContext.Current.CancellationToken);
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
            var futureSchemaBytes = await File.ReadAllBytesAsync(futureSchemaPath, cancellationToken: TestContext.Current.CancellationToken);
            var futureTargetRoot = Path.Combine(root, "future-schema-target");
            Assert.Equal(RestoreProbeDisposition.Rejected,
                await RestoreProbeAsync(futureSchemaPath, workspaceId, futureTargetRoot));
            Assert.False(Directory.Exists(futureTargetRoot));
            Assert.Empty(Directory.EnumerateFileSystemEntries(root,
                Path.GetFileName(futureTargetRoot) + ".restore-staging-*"));
            Assert.Equal(futureSchemaBytes, await File.ReadAllBytesAsync(futureSchemaPath, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(existingWorkspaceBytes, await File.ReadAllBytesAsync(existingWorkspacePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(existingIndexBytes, await File.ReadAllBytesAsync(existingIndexPath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(originalWorkspaceBytes, await File.ReadAllBytesAsync(live.WorkspaceFilePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath, cancellationToken: TestContext.Current.CancellationToken));

            // This probe clones into an unmarked, separate test root with the embedded ID intact.
            // It deliberately does not call OpenWorkspace or create resources/watchers.
            var restored = await RestoreProbeAsync(snapshotPath, workspaceId, restoredRoot);
            Assert.Equal(RestoreProbeDisposition.Restored, restored);
            Assert.False(File.Exists(Path.Combine(restoredRoot, ".maiksb-workspace-id")));

            var target = await WorkspaceStore.OpenAsync(restoredRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal("snapshot-value", await target.GetAsync("profile", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Null(await target.GetIndexEntryAsync("old-index-only", cancellationToken: TestContext.Current.CancellationToken));
            var inheritedGrants = await ((ISourceGrantStore)target).GetSourceGrantsAsync(workspaceId.Value,
                CancellationToken.None);
            Assert.False(Assert.Single(inheritedGrants).IsEnabled);
            Assert.Empty(await target.GetEnabledSourceIdsAsync(workspaceId.Value, CancellationToken.None));
            Assert.Empty(await target.GetIndexedSourceIdsAsync(workspaceId.Value, CancellationToken.None));

            var freshSourceId = Guid.NewGuid().ToString("N");
            const string documentContent = "newly authorized restore reconstruction marker";
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "restored.md"), documentContent, cancellationToken: TestContext.Current.CancellationToken);
            var freshGrant = new SourceGrant(freshSourceId, sourceRoot, IsEnabled: true);
            await target.GrantSourceAsync(freshGrant.SourceId, freshGrant.Root, cancellationToken: TestContext.Current.CancellationToken);
            var reconciled = await new ReconcileSource(new MarkdownSourceScanner())
                .ExecuteAsync(target, workspaceId.Value, freshGrant, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(SourceReconciliationDisposition.Indexed, reconciled.Disposition);
            Assert.Equal([freshSourceId], await target.GetIndexedSourceIdsAsync(workspaceId.Value, CancellationToken.None));
            var hits = await target.SearchAsync(workspaceId.Value, "newly authorized restore reconstruction marker", 10,
                [freshSourceId], CancellationToken.None);
            Assert.Equal("restored.md", Assert.Single(hits).RelativePath);
            Assert.Equal(originalWorkspaceBytes, await File.ReadAllBytesAsync(live.WorkspaceFilePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath, cancellationToken: TestContext.Current.CancellationToken));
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
