using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Restores schema-8 authoritative snapshots as newly identified, passive workspaces.</summary>
public sealed class WorkspaceSnapshotRestorer : IWorkspaceSnapshotRestorer
{
    private const string MarkerName = ".maiksb-workspace-id";
    private const string ConversationPrefix = "chat.conversation.v1:";

    /// <inheritdoc />
    public async Task<WorkspaceRestoreResult> RestoreAsync(string snapshotPath, string targetRoot,
        CancellationToken cancellationToken = default)
    {
        string? stagingRoot = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input = Path.GetFullPath(snapshotPath);
            var target = Path.GetFullPath(targetRoot);
            var parent = Path.GetDirectoryName(target);
            if (File.Exists(target) || Directory.Exists(target))
                return new WorkspaceRestoreResult(WorkspaceRestoreStatus.TargetExists);
            if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
                return new WorkspaceRestoreResult(WorkspaceRestoreStatus.Failed);

            EnsureStandaloneSnapshot(input);
            var sourceId = ReadWorkspaceId(input);
            WorkspaceDatabaseFiles.ValidateWorkspaceSnapshotReadOnly(input, sourceId);
            EnsureIntegrity(input);
            cancellationToken.ThrowIfCancellationRequested();

            var newId = WorkspaceId.Create();
            stagingRoot = Path.Combine(parent, $".{Path.GetFileName(target)}.restore-{Guid.NewGuid():N}.tmp");
            CreatePrivateDirectory(stagingRoot);
            var databaseDirectory = Path.Combine(stagingRoot, newId.Value);
            CreatePrivateDirectory(databaseDirectory);
            var workspaceFile = Path.Combine(databaseDirectory, "workspace.sqlite");
            File.Copy(input, workspaceFile, overwrite: false);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(workspaceFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            RewriteWorkspaceIdentity(workspaceFile, sourceId, newId, cancellationToken);
            WorkspaceDatabaseFiles.ValidateWorkspaceSnapshotReadOnly(workspaceFile, newId);
            EnsureIntegrity(workspaceFile);

            cancellationToken.ThrowIfCancellationRequested();
            await using (var marker = new FileStream(Path.Combine(stagingRoot, MarkerName), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                var bytes = Encoding.ASCII.GetBytes(newId.Value);
                await marker.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await marker.FlushAsync(cancellationToken).ConfigureAwait(false);
                marker.Flush(flushToDisk: true);
            }

            // Opening the staged marker and store validates the identity and both role files before publication.
            var identity = await new MaiksB.Studio.Infrastructure.Workspaces.WorkspaceIdentityResolver()
                .ResolveAsync(stagingRoot, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(identity.Id.Value, newId.Value, StringComparison.Ordinal))
                return new WorkspaceRestoreResult(WorkspaceRestoreStatus.Rejected);
            var session = await new WorkspaceStoreFactory().OpenAsync(stagingRoot, newId, cancellationToken)
                .ConfigureAwait(false);
            await ValidateRestoredSessionAsync(session, newId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            try { Directory.Move(stagingRoot, target); }
            catch (IOException) when (File.Exists(target) || Directory.Exists(target))
            {
                return new WorkspaceRestoreResult(WorkspaceRestoreStatus.TargetExists);
            }
            stagingRoot = null;
            return new WorkspaceRestoreResult(WorkspaceRestoreStatus.Restored, newId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new WorkspaceRestoreResult(WorkspaceRestoreStatus.Cancelled);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or
                                          WorkspaceDatabaseException or WorkspaceOpenRejectedException or SqliteException or
                                          NotSupportedException or System.Security.SecurityException or InvalidOperationException or
                                          KeyNotFoundException or FormatException or JsonException)
        {
            return new WorkspaceRestoreResult(WorkspaceRestoreStatus.Rejected);
        }
        finally
        {
            if (stagingRoot is not null)
            {
                try { if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
            }
        }
    }

    private static WorkspaceId ReadWorkspaceId(string path)
    {
        using var connection = Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, kind FROM workspace_identity;";
        using var reader = command.ExecuteReader();
        if (!reader.Read() || !WorkspaceId.TryParse(reader.GetString(0), out var id) ||
            !string.Equals(reader.GetString(1), "workspace", StringComparison.Ordinal) || reader.Read())
            throw new WorkspaceDatabaseException("Ungültige Workspace-Identität.");
        return id;
    }

    private static void EnsureStandaloneSnapshot(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
            throw new WorkspaceDatabaseException("Der Snapshot fehlt oder ist leer.");
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            if (File.Exists(path + suffix))
                throw new WorkspaceDatabaseException("Der Snapshot enthält nicht unterstützte SQLite-Sidecars.");
    }

    private static void RewriteWorkspaceIdentity(string path, WorkspaceId sourceId, WorkspaceId targetId,
        CancellationToken cancellationToken)
    {
        using var connection = Open(path, SqliteOpenMode.ReadWrite);
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var identity = connection.CreateCommand())
            {
                identity.Transaction = transaction;
                identity.CommandText = "UPDATE workspace_identity SET id=$target WHERE id=$source AND kind='workspace';";
                identity.Parameters.AddWithValue("$target", targetId.Value);
                identity.Parameters.AddWithValue("$source", sourceId.Value);
                if (identity.ExecuteNonQuery() != 1) throw new WorkspaceDatabaseException("Workspace-Identität stimmt nicht.");
            }
            using (var grants = connection.CreateCommand())
            {
                grants.Transaction = transaction;
                grants.CommandText = "UPDATE source_grants SET enabled=0;";
                grants.ExecuteNonQuery();
            }
            using (var bookmarks = connection.CreateCommand())
            {
                bookmarks.Transaction = transaction;
                bookmarks.CommandText = "SELECT workspace_id FROM bookmarks WHERE workspace_id<>$source LIMIT 1;";
                bookmarks.Parameters.AddWithValue("$source", sourceId.Value);
                if (bookmarks.ExecuteScalar() is not null) throw new WorkspaceDatabaseException("Inkonsistente Lesezeichenreferenz.");
            }
            using (var bookmarks = connection.CreateCommand())
            {
                bookmarks.Transaction = transaction;
                bookmarks.CommandText = "UPDATE bookmarks SET workspace_id=$target WHERE workspace_id=$source;";
                bookmarks.Parameters.AddWithValue("$target", targetId.Value);
                bookmarks.Parameters.AddWithValue("$source", sourceId.Value);
                bookmarks.ExecuteNonQuery();
            }
            using (var notes = connection.CreateCommand())
            {
                notes.Transaction = transaction;
                notes.CommandText = "SELECT note_id FROM notes WHERE source_workspace_id IS NOT NULL AND source_workspace_id<>$source LIMIT 1;";
                notes.Parameters.AddWithValue("$source", sourceId.Value);
                if (notes.ExecuteScalar() is not null) throw new WorkspaceDatabaseException("Inkonsistente Notizreferenz.");
            }
            using (var notes = connection.CreateCommand())
            {
                notes.Transaction = transaction;
                notes.CommandText = "UPDATE notes SET source_workspace_id=$target WHERE source_workspace_id=$source;";
                notes.Parameters.AddWithValue("$target", targetId.Value);
                notes.Parameters.AddWithValue("$source", sourceId.Value);
                notes.ExecuteNonQuery();
            }
            RewriteConversationWorkspaceIds(connection, transaction, sourceId, targetId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }

    private static void RewriteConversationWorkspaceIds(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId sourceId, WorkspaceId targetId, CancellationToken cancellationToken)
    {
        var replacements = new List<(string Key, string Value)>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,$prefixLength)=$prefix ORDER BY key;";
            read.Parameters.AddWithValue("$prefixLength", ConversationPrefix.Length);
            read.Parameters.AddWithValue("$prefix", ConversationPrefix);
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = reader.GetString(0);
                var json = reader.GetString(1);
                if (!WorkspaceConversation.TryParseStorageJson(json, out var conversation) || conversation is null ||
                    !string.Equals(key, ConversationPrefix + conversation.Id, StringComparison.Ordinal) ||
                    !string.Equals(conversation.WorkspaceId, sourceId.Value, StringComparison.Ordinal))
                    throw new WorkspaceDatabaseException("Inkonsistenter Gesprächseintrag.");
                replacements.Add((key, RewriteConversationWorkspaceId(json, targetId)));
            }
        }
        foreach (var (key, value) in replacements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
            update.Parameters.AddWithValue("$value", value);
            update.Parameters.AddWithValue("$key", key);
            if (update.ExecuteNonQuery() != 1) throw new WorkspaceDatabaseException("Gesprächseintrag änderte sich.");
        }
    }

    private static string RewriteConversationWorkspaceId(string json, WorkspaceId targetId)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new WorkspaceDatabaseException("Ungültiger Gesprächseintrag.");
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                writer.WritePropertyName(property.Name);
                if (string.Equals(property.Name, "WorkspaceId", StringComparison.Ordinal))
                    writer.WriteStringValue(targetId.Value);
                else
                    property.Value.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static async Task ValidateRestoredSessionAsync(IWorkspaceSession session, WorkspaceId id,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(session.Id, id.Value, StringComparison.Ordinal))
            throw new WorkspaceOpenRejectedException();
        var grants = await session.GetSourceGrantsAsync(id.Value, cancellationToken).ConfigureAwait(false);
        if (grants.Any(grant => grant.IsEnabled || !IsValidPassiveGrant(grant)))
            throw new WorkspaceOpenRejectedException();
        if ((await session.GetIndexedSourceIdsAsync(id.Value, cancellationToken).ConfigureAwait(false)).Count != 0)
            throw new WorkspaceOpenRejectedException();
        _ = await session.Notes.ListNotesAsync(cancellationToken).ConfigureAwait(false);
        _ = await session.ListBookmarksAsync(id.Value, cancellationToken).ConfigureAwait(false);
        var paths = await ((IWorkspaceLearningPathStore)session).ListLearningPathsAsync(cancellationToken).ConfigureAwait(false);
        var workspaceFile = ((WorkspaceStore)session).WorkspaceFilePath;
        ValidateLearningRelationships(workspaceFile, paths.Select(path => path.Id).ToHashSet(StringComparer.Ordinal),
            cancellationToken);
        foreach (var path in paths)
        {
            var lessons = await ((IWorkspaceLearningLessonStore)session).ListLessonsAsync(path.Id, cancellationToken).ConfigureAwait(false);
            foreach (var lesson in lessons)
            {
                _ = await ((IWorkspaceLearningExerciseStore)session).ListExercisesAsync(lesson.Id, cancellationToken).ConfigureAwait(false);
                _ = await ((IWorkspaceLearningFlashcardStore)session).ListFlashcardsAsync(lesson.Id, cancellationToken).ConfigureAwait(false);
            }
        }
        _ = await ((IWorkspaceResearchExperimentStore)session).ListResearchExperimentsAsync(cancellationToken).ConfigureAwait(false);
        using (var workspace = Open(workspaceFile, SqliteOpenMode.ReadOnly))
        using (var conversations = workspace.CreateCommand())
        {
            conversations.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,$prefixLength)=$prefix;";
            conversations.Parameters.AddWithValue("$prefixLength", ConversationPrefix.Length);
            conversations.Parameters.AddWithValue("$prefix", ConversationPrefix);
            using var reader = conversations.ExecuteReader();
            while (reader.Read())
            {
                if (!WorkspaceConversation.TryParseStorageJson(reader.GetString(1), out var parsed) || parsed is null ||
                    !string.Equals(reader.GetString(0), ConversationPrefix + parsed.Id, StringComparison.Ordinal) ||
                    !string.Equals(parsed.WorkspaceId, id.Value, StringComparison.Ordinal))
                    throw new WorkspaceDatabaseException("Inkonsistenter Gesprächseintrag.");
            }
        }
        using var connection = Open(Path.Combine(Path.GetDirectoryName(workspaceFile)!, "index.sqlite"), SqliteOpenMode.ReadOnly);
        EnsureIntegrity(connection);
    }

    private static void ValidateLearningRelationships(string workspaceFile, IReadOnlySet<string> pathIds,
        CancellationToken cancellationToken)
    {
        using var connection = Open(workspaceFile, SqliteOpenMode.ReadOnly);
        ValidateOwnedValues(connection, "learning.lesson.v1:", "PathId", pathIds, cancellationToken);
        var lessonIds = ReadOwnedIds(connection, "learning.lesson.v1:", "PathId", pathIds, cancellationToken);
        ValidateOwnedValues(connection, "learning.exercise.v1:", "LessonId", lessonIds, cancellationToken);
        ValidateOwnedValues(connection, "learning.flashcard.v1:", "LessonId", lessonIds, cancellationToken);
    }

    private static HashSet<string> ReadOwnedIds(SqliteConnection connection, string prefix, string ownerProperty,
        IReadOnlySet<string> owners, CancellationToken cancellationToken)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,$length)=$prefix;";
        command.Parameters.AddWithValue("$length", prefix.Length);
        command.Parameters.AddWithValue("$prefix", prefix);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(reader.GetString(1));
            var root = document.RootElement;
            var id = root.GetProperty("Id").GetString();
            var owner = root.GetProperty(ownerProperty).GetString();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(owner) ||
                !string.Equals(reader.GetString(0), prefix + id, StringComparison.Ordinal) || !owners.Contains(owner))
                throw new WorkspaceDatabaseException("Inkonsistente Lernreferenz.");
            ids.Add(id);
        }
        return ids;
    }

    private static void ValidateOwnedValues(SqliteConnection connection, string prefix, string ownerProperty,
        IReadOnlySet<string> owners, CancellationToken cancellationToken) =>
        _ = ReadOwnedIds(connection, prefix, ownerProperty, owners, cancellationToken);

    private static void EnsureIntegrity(string path)
    {
        using var connection = Open(path, SqliteOpenMode.ReadOnly);
        EnsureIntegrity(connection);
    }

    private static void EnsureIntegrity(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        if (!string.Equals(command.ExecuteScalar() as string, "ok", StringComparison.Ordinal))
            throw new WorkspaceDatabaseException("SQLite-Integritätsprüfung fehlgeschlagen.");
    }

    private static bool IsValidPassiveGrant(MaiksB.Studio.Core.Sources.SourceGrant grant) =>
        Guid.TryParseExact(grant.SourceId, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), grant.SourceId, StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(grant.Root) && Path.IsPathFullyQualified(grant.Root);

    private static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString());
        connection.Open();
        return connection;
    }
}
