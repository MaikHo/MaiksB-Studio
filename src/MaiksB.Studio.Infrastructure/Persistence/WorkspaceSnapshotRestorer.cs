using System.Runtime.InteropServices;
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
    private readonly Action<string, string>? _beforePublish;

    /// <summary>Creates a restorer using the platform's native no-replace publication support.</summary>
    public WorkspaceSnapshotRestorer() { }

    internal WorkspaceSnapshotRestorer(Action<string, string> beforePublish) =>
        _beforePublish = beforePublish ?? throw new ArgumentNullException(nameof(beforePublish));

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
            var candidateStagingRoot = Path.Combine(parent, $".{Path.GetFileName(target)}.restore-{Guid.NewGuid():N}.tmp");
            if (!TryCreatePrivateDirectory(candidateStagingRoot))
                return new WorkspaceRestoreResult(WorkspaceRestoreStatus.Failed);
            stagingRoot = candidateStagingRoot;
            var databaseDirectory = Path.Combine(stagingRoot, newId.Value);
            if (!TryCreatePrivateDirectory(databaseDirectory))
                throw new IOException("Could not exclusively reserve the workspace database directory.");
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

            _beforePublish?.Invoke(stagingRoot, target);
            cancellationToken.ThrowIfCancellationRequested();
            if (!NoReplaceDirectoryPublisher.TryPublish(stagingRoot, target))
                return new WorkspaceRestoreResult(WorkspaceRestoreStatus.TargetExists);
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
                                          KeyNotFoundException or FormatException or JsonException or DllNotFoundException or
                                          EntryPointNotFoundException or BadImageFormatException)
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
                using var version = connection.CreateCommand();
                version.Transaction = transaction;
                version.CommandText = "PRAGMA user_version;";
                grants.CommandText = Convert.ToInt32(version.ExecuteScalar()) >= 10
                    ? "UPDATE source_grants SET enabled=0,access_mode=0;"
                    : "UPDATE source_grants SET enabled=0;";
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
            RewriteLearningAttemptWorkspaceIds(connection, transaction, sourceId, targetId, cancellationToken);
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
                replacements.Add((key, RewriteStoredWorkspaceId(json, targetId)));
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

    // Attempts are independent authoritative values. Validate the original identity before replacing only
    // the typed identity field; do not activate any source grants or rewrite opaque authored content.
    private static void RewriteLearningAttemptWorkspaceIds(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId sourceId, WorkspaceId targetId, CancellationToken cancellationToken)
    {
        string? afterKey = null;
        const int pageSize = 128;
        while (true)
        {
            var page = WorkspaceLearningExerciseAttemptStore.ReadAttemptRows(connection, transaction,
                cancellationToken, afterKey, pageSize).ToArray();
            if (page.Length == 0) return;
            foreach (var (key, json, attempt) in page)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!string.Equals(attempt.WorkspaceId, sourceId.Value, StringComparison.Ordinal))
                    throw new WorkspaceDatabaseException("Inkonsistenter Übungsversuch.");
                using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                update.Parameters.AddWithValue("$value", WorkspaceLearningExerciseAttemptStore.RewriteAttemptWorkspaceId(json, targetId));
                update.Parameters.AddWithValue("$key", key);
                if (update.ExecuteNonQuery() != 1) throw new WorkspaceDatabaseException("Übungsversuch änderte sich.");
            }
            afterKey = page[^1].Key;
        }
    }

    private static string RewriteStoredWorkspaceId(string json, WorkspaceId targetId)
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
        if (grants.Any(grant => grant.IsEnabled || grant.AccessMode != MaiksB.Studio.Core.Sources.SourceAccessMode.ReadOnly || !IsValidPassiveGrant(grant)))
            throw new WorkspaceOpenRejectedException();
        if ((await session.GetIndexedSourceIdsAsync(id.Value, cancellationToken).ConfigureAwait(false)).Count != 0)
            throw new WorkspaceOpenRejectedException();
        _ = await session.Notes.ListNotesAsync(cancellationToken).ConfigureAwait(false);
        _ = await session.ListBookmarksAsync(id.Value, cancellationToken).ConfigureAwait(false);
        var paths = await ((IWorkspaceLearningPathStore)session).ListLearningPathsAsync(cancellationToken).ConfigureAwait(false);
        var workspaceFile = ((WorkspaceStore)session).WorkspaceFilePath;
        ValidateLearningRelationships(workspaceFile, id, paths.Select(path => path.Id).ToHashSet(StringComparer.Ordinal),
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

    private static void ValidateLearningRelationships(string workspaceFile, WorkspaceId workspaceId, IReadOnlySet<string> pathIds,
        CancellationToken cancellationToken)
    {
        using var connection = Open(workspaceFile, SqliteOpenMode.ReadOnly);
        var lessonIds = new HashSet<string>(StringComparer.Ordinal);
        var lessonPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        var referenceOwners = new Dictionary<string, LearningSourceOwner>(StringComparer.Ordinal);
        void RegisterOwner(LearningSourceOwnerKind kind, string path, string? lesson, string item)
        {
            if (!LearningSourceOwner.TryCreate(kind, path, lesson, item, out var owner) ||
                !referenceOwners.TryAdd(WorkspaceLearningSourceReferenceStore.Key(owner!), owner!))
                throw new WorkspaceDatabaseException("Inkonsistente Lernquellenreferenz.");
        }
        foreach (var path in pathIds) RegisterOwner(LearningSourceOwnerKind.Path, path, null, path);
        foreach (var (key, json) in ReadLearningValues(connection, "learning.lesson.v1:", cancellationToken))
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            EnsureUniqueLearningProperties(root, nameof(WorkspaceLearningLesson.Id), nameof(WorkspaceLearningLesson.PathId),
                nameof(WorkspaceLearningLesson.Title), nameof(WorkspaceLearningLesson.Text),
                nameof(WorkspaceLearningLesson.IsCompleted), "CreatedAtUtcTicks");
            var id = RequiredString(root, nameof(WorkspaceLearningLesson.Id));
            var pathId = RequiredString(root, nameof(WorkspaceLearningLesson.PathId));
            var title = RequiredString(root, nameof(WorkspaceLearningLesson.Title));
            var text = OptionalString(root, nameof(WorkspaceLearningLesson.Text));
            var completed = OptionalBoolean(root, nameof(WorkspaceLearningLesson.IsCompleted));
            var ticks = RequiredInt64(root, "CreatedAtUtcTicks");
            if (!string.Equals(key, "learning.lesson.v1:" + id, StringComparison.Ordinal) ||
                !pathIds.Contains(pathId) || !lessonIds.Add(id) ||
                !WorkspaceLearningLesson.TryCreateStored(id, pathId, title, text, ticks, out _, completed))
                throw new WorkspaceDatabaseException("Inkonsistente Lernreferenz.");
            lessonPaths.Add(id, pathId);
            RegisterOwner(LearningSourceOwnerKind.Lesson, pathId, id, id);
        }

        var exerciseCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var exerciseLessons = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, json) in ReadLearningValues(connection, "learning.exercise.v1:", cancellationToken))
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            EnsureUniqueLearningProperties(root, nameof(WorkspaceLearningExercise.Id), nameof(WorkspaceLearningExercise.LessonId),
                nameof(WorkspaceLearningExercise.Prompt), nameof(WorkspaceLearningExercise.SolutionHint),
                "CreatedAtUtcTicks");
            var id = RequiredString(root, nameof(WorkspaceLearningExercise.Id));
            var lessonId = RequiredString(root, nameof(WorkspaceLearningExercise.LessonId));
            var prompt = RequiredString(root, nameof(WorkspaceLearningExercise.Prompt));
            var hint = OptionalString(root, nameof(WorkspaceLearningExercise.SolutionHint));
            var ticks = RequiredInt64(root, "CreatedAtUtcTicks");
            if (!string.Equals(key, "learning.exercise.v1:" + id, StringComparison.Ordinal) ||
                !lessonIds.Contains(lessonId) ||
                !WorkspaceLearningExercise.TryCreateStored(id, lessonId, prompt, hint, ticks, out _))
                throw new WorkspaceDatabaseException("Inkonsistente Lernreferenz.");
            if (!exerciseLessons.TryAdd(id, lessonId))
                throw new WorkspaceDatabaseException("Inkonsistente Übungs-ID.");
            IncrementLearningCount(exerciseCounts, lessonId, WorkspaceLearningExercise.MaximumPerLesson);
            RegisterOwner(LearningSourceOwnerKind.Exercise, lessonPaths[lessonId], lessonId, id);
        }

        var attemptCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (_, _, attempt) in WorkspaceLearningExerciseAttemptStore.ReadAttemptRows(connection, null, cancellationToken))
        {
            if (!string.Equals(attempt.WorkspaceId, workspaceId.Value, StringComparison.Ordinal) ||
                !exerciseLessons.TryGetValue(attempt.ExerciseId, out var ownerLesson) ||
                !string.Equals(ownerLesson, attempt.LessonId, StringComparison.Ordinal))
                throw new WorkspaceDatabaseException("Inkonsistente Übungsversuch-Referenz.");
            IncrementLearningCount(attemptCounts, attempt.ExerciseId, WorkspaceLearningExerciseAttempt.MaximumPerExercise);
        }

        var flashcardCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (key, json) in ReadLearningValues(connection, "learning.flashcard.v1:", cancellationToken))
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            EnsureUniqueLearningProperties(root, nameof(WorkspaceLearningFlashcard.Id), nameof(WorkspaceLearningFlashcard.LessonId),
                nameof(WorkspaceLearningFlashcard.Front), nameof(WorkspaceLearningFlashcard.Back),
                "CreatedAtUtcTicks");
            var id = RequiredString(root, nameof(WorkspaceLearningFlashcard.Id));
            var lessonId = RequiredString(root, nameof(WorkspaceLearningFlashcard.LessonId));
            var front = RequiredString(root, nameof(WorkspaceLearningFlashcard.Front));
            var back = RequiredString(root, nameof(WorkspaceLearningFlashcard.Back));
            var ticks = RequiredInt64(root, "CreatedAtUtcTicks");
            if (!string.Equals(key, "learning.flashcard.v1:" + id, StringComparison.Ordinal) ||
                !lessonIds.Contains(lessonId) ||
                !WorkspaceLearningFlashcard.TryCreateStored(id, lessonId, front, back, ticks, out _))
                throw new WorkspaceDatabaseException("Inkonsistente Lernreferenz.");
            IncrementLearningCount(flashcardCounts, lessonId, WorkspaceLearningFlashcard.MaximumPerLesson);
            RegisterOwner(LearningSourceOwnerKind.Flashcard, lessonPaths[lessonId], lessonId, id);
        }
        WorkspaceLearningSourceReferenceStore.ValidateRestoredReferences(connection, workspaceId.Value, referenceOwners, cancellationToken);
    }

    private static IEnumerable<(string Key, string Json)> ReadLearningValues(SqliteConnection connection,
        string prefix, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        // SQLite does not equate TEXT and BLOB, so a textual prefix alone misses corrupt BLOB aliases.
        command.CommandText = """
            SELECT CASE WHEN typeof(key)='text' THEN key ELSE NULL END,
                   CASE WHEN typeof(key)='text' AND typeof(value)='text' THEN value ELSE NULL END
            FROM workspace_values
            WHERE substr(CAST(key AS BLOB),1,length(CAST($prefix AS BLOB)))=CAST($prefix AS BLOB)
                OR (typeof(key)='blob' AND substr(key,1,length($asciiPrefix))=$asciiPrefix);
            """;
        command.Parameters.AddWithValue("$prefix", prefix);
        command.Parameters.AddWithValue("$asciiPrefix", System.Text.Encoding.ASCII.GetBytes(prefix));
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.IsDBNull(0) || reader.IsDBNull(1))
                throw new WorkspaceDatabaseException("Ungültiger Lernwert in der Workspace-Datenbank.");
            yield return (reader.GetString(0), reader.GetString(1));
        }
    }

    private static void EnsureUniqueLearningProperties(JsonElement root, params string[] knownProperties)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new WorkspaceDatabaseException("Ungültiger Lernwert.");
        var known = knownProperties.ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (known.Contains(property.Name) && !seen.Add(property.Name))
                throw new WorkspaceDatabaseException("Mehrdeutige Lernfelder.");
    }

    private static string RequiredString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.String ||
            property.GetString() is not { } value)
            throw new WorkspaceDatabaseException("Ungültiger Lernwert.");
        return value;
    }

    private static string? OptionalString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var property) || property.ValueKind == JsonValueKind.Null) return null;
        if (property.ValueKind != JsonValueKind.String)
            throw new WorkspaceDatabaseException("Ungültiger Lernwert.");
        return property.GetString();
    }

    private static bool OptionalBoolean(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var property)) return false;
        if (property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new WorkspaceDatabaseException("Ungültiger Lernwert.");
        return property.GetBoolean();
    }

    private static long RequiredInt64(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.Number ||
            !property.TryGetInt64(out var value))
            throw new WorkspaceDatabaseException("Ungültiger Lernwert.");
        return value;
    }

    private static void IncrementLearningCount(IDictionary<string, int> counts, string lessonId, int maximum)
    {
        counts.TryGetValue(lessonId, out var current);
        var count = current + 1;
        if (count > maximum) throw new WorkspaceDatabaseException("Zu viele Lernwerte pro Lektion.");
        counts[lessonId] = count;
    }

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

    private static bool TryCreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (CreateDirectoryWindows(path, IntPtr.Zero)) return true;
            var error = Marshal.GetLastPInvokeError();
            if (error is 80 or 183) return false;
            throw new IOException("Could not exclusively reserve the staging directory.", new System.ComponentModel.Win32Exception(error));
        }
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            if (MakeDirectoryUnix(path, 0x1C0) == 0) return true; // 0700, subject only to a stricter umask.
            var error = Marshal.GetLastPInvokeError();
            if (error == 17) return false;
            throw new IOException("Could not exclusively reserve the staging directory.", new System.ComponentModel.Win32Exception(error));
        }
        throw new PlatformNotSupportedException("Exclusive private staging directories are not supported on this platform.");
    }

    // Deliberately use runtime marshalling to avoid enabling unsafe code for generated interop.
#pragma warning disable SYSLIB1054
    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "mkdir", SetLastError = true)]
    private static extern int MakeDirectoryUnix([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, uint mode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateDirectoryWindows(string path, IntPtr securityAttributes);
#pragma warning restore SYSLIB1054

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
