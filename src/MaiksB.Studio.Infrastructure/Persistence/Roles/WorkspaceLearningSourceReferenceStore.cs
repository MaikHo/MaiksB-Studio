using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Authoritative literal learning citations stored separately from content and source grants.</summary>
internal sealed class WorkspaceLearningSourceReferenceStore(IWorkspaceDatabaseOpener database, WorkspaceId id)
    : IWorkspaceLearningSourceReferenceStore
{
    internal const string Prefix = "learning.source-refs.v1:";
    // A worst-case escaped UTF-16 citation can use six ASCII bytes per code unit; UTF-16 databases double these.
    private const int MaxJsonBytes = 131072;
    public string WorkspaceId => id.Value;

    public Task<LearningSourceReferenceResult> ReadAsync(LearningSourceOwner owner, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            using var connection = database.Open();
            using var transaction = connection.BeginTransaction(deferred: true);
            return Read(connection, transaction, owner, cancellationToken);
        }, cancellationToken);

    public Task<LearningSourceReferenceResult> SaveAsync(WorkspaceLearningSourceReferences expected,
        WorkspaceLearningSourceReferences replacement, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (expected.WorkspaceId != WorkspaceId || replacement.WorkspaceId != WorkspaceId)
            return Result(LearningSourceReferenceStatus.WorkspaceMismatch);
        if (expected.Owner != replacement.Owner)
            return Result(LearningSourceReferenceStatus.Invalid);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = Read(connection, transaction, expected.Owner, cancellationToken);
        if (current.Status != LearningSourceReferenceStatus.Completed) return current;
        if (!expected.Matches(current.Snapshot!)) return Result(LearningSourceReferenceStatus.Conflict);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value) ON CONFLICT(key) DO UPDATE SET value=excluded.value;";
        command.Parameters.AddWithValue("$key", Key(replacement.Owner));
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(replacement.References));
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return new LearningSourceReferenceResult(LearningSourceReferenceStatus.Completed, replacement);
    }, cancellationToken);

    internal LearningSourceReferenceResult Read(SqliteConnection connection, SqliteTransaction transaction,
        LearningSourceOwner owner, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!TargetExists(connection, transaction, owner)) return Result(LearningSourceReferenceStatus.NotFound);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // A BLOB key with the same encoded bytes is invalid, not an absent row.
        command.CommandText = """
            SELECT CASE WHEN typeof(key)='text' AND typeof(value)='text'
                AND length(CAST(value AS BLOB)) <= $max THEN value ELSE NULL END
            FROM workspace_values
            WHERE key=$key OR (typeof(key)='blob' AND (key=CAST($key AS BLOB) OR key=$asciiKey));
            """;
        var key = Key(owner);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$asciiKey", Encoding.ASCII.GetBytes(key));
        command.Parameters.AddWithValue("$max", MaxJsonBytes);
        using var reader = command.ExecuteReader();
        var values = reader.Read() ? reader.IsDBNull(0) ? throw InvalidRow() : ReadArray(reader.GetString(0)) : [];
        if (reader.Read()) throw InvalidRow();
        if (!WorkspaceLearningSourceReferences.TryCreate(WorkspaceId, owner, values, out var snapshot)) throw InvalidRow();
        return new(LearningSourceReferenceStatus.Completed, snapshot);
    }

    private static bool TargetExists(SqliteConnection connection, SqliteTransaction transaction, LearningSourceOwner owner)
    {
        using (var path = connection.CreateCommand())
        {
            path.Transaction = transaction;
            path.CommandText = """
                SELECT CASE WHEN typeof(path_id)='text' THEN path_id ELSE NULL END,
                       CASE WHEN typeof(name)='text' THEN name ELSE NULL END,
                       CASE WHEN typeof(created_utc_ticks)='integer' THEN created_utc_ticks ELSE NULL END
                FROM learning_paths WHERE path_id=$id OR
                    (typeof(path_id)='blob' AND (path_id=CAST($id AS BLOB) OR path_id=$asciiId));
                """;
            path.Parameters.AddWithValue("$id", owner.PathId);
            path.Parameters.AddWithValue("$asciiId", Encoding.ASCII.GetBytes(owner.PathId));
            using var reader = path.ExecuteReader();
            if (!reader.Read()) return false;
            if (WorkspaceValuesStore.ReadLearningPath(reader).Id != owner.PathId || reader.Read()) throw InvalidRow();
        }
        if (owner.Kind == LearningSourceOwnerKind.Path) return true;
        var lessonKey = "learning.lesson.v1:" + owner.LessonId;
        if (ReadParent(connection, transaction, lessonKey) is not { } lessonJson) return false;
        if (WorkspaceValuesStore.RestoreLesson(lessonKey, lessonJson).PathId != owner.PathId) return false;
        if (owner.Kind == LearningSourceOwnerKind.Lesson) return true;
        var itemKey = (owner.Kind == LearningSourceOwnerKind.Exercise ? "learning.exercise.v1:" : "learning.flashcard.v1:") + owner.ItemId;
        if (ReadParent(connection, transaction, itemKey) is not { } itemJson) return false;
        if (owner.Kind == LearningSourceOwnerKind.Exercise)
        {
            // Do not allow last-wins interpretation of a corrupt exercise relationship.
            using var document = JsonDocument.Parse(itemJson);
            var known = new HashSet<string>(["Id", "LessonId", "Prompt", "SolutionHint", "CreatedAtUtcTicks"], StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                document.RootElement.EnumerateObject().Any(p => known.Contains(p.Name) && !seen.Add(p.Name)))
                throw InvalidRow();
            return WorkspaceValuesStore.RestoreExercise(itemKey, itemJson).LessonId == owner.LessonId;
        }
        return WorkspaceValuesStore.RestoreFlashcard(itemKey, itemJson).LessonId == owner.LessonId;
    }

    private static string? ReadParent(SqliteConnection connection, SqliteTransaction transaction, string key)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT CASE WHEN typeof(key)='text' AND typeof(value)='text'
                AND length(CAST(value AS BLOB)) <= $max THEN value ELSE NULL END
            FROM workspace_values
            WHERE key=$key OR (typeof(key)='blob' AND (key=CAST($key AS BLOB) OR key=$asciiKey));
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$asciiKey", Encoding.ASCII.GetBytes(key));
        command.Parameters.AddWithValue("$max", MaxJsonBytes);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        if (reader.IsDBNull(0)) throw InvalidRow();
        var json = reader.GetString(0);
        if (reader.Read()) throw InvalidRow();
        return json;
    }

    internal static void ValidateRestoredReferences(SqliteConnection connection, string workspaceId,
        IReadOnlyDictionary<string, LearningSourceOwner> owners, CancellationToken token)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CASE WHEN typeof(key)='text' AND length(CAST(key AS BLOB))<=length(CAST($prefix || $keyWidth AS BLOB))
                        THEN key ELSE NULL END,
                   CASE WHEN typeof(value)='text' AND length(CAST(value AS BLOB))<=$max THEN value ELSE NULL END
            FROM workspace_values
            WHERE substr(CAST(key AS BLOB),1,length(CAST($prefix AS BLOB)))=CAST($prefix AS BLOB)
               OR (typeof(key)='blob' AND substr(key,1,length($asciiPrefix))=$asciiPrefix);
            """;
        command.Parameters.AddWithValue("$prefix", Prefix);
        command.Parameters.AddWithValue("$asciiPrefix", Encoding.ASCII.GetBytes(Prefix));
        command.Parameters.AddWithValue("$keyWidth", "flashcard:" + new string('0', 32));
        command.Parameters.AddWithValue("$max", MaxJsonBytes);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (reader.IsDBNull(0) || reader.IsDBNull(1) ||
                !owners.TryGetValue(reader.GetString(0), out var owner) ||
                !WorkspaceLearningSourceReferences.TryCreate(workspaceId, owner, ReadArray(reader.GetString(1)), out _))
                throw InvalidRow();
        }
    }

    internal static string[] ReadArray(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > WorkspaceLearningSourceReferences.MaximumCount)
                throw InvalidRow();
            return root.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.String
                ? value.GetString()! : throw InvalidRow()).ToArray();
        }
        catch (JsonException) { throw InvalidRow(); }
    }

    internal static string Key(LearningSourceOwner owner) => Prefix + KindName(owner.Kind) + ":" + owner.ItemId;
    private static string KindName(LearningSourceOwnerKind kind) => kind switch
    {
        LearningSourceOwnerKind.Path => "path",
        LearningSourceOwnerKind.Lesson => "lesson",
        LearningSourceOwnerKind.Exercise => "exercise",
        LearningSourceOwnerKind.Flashcard => "flashcard",
        _ => throw InvalidRow()
    };

    private static WorkspaceDatabaseException InvalidRow() => new("Ungültige Lernquellenreferenz in der Workspace-Datenbank.");
    private static LearningSourceReferenceResult Result(LearningSourceReferenceStatus status) => new(status, null);
}
