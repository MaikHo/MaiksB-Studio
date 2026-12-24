using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Persists learning attempts as authoritative workspace values without changing database schema.</summary>
internal sealed class WorkspaceLearningExerciseAttemptStore : IWorkspaceLearningExerciseAttemptStore
{
    internal const string AttemptPrefix = "learning.exercise-attempt.v1:";
    private const int MaximumAttemptJsonBytes = 16_384;
    private const string LessonPrefix = "learning.lesson.v1:";
    private const string ExercisePrefix = "learning.exercise.v1:";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.General);
    private readonly IWorkspaceDatabaseOpener _database;
    private readonly WorkspaceId _workspaceId;

    internal WorkspaceLearningExerciseAttemptStore(IWorkspaceDatabaseOpener database, WorkspaceId workspaceId)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        if (string.IsNullOrEmpty(workspaceId.Value)) throw new ArgumentException("Ungültiger Workspace.", nameof(workspaceId));
        _workspaceId = workspaceId;
    }

    public string WorkspaceId => _workspaceId.Value;

    public Task<LearningExerciseAttemptWriteResult> CreateAsync(WorkspaceLearningExerciseAttempt attempt,
        CancellationToken cancellationToken = default) => Task.Run(() => Create(attempt, cancellationToken), cancellationToken);

    public Task<LearningExerciseAttemptListResult> ListAsync(string lessonId, string exerciseId,
        CancellationToken cancellationToken = default) => Task.Run(() => List(lessonId, exerciseId, cancellationToken), cancellationToken);

    private LearningExerciseAttemptWriteResult Create(WorkspaceLearningExerciseAttempt attempt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (!WorkspaceLearningExerciseAttempt.TryCreateStored(attempt.Id, attempt.WorkspaceId, attempt.LessonId,
                attempt.ExerciseId, attempt.Outcome, attempt.AttemptedAtUtc.UtcTicks,
                attempt.NextReviewAtUtc?.UtcTicks, out _))
            return WriteResult(LearningExerciseAttemptWriteStatus.InvalidAttempt);
        if (!string.Equals(attempt.WorkspaceId, _workspaceId.Value, StringComparison.Ordinal))
            return WriteResult(LearningExerciseAttemptWriteStatus.WorkspaceMismatch);

        cancellationToken.ThrowIfCancellationRequested();
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            if (!TryReadLesson(connection, transaction, attempt.LessonId, out _))
                return RollbackResult(transaction, LearningExerciseAttemptWriteStatus.NotFound);
            if (!TryReadExercise(connection, transaction, attempt.ExerciseId, out var exerciseLessonId))
                return RollbackResult(transaction, LearningExerciseAttemptWriteStatus.NotFound);
            if (!string.Equals(exerciseLessonId, attempt.LessonId, StringComparison.Ordinal))
                return RollbackResult(transaction, LearningExerciseAttemptWriteStatus.LessonMismatch);

            var key = AttemptKey(attempt.Id);
            using (var duplicate = connection.CreateCommand())
            {
                duplicate.Transaction = transaction;
                duplicate.CommandText = "SELECT 1 FROM workspace_values WHERE key=$key LIMIT 1;";
                duplicate.Parameters.AddWithValue("$key", key);
                if (duplicate.ExecuteScalar() is not null)
                    return RollbackResult(transaction, LearningExerciseAttemptWriteStatus.DuplicateId);
            }

            var count = CountAttempts(connection, transaction, attempt.LessonId, attempt.ExerciseId, cancellationToken);
            if (count >= WorkspaceLearningExerciseAttempt.MaximumPerExercise)
                return RollbackResult(transaction, LearningExerciseAttemptWriteStatus.LimitReached);

            using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
                insert.Parameters.AddWithValue("$key", key);
                insert.Parameters.AddWithValue("$value", JsonSerializer.Serialize(StoredAttempt.From(attempt), JsonOptions));
                insert.ExecuteNonQuery();
            }
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return new LearningExerciseAttemptWriteResult(LearningExerciseAttemptWriteStatus.Completed, attempt);
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private LearningExerciseAttemptListResult List(string lessonId, string exerciseId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(WorkspaceId, out _) ||
            !IsCanonicalId(lessonId) || !IsCanonicalId(exerciseId))
            return new LearningExerciseAttemptListResult(LearningExerciseAttemptWriteStatus.InvalidAttempt,
                Array.Empty<WorkspaceLearningExerciseAttempt>());
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        if (!TryReadLesson(connection, transaction, lessonId, out _) ||
            !TryReadExercise(connection, transaction, exerciseId, out var owningLessonId))
            return new LearningExerciseAttemptListResult(LearningExerciseAttemptWriteStatus.NotFound,
                Array.Empty<WorkspaceLearningExerciseAttempt>());
        if (!string.Equals(owningLessonId, lessonId, StringComparison.Ordinal))
            return new LearningExerciseAttemptListResult(LearningExerciseAttemptWriteStatus.LessonMismatch,
                Array.Empty<WorkspaceLearningExerciseAttempt>());

        var attempts = new List<WorkspaceLearningExerciseAttempt>();
        foreach (var (_, _, attempt) in ReadAttemptRows(connection, transaction, cancellationToken))
        {
            if (!string.Equals(attempt.WorkspaceId, _workspaceId.Value, StringComparison.Ordinal))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält einen ungültigen Übungsversuch.");
            if (!string.Equals(attempt.ExerciseId, exerciseId, StringComparison.Ordinal)) continue;
            if (!string.Equals(attempt.LessonId, lessonId, StringComparison.Ordinal))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übungszuordnung.");
            if (attempts.Count == WorkspaceLearningExerciseAttempt.MaximumPerExercise)
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank überschreitet das Übungsversuch-Limit.");
            attempts.Add(attempt);
        }
        attempts.Sort(static (left, right) =>
        {
            var time = left.AttemptedAtUtc.UtcTicks.CompareTo(right.AttemptedAtUtc.UtcTicks);
            return time != 0 ? time : string.Compare(left.Id, right.Id, StringComparison.Ordinal);
        });
        return new LearningExerciseAttemptListResult(LearningExerciseAttemptWriteStatus.Completed, attempts);
    }

    private int CountAttempts(SqliteConnection connection, SqliteTransaction transaction, string lessonId, string exerciseId,
        CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var (_, _, existing) in ReadAttemptRows(connection, transaction, cancellationToken))
        {
            if (!string.Equals(existing.WorkspaceId, _workspaceId.Value, StringComparison.Ordinal))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält einen ungültigen Übungsversuch.");
            if (!string.Equals(existing.ExerciseId, exerciseId, StringComparison.Ordinal)) continue;
            if (!string.Equals(existing.LessonId, lessonId, StringComparison.Ordinal) ||
                count == WorkspaceLearningExerciseAttempt.MaximumPerExercise)
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übungszuordnung.");
            count++;
        }
        return count;
    }

    // Byte checks happen in SQLite before materializing any attempt JSON (TEXT length stops at NUL).
    // Canonical records contain IDs, enum and timestamps only; the fixed bound allows future optional metadata.
    internal static IEnumerable<(string Key, string Json, WorkspaceLearningExerciseAttempt Attempt)> ReadAttemptRows(
        SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken,
        string? afterKey = null, int limit = -1)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT CASE WHEN typeof(key)='text' AND length(CAST(key AS BLOB))=length(CAST($prefix || $idWidth AS BLOB)) THEN key ELSE NULL END,
                   CASE WHEN typeof(value)='text' AND length(CAST(value AS BLOB))<=$maxBytes THEN value ELSE NULL END
              FROM workspace_values WHERE (
                    substr(CAST(key AS BLOB),1,length(CAST($prefix AS BLOB)))=CAST($prefix AS BLOB)
                    OR (typeof(key)='blob' AND substr(key,1,length($asciiPrefix))=$asciiPrefix))
                AND ($after IS NULL OR key > $after COLLATE BINARY) ORDER BY key COLLATE BINARY LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$prefix", AttemptPrefix);
        command.Parameters.AddWithValue("$asciiPrefix", Encoding.ASCII.GetBytes(AttemptPrefix));
        command.Parameters.AddWithValue("$idWidth", new string('0', 32));
        command.Parameters.AddWithValue("$maxBytes", MaximumAttemptJsonBytes);
        command.Parameters.AddWithValue("$after", afterKey is null ? DBNull.Value : afterKey);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.IsDBNull(0) || reader.IsDBNull(1))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält einen ungültigen Übungsversuch.");
            var key = reader.GetString(0);
            var json = reader.GetString(1);
            yield return (key, json, RestoreAttempt(key, json));
        }
    }

    private static bool TryReadLesson(SqliteConnection connection, SqliteTransaction? transaction, string lessonId,
        out WorkspaceLearningLesson? lesson)
    {
        lesson = null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key LIMIT 1;";
        command.Parameters.AddWithValue("$key", LessonPrefix + lessonId);
        if (command.ExecuteScalar() is not string json) return false;
        lesson = WorkspaceValuesStore.RestoreLesson(LessonPrefix + lessonId, json);
        using var parent = connection.CreateCommand();
        parent.Transaction = transaction;
        parent.CommandText = "SELECT path_id,name,created_utc_ticks FROM learning_paths WHERE path_id=$id;";
        parent.Parameters.AddWithValue("$id", lesson.PathId);
        using var reader = parent.ExecuteReader();
        if (!reader.Read() || !string.Equals(WorkspaceValuesStore.ReadLearningPath(reader).Id, lesson.PathId, StringComparison.Ordinal))
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine verwaiste Lektion.");
        return true;
    }

    private static bool TryReadExercise(SqliteConnection connection, SqliteTransaction? transaction, string exerciseId,
        out string? lessonId)
    {
        lessonId = null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key LIMIT 1;";
        var key = ExercisePrefix + exerciseId;
        command.Parameters.AddWithValue("$key", key);
        if (command.ExecuteScalar() is not string json) return false;
        try
        {
            // Do not accept a last-wins exercise relationship in an authoritative attempt.
            if (!HasValidStoredShape(json, ["Id", "LessonId", "Prompt", "CreatedAtUtcTicks"],
                    ["Id", "LessonId", "Prompt", "SolutionHint", "CreatedAtUtcTicks"]))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung.");
            lessonId = WorkspaceValuesStore.RestoreExercise(key, json).LessonId;
            return true;
        }
        catch (JsonException) { throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung."); }
    }

    internal static WorkspaceLearningExerciseAttempt RestoreAttempt(string key, string json)
    {
        try
        {
            if (!HasValidStoredShape(json,
                    ["Id", "WorkspaceId", "LessonId", "ExerciseId", "Outcome", "AttemptedAtUtcTicks", "NextReviewAtUtcTicks"],
                    ["Id", "WorkspaceId", "LessonId", "ExerciseId", "Outcome", "AttemptedAtUtcTicks", "NextReviewAtUtcTicks"]))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält einen ungültigen Übungsversuch.");
            var stored = JsonSerializer.Deserialize<StoredAttempt>(json, JsonOptions);
            if (stored is null || stored.Id is null || key != AttemptKey(stored.Id) || stored.WorkspaceId is null ||
                stored.LessonId is null || stored.ExerciseId is null ||
                !WorkspaceLearningExerciseAttempt.TryCreateStored(stored.Id, stored.WorkspaceId, stored.LessonId,
                    stored.ExerciseId, stored.Outcome, stored.AttemptedAtUtcTicks, stored.NextReviewAtUtcTicks,
                    out var attempt))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält einen ungültigen Übungsversuch.");
            return attempt!;
        }
        catch (JsonException) { throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält einen ungültigen Übungsversuch."); }
    }

    // Rewrite only the validated top-level identity token. Preserves opaque JSON exactly,
    // including Unicode spelling and whitespace, so a valid bounded row does not grow by re-escaping metadata.
    internal static string RewriteAttemptWorkspaceId(string json, WorkspaceId targetId)
    {
        var utf8 = Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(utf8);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1 ||
                !reader.ValueTextEquals("WorkspaceId"u8)) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                throw new WorkspaceDatabaseException("Ungültige Übungsversuch-Identität.");
            var start = checked((int)reader.TokenStartIndex);
            var end = checked((int)reader.BytesConsumed);
            var replacement = JsonSerializer.SerializeToUtf8Bytes(targetId.Value);
            var total = checked(start + replacement.Length + utf8.Length - end);
            if (total > utf8.Length)
                throw new WorkspaceDatabaseException("Übungsversuch überschreitet die Speichergrenze.");
            var result = new byte[total];
            utf8.AsSpan(0, start).CopyTo(result);
            replacement.CopyTo(result.AsSpan(start));
            utf8.AsSpan(end).CopyTo(result.AsSpan(start + replacement.Length));
            return Encoding.UTF8.GetString(result);
        }
        throw new WorkspaceDatabaseException("Fehlende Übungsversuch-Identität.");
    }

    private static LearningExerciseAttemptWriteResult WriteResult(LearningExerciseAttemptWriteStatus status) => new(status, null);

    private static LearningExerciseAttemptWriteResult RollbackResult(SqliteTransaction transaction,
        LearningExerciseAttemptWriteStatus status)
    {
        transaction.Rollback();
        return WriteResult(status);
    }

    private static string AttemptKey(string id) => AttemptPrefix + id;

    private static bool HasValidStoredShape(string json, string[] required, string[] known)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
        var knownNames = new HashSet<string>(known, StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
            if (knownNames.Contains(property.Name) && !found.Add(property.Name)) return false;
        return required.All(found.Contains);
    }

    private static bool IsCanonicalId(string? value) => value is not null &&
        Guid.TryParseExact(value, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal);

    private sealed class StoredAttempt
    {
        public string? Id { get; set; }
        public string? WorkspaceId { get; set; }
        public string? LessonId { get; set; }
        public string? ExerciseId { get; set; }
        public LearningExerciseAttemptOutcome Outcome { get; set; }
        public long AttemptedAtUtcTicks { get; set; }
        public long? NextReviewAtUtcTicks { get; set; }

        internal static StoredAttempt From(WorkspaceLearningExerciseAttempt attempt) => new()
        {
            Id = attempt.Id,
            WorkspaceId = attempt.WorkspaceId,
            LessonId = attempt.LessonId,
            ExerciseId = attempt.ExerciseId,
            Outcome = attempt.Outcome,
            AttemptedAtUtcTicks = attempt.AttemptedAtUtc.UtcTicks,
            NextReviewAtUtcTicks = attempt.NextReviewAtUtc?.UtcTicks
        };
    }

}
