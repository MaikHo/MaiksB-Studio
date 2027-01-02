using Microsoft.Data.Sqlite;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Search;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Conversations;

namespace MaiksB.Studio.Persistence;

/// <summary>Restricted test writer that is valid only inside one authoritative file transaction.</summary>
internal sealed class WorkspaceWriteSession(Action<string, string> set)
{
    public void Set(string key, string value) => set(key, value);
}

/// <summary>SQL access restricted to authoritative workspace values.</summary>
internal sealed class WorkspaceValuesStore(IWorkspaceDatabaseOpener database)
{
    private const string ResearchExperimentKeyPrefix = "research.experiment.v1:";
    private const string LearningLessonKeyPrefix = "learning.lesson.v1:";
    private const string LearningExerciseKeyPrefix = "learning.exercise.v1:";
    private const string LearningFlashcardKeyPrefix = "learning.flashcard.v1:";
    private const string ConversationKeyPrefix = "chat.conversation.v1:";
    private static readonly JsonSerializerOptions ResearchJsonOptions = new(JsonSerializerDefaults.General);

    internal Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(exercise);
        if (!WorkspaceLearningExercise.TryNormalizeEditText(exercise.Prompt, exercise.SolutionHint,
                out var normalizedPrompt, out var normalizedHint) ||
            !string.Equals(normalizedPrompt, exercise.Prompt, StringComparison.Ordinal) ||
            !string.Equals(normalizedHint, exercise.SolutionHint, StringComparison.Ordinal) ||
            !WorkspaceLearningExercise.TryCreateStored(exercise.Id, exercise.LessonId, exercise.Prompt,
                exercise.SolutionHint, exercise.CreatedAtUtc.UtcTicks, out _))
            throw new ArgumentException("Ungültige Übung.", nameof(exercise));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction;
                parent.CommandText = "SELECT value FROM workspace_values WHERE key=$key LIMIT 1;";
                parent.Parameters.AddWithValue("$key", LearningLessonKey(exercise.LessonId));
                var parentJson = parent.ExecuteScalar() as string;
                if (parentJson is null) throw new LearningLessonNotFoundException();
                _ = RestoreLesson(LearningLessonKey(exercise.LessonId), parentJson);
            }
            if (CountExercisesForLesson(connection, transaction, exercise.LessonId, cancellationToken) >=
                WorkspaceLearningExercise.MaximumPerLesson)
                throw new LearningExerciseLimitReachedException();
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
            command.Parameters.AddWithValue("$key", LearningExerciseKey(exercise.Id));
            command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(StoredLearningExercise.From(exercise)));
            command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(flashcard);
        if (!WorkspaceLearningFlashcard.TryCreateStored(flashcard.Id, flashcard.LessonId, flashcard.Front,
                flashcard.Back, flashcard.CreatedAtUtc.UtcTicks, out _))
            throw new ArgumentException("Ungültige Karteikarte.", nameof(flashcard));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction;
                parent.CommandText = "SELECT value FROM workspace_values WHERE key=$key LIMIT 1;";
                parent.Parameters.AddWithValue("$key", LearningLessonKey(flashcard.LessonId));
                var parentJson = parent.ExecuteScalar() as string;
                if (parentJson is null) throw new LearningLessonNotFoundException();
                _ = RestoreLesson(LearningLessonKey(flashcard.LessonId), parentJson);
            }
            if (CountFlashcardsForLesson(connection, transaction, flashcard.LessonId, cancellationToken) >=
                WorkspaceLearningFlashcard.MaximumPerLesson)
                throw new LearningFlashcardLimitReachedException();
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
            command.Parameters.AddWithValue("$key", LearningFlashcardKey(flashcard.Id));
            command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(StoredLearningFlashcard.From(flashcard)));
            command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal IReadOnlyList<WorkspaceLearningFlashcard> ListFlashcards(string lessonId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Guid.TryParseExact(lessonId, "N", out var parsedLessonId) ||
            !string.Equals(parsedLessonId.ToString("N"), lessonId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lektion-ID.", nameof(lessonId));
        using var connection = database.Open();
        using (var parent = connection.CreateCommand())
        {
            parent.CommandText = "SELECT value FROM workspace_values WHERE key=$key LIMIT 1;";
            parent.Parameters.AddWithValue("$key", LearningLessonKey(lessonId));
            var parentJson = parent.ExecuteScalar() as string;
            if (parentJson is null) throw new LearningLessonNotFoundException();
            _ = RestoreLesson(LearningLessonKey(lessonId), parentJson);
        }
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,length($prefix))=$prefix ORDER BY key;";
        command.Parameters.AddWithValue("$prefix", LearningFlashcardKeyPrefix);
        using var reader = command.ExecuteReader();
        var flashcards = new List<WorkspaceLearningFlashcard>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var flashcard = RestoreFlashcard(reader.GetString(0), reader.GetString(1));
            if (!string.Equals(flashcard.LessonId, lessonId, StringComparison.Ordinal))
            {
                // A different, valid lesson remains outside this list's result.
                continue;
            }
            if (flashcards.Count == WorkspaceLearningFlashcard.MaximumPerLesson)
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält zu viele Karteikarten für eine Lektion.");
            flashcards.Add(flashcard);
        }
        flashcards.Sort(static (left, right) =>
        {
            var byCreated = left.CreatedAtUtc.UtcTicks.CompareTo(right.CreatedAtUtc.UtcTicks);
            return byCreated != 0 ? byCreated : string.CompareOrdinal(left.Id, right.Id);
        });
        return flashcards;
    }

    internal Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(string workspaceId,
        LearningFlashcardEditBaseline baseline, string front, string back, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(baseline);
        if (!string.Equals(workspaceId, baseline.WorkspaceId, StringComparison.Ordinal))
            return new LearningFlashcardEditStoreResult(LearningFlashcardOperationStatus.WorkspaceMismatch, null);
        if (!WorkspaceLearningFlashcard.TryCreateStored(baseline.FlashcardId, baseline.LessonId, baseline.Front,
                baseline.Back, DateTimeOffset.UtcNow.UtcTicks, out _) ||
            !WorkspaceLearningFlashcard.TryCreateStored(baseline.FlashcardId, baseline.LessonId, front, back,
                DateTimeOffset.UtcNow.UtcTicks, out _))
            return new LearningFlashcardEditStoreResult(LearningFlashcardOperationStatus.InvalidFlashcard, null);
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            var key = LearningFlashcardKey(baseline.FlashcardId);
            string? json;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction; read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                read.Parameters.AddWithValue("$key", key); json = read.ExecuteScalar() as string;
            }
            if (json is null) { transaction.Commit(); return new(LearningFlashcardOperationStatus.NotFound, null); }
            var current = RestoreFlashcard(key, json);
            if (!string.Equals(current.LessonId, baseline.LessonId, StringComparison.Ordinal))
            { transaction.Commit(); return new(LearningFlashcardOperationStatus.LessonMismatch, null); }
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction; parent.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                parent.Parameters.AddWithValue("$key", LearningLessonKey(current.LessonId));
                var parentJson = parent.ExecuteScalar() as string;
                if (parentJson is null) { transaction.Commit(); return new(LearningFlashcardOperationStatus.LessonNotFound, null); }
                _ = RestoreLesson(LearningLessonKey(current.LessonId), parentJson);
            }
            if (!string.Equals(current.Front, baseline.Front, StringComparison.Ordinal) ||
                !string.Equals(current.Back, baseline.Back, StringComparison.Ordinal))
            { transaction.Commit(); return new(LearningFlashcardOperationStatus.Stale, null); }
            var updated = current.WithEditableText(front, back);
            var record = ParseFlashcardObjectForEdit(json);
            record[nameof(WorkspaceLearningFlashcard.Front)] = updated.Front;
            record[nameof(WorkspaceLearningFlashcard.Back)] = updated.Back;
            var updatedJson = record.ToJsonString();
            _ = RestoreFlashcard(key, updatedJson);
            cancellationToken.ThrowIfCancellationRequested();
            using (var write = connection.CreateCommand())
            {
                write.Transaction = transaction; write.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                write.Parameters.AddWithValue("$key", key); write.Parameters.AddWithValue("$value", updatedJson);
                if (write.ExecuteNonQuery() != 1) { transaction.Commit(); return new(LearningFlashcardOperationStatus.NotFound, null); }
            }
            cancellationToken.ThrowIfCancellationRequested(); transaction.Commit();
            return new LearningFlashcardEditStoreResult(LearningFlashcardOperationStatus.Completed, updated);
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    private static JsonObject ParseFlashcardObjectForEdit(string json)
    {
        try
        {
            var record = JsonNode.Parse(json) as JsonObject ?? throw new WorkspaceDatabaseException("Ungültige Karteikarte.");
            _ = record.Count;
            return record;
        }
        catch (ArgumentException) { throw new WorkspaceDatabaseException("Ungültige Karteikarte."); }
        catch (JsonException) { throw new WorkspaceDatabaseException("Ungültige Karteikarte."); }
    }

    private static int CountFlashcardsForLesson(SqliteConnection connection, SqliteTransaction transaction,
        string lessonId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,length($prefix))=$prefix ORDER BY key;";
        command.Parameters.AddWithValue("$prefix", LearningFlashcardKeyPrefix);
        using var reader = command.ExecuteReader();
        var count = 0;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var card = RestoreFlashcard(reader.GetString(0), reader.GetString(1));
            if (string.Equals(card.LessonId, lessonId, StringComparison.Ordinal)) count++;
        }
        return count;
    }

    private static string LearningFlashcardKey(string id) => LearningFlashcardKeyPrefix + id;

    internal static WorkspaceLearningFlashcard RestoreFlashcard(string key, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty(nameof(StoredLearningFlashcard.Id), out var idElement) || idElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningFlashcard.LessonId), out var lessonElement) || lessonElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningFlashcard.Front), out var frontElement) || frontElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningFlashcard.Back), out var backElement) || backElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningFlashcard.CreatedAtUtcTicks), out var ticksElement) ||
                ticksElement.ValueKind != JsonValueKind.Number || !ticksElement.TryGetInt64(out _))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Karteikarte.");
            var knownNames = new HashSet<string>(StringComparer.Ordinal)
            {
                nameof(StoredLearningFlashcard.Id), nameof(StoredLearningFlashcard.LessonId),
                nameof(StoredLearningFlashcard.Front), nameof(StoredLearningFlashcard.Back),
                nameof(StoredLearningFlashcard.CreatedAtUtcTicks)
            };
            var seenKnownNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (knownNames.Contains(property.Name) && !seenKnownNames.Add(property.Name))
                    throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine mehrdeutige Karteikarte.");
            }
            var stored = JsonSerializer.Deserialize<StoredLearningFlashcard>(json);
            if (stored is null || !string.Equals(key, LearningFlashcardKey(stored.Id ?? ""), StringComparison.Ordinal) ||
                !WorkspaceLearningFlashcard.TryCreateStored(stored.Id ?? "", stored.LessonId ?? "", stored.Front ?? "",
                    stored.Back ?? "", stored.CreatedAtUtcTicks, out var card))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Karteikarte.");
            return card!;
        }
        catch (JsonException exception)
        {
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Karteikarte.", exception);
        }
    }

    private sealed class StoredLearningFlashcard
    {
        public string? Id { get; set; }
        public string? LessonId { get; set; }
        public string? Front { get; set; }
        public string? Back { get; set; }
        public long CreatedAtUtcTicks { get; set; }
        internal static StoredLearningFlashcard From(WorkspaceLearningFlashcard card) => new()
        { Id = card.Id, LessonId = card.LessonId, Front = card.Front, Back = card.Back, CreatedAtUtcTicks = card.CreatedAtUtc.UtcTicks };
    }

    internal WorkspaceLearningExercise? GetExercise(string exerciseId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", LearningExerciseKey(exerciseId));
        var json = command.ExecuteScalar() as string;
        if (json is null) return null;
        var exercise = RestoreExercise(LearningExerciseKey(exerciseId), json);
        using var parent = connection.CreateCommand();
        parent.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        parent.Parameters.AddWithValue("$key", LearningLessonKey(exercise.LessonId));
        var parentJson = parent.ExecuteScalar() as string;
        if (parentJson is null) throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine verwaiste Übung.");
        _ = RestoreLesson(LearningLessonKey(exercise.LessonId), parentJson);
        return exercise;
    }

    internal IReadOnlyList<WorkspaceLearningExercise> ListExercises(string lessonId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using (var parent = connection.CreateCommand())
        {
            parent.CommandText = "SELECT value FROM workspace_values WHERE key=$key LIMIT 1;";
            parent.Parameters.AddWithValue("$key", LearningLessonKey(lessonId));
            var parentJson = parent.ExecuteScalar() as string;
            if (parentJson is null) throw new LearningLessonNotFoundException();
            _ = RestoreLesson(LearningLessonKey(lessonId), parentJson);
        }
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,length($prefix))=$prefix AND json_extract(value,'$.LessonId')=$lesson ORDER BY json_extract(value,'$.CreatedAtUtcTicks'),key LIMIT $limit;";
        command.Parameters.AddWithValue("$prefix", LearningExerciseKeyPrefix);
        command.Parameters.AddWithValue("$lesson", lessonId);
        command.Parameters.AddWithValue("$limit", WorkspaceLearningExercise.MaximumPerLesson);
        using var reader = command.ExecuteReader();
        var exercises = new List<WorkspaceLearningExercise>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var exercise = RestoreExercise(reader.GetString(0), reader.GetString(1));
            if (!string.Equals(exercise.LessonId, lessonId, StringComparison.Ordinal))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übungszuordnung.");
            exercises.Add(exercise);
        }
        return exercises;
    }

    internal Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(string workspaceId,
        LearningExerciseEditBaseline baseline, string prompt, string? solutionHint,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(baseline);
        if (!string.Equals(workspaceId, baseline.WorkspaceId, StringComparison.Ordinal))
            return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.WorkspaceMismatch, null);
        if (!WorkspaceLearningExercise.TryNormalizeEditText(prompt, solutionHint, out var normalizedPrompt,
                out var normalizedHint) ||
            !string.Equals(normalizedPrompt, prompt, StringComparison.Ordinal) ||
            !string.Equals(normalizedHint, solutionHint, StringComparison.Ordinal))
            return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.InvalidExercise, null);
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            var key = LearningExerciseKey(baseline.ExerciseId);
            string? json;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                read.Parameters.AddWithValue("$key", key);
                json = read.ExecuteScalar() as string;
            }
            if (json is null)
            {
                transaction.Commit();
                return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.NotFound, null);
            }
            var current = RestoreExercise(key, json);
            if (!string.Equals(current.LessonId, baseline.LessonId, StringComparison.Ordinal))
            {
                transaction.Commit();
                return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.LessonMismatch, null);
            }
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction;
                parent.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                parent.Parameters.AddWithValue("$key", LearningLessonKey(current.LessonId));
                var parentJson = parent.ExecuteScalar() as string;
                if (parentJson is null)
                {
                    transaction.Commit();
                    return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.LessonNotFound, null);
                }
                _ = RestoreLesson(LearningLessonKey(current.LessonId), parentJson);
            }
            if (!string.Equals(current.Prompt, baseline.Prompt, StringComparison.Ordinal) ||
                !string.Equals(current.SolutionHint, baseline.SolutionHint, StringComparison.Ordinal))
            {
                transaction.Commit();
                return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Stale, null);
            }
            var updated = current.WithEditableText(normalizedPrompt!, normalizedHint);
            var record = ParseExerciseObjectForEdit(json);
            record[nameof(WorkspaceLearningExercise.Prompt)] = updated.Prompt;
            record[nameof(WorkspaceLearningExercise.SolutionHint)] = updated.SolutionHint;
            var updatedJson = record.ToJsonString();
            _ = RestoreExercise(key, updatedJson);
            cancellationToken.ThrowIfCancellationRequested();
            using (var write = connection.CreateCommand())
            {
                write.Transaction = transaction;
                write.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                write.Parameters.AddWithValue("$key", key);
                write.Parameters.AddWithValue("$value", updatedJson);
                if (write.ExecuteNonQuery() != 1)
                {
                    transaction.Commit();
                    return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.NotFound, null);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Completed, updated);
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    private static JsonObject ParseExerciseObjectForEdit(string json)
    {
        try
        {
            var record = JsonNode.Parse(json) as JsonObject ??
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung.");
            // JsonObject parses lazily; Count materializes its dictionary and detects duplicate member names here.
            _ = record.Count;
            return record;
        }
        catch (ArgumentException)
        {
            // JsonObject rejects duplicate property names. Do not expose the stored property name or JSON text.
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung.");
        }
        catch (JsonException)
        {
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung.");
        }
    }

    private static int CountExercisesForLesson(SqliteConnection connection, SqliteTransaction transaction,
        string lessonId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,length($prefix))=$prefix ORDER BY key;";
        command.Parameters.AddWithValue("$prefix", LearningExerciseKeyPrefix);
        using var reader = command.ExecuteReader();
        var count = 0;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var exercise = RestoreExercise(reader.GetString(0), reader.GetString(1));
            if (string.Equals(exercise.LessonId, lessonId, StringComparison.Ordinal)) count++;
        }
        return count;
    }

    private static string LearningExerciseKey(string exerciseId) => LearningExerciseKeyPrefix + exerciseId;

    internal static WorkspaceLearningExercise RestoreExercise(string key, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty(nameof(StoredLearningExercise.Id), out var idElement) ||
                idElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningExercise.LessonId), out var lessonIdElement) ||
                lessonIdElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningExercise.Prompt), out var promptElement) ||
                promptElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningExercise.CreatedAtUtcTicks), out var ticksElement) ||
                ticksElement.ValueKind != JsonValueKind.Number || !ticksElement.TryGetInt64(out _) ||
                root.TryGetProperty(nameof(StoredLearningExercise.SolutionHint), out var hintElement) &&
                hintElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung.");
            var stored = JsonSerializer.Deserialize<StoredLearningExercise>(json);
            if (stored is null || !string.Equals(key, LearningExerciseKey(stored.Id ?? ""), StringComparison.Ordinal) ||
                !WorkspaceLearningExercise.TryCreateStored(stored.Id ?? "", stored.LessonId ?? "", stored.Prompt ?? "",
                    stored.SolutionHint, stored.CreatedAtUtcTicks, out var exercise))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung.");
            return exercise!;
        }
        catch (JsonException exception)
        {
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Übung.", exception);
        }
    }

    private sealed class StoredLearningExercise
    {
        public string? Id { get; set; }
        public string? LessonId { get; set; }
        public string? Prompt { get; set; }
        public string? SolutionHint { get; set; }
        public long CreatedAtUtcTicks { get; set; }

        internal static StoredLearningExercise From(WorkspaceLearningExercise exercise) => new()
        {
            Id = exercise.Id,
            LessonId = exercise.LessonId,
            Prompt = exercise.Prompt,
            SolutionHint = exercise.SolutionHint,
            CreatedAtUtcTicks = exercise.CreatedAtUtc.UtcTicks
        };
    }

    internal Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(lesson);
        if (!WorkspaceLearningLesson.TryCreateStored(lesson.Id, lesson.PathId, lesson.Title, lesson.Text,
                lesson.CreatedAtUtc.UtcTicks, out _))
            throw new ArgumentException("Ungültige Lektion.", nameof(lesson));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction;
                parent.CommandText = "SELECT 1 FROM learning_paths WHERE path_id=$path LIMIT 1;";
                parent.Parameters.AddWithValue("$path", lesson.PathId);
                if (parent.ExecuteScalar() is null)
                    throw new LearningPathNotFoundException();
            }
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
            command.Parameters.AddWithValue("$key", LearningLessonKey(lesson.Id));
            command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(StoredLearningLesson.From(lesson)));
            command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task<WorkspaceLearningLesson?> UpdateLessonTitleAsync(string pathId, string lessonId, string title,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (!Guid.TryParseExact(pathId, "N", out var parsedPathId) ||
            !string.Equals(parsedPathId.ToString("N"), pathId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lernpfad-ID.", nameof(pathId));
        if (!Guid.TryParseExact(lessonId, "N", out var parsedLessonId) ||
            !string.Equals(parsedLessonId.ToString("N"), lessonId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lektion-ID.", nameof(lessonId));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction;
                parent.CommandText = "SELECT 1 FROM learning_paths WHERE path_id=$path LIMIT 1;";
                parent.Parameters.AddWithValue("$path", pathId);
                if (parent.ExecuteScalar() is null) throw new LearningPathNotFoundException();
            }
            var key = LearningLessonKey(lessonId);
            WorkspaceLearningLesson current;
            string json;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                read.Parameters.AddWithValue("$key", key);
                var storedJson = read.ExecuteScalar() as string;
                if (storedJson is null) { transaction.Commit(); return null; }
                json = storedJson;
                current = RestoreLesson(key, json);
                if (!string.Equals(current.PathId, pathId, StringComparison.Ordinal))
                { transaction.Commit(); return null; }
            }
            var renamed = current.WithTitle(title);
            using var update = connection.CreateCommand(); update.Transaction = transaction;
            update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
            update.Parameters.AddWithValue("$key", key);
            update.Parameters.AddWithValue("$value", PatchLessonField(json, nameof(WorkspaceLearningLesson.Title), JsonSerializer.SerializeToElement(renamed.Title)));
            var updated = update.ExecuteNonQuery() == 1;
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return updated ? renamed : null;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task<WorkspaceLearningLesson?> UpdateLessonTextAsync(string pathId, string lessonId, string? text,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (!Guid.TryParseExact(pathId, "N", out var parsedPathId) ||
            !string.Equals(parsedPathId.ToString("N"), pathId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lernpfad-ID.", nameof(pathId));
        if (!Guid.TryParseExact(lessonId, "N", out var parsedLessonId) ||
            !string.Equals(parsedLessonId.ToString("N"), lessonId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lektion-ID.", nameof(lessonId));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction;
                parent.CommandText = "SELECT 1 FROM learning_paths WHERE path_id=$path LIMIT 1;";
                parent.Parameters.AddWithValue("$path", pathId);
                if (parent.ExecuteScalar() is null) throw new LearningPathNotFoundException();
            }
            var key = LearningLessonKey(lessonId);
            WorkspaceLearningLesson current;
            string json;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                read.Parameters.AddWithValue("$key", key);
                var storedJson = read.ExecuteScalar() as string;
                if (storedJson is null) { transaction.Commit(); return null; }
                json = storedJson;
                current = RestoreLesson(key, json);
                if (!string.Equals(current.PathId, pathId, StringComparison.Ordinal))
                { transaction.Commit(); return null; }
            }
            var updatedLesson = current.WithText(text);
            using var update = connection.CreateCommand(); update.Transaction = transaction;
            update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
            update.Parameters.AddWithValue("$key", key);
            update.Parameters.AddWithValue("$value", PatchLessonField(json, nameof(WorkspaceLearningLesson.Text), JsonSerializer.SerializeToElement(updatedLesson.Text)));
            var updated = update.ExecuteNonQuery() == 1;
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return updated ? updatedLesson : null;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task<WorkspaceLearningLesson?> UpdateLessonCompletionAsync(string pathId, string lessonId,
        bool isCompleted, CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (!Guid.TryParseExact(pathId, "N", out var parsedPathId) ||
            !string.Equals(parsedPathId.ToString("N"), pathId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lernpfad-ID.", nameof(pathId));
        if (!Guid.TryParseExact(lessonId, "N", out var parsedLessonId) ||
            !string.Equals(parsedLessonId.ToString("N"), lessonId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lektion-ID.", nameof(lessonId));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using (var parent = connection.CreateCommand())
            {
                parent.Transaction = transaction;
                parent.CommandText = "SELECT 1 FROM learning_paths WHERE path_id=$path LIMIT 1;";
                parent.Parameters.AddWithValue("$path", pathId);
                if (parent.ExecuteScalar() is null) throw new LearningPathNotFoundException();
            }

            var key = LearningLessonKey(lessonId);
            using var read = connection.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
            read.Parameters.AddWithValue("$key", key);
            var json = read.ExecuteScalar() as string;
            if (json is null) { transaction.Commit(); return null; }
            var current = RestoreLesson(key, json);
            if (!string.Equals(current.PathId, pathId, StringComparison.Ordinal))
            { transaction.Commit(); return null; }

            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
            update.Parameters.AddWithValue("$key", key);
            update.Parameters.AddWithValue("$value", PatchLessonField(json, nameof(WorkspaceLearningLesson.IsCompleted), JsonSerializer.SerializeToElement(isCompleted)));
            var updated = update.ExecuteNonQuery() == 1;
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return updated ? current.WithCompletion(isCompleted) : null;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    // Called only after RestoreLesson has validated the whole known contract. Copy rather than
    // reconstruct unknown properties, including repeated unknown names, with no last-wins interpretation.
    private static string PatchLessonField(string json, string name, JsonElement replacement)
    {
        using var document = JsonDocument.Parse(json);
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            var replaced = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals(name))
                {
                    writer.WritePropertyName(name);
                    replacement.WriteTo(writer);
                    replaced = true;
                }
                else
                    property.WriteTo(writer);
            }
            if (!replaced)
            {
                writer.WritePropertyName(name);
                replacement.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(output.ToArray());
    }

    internal WorkspaceLearningLesson? GetLesson(string lessonId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(lessonId, "N", out var parsed) ||
            !string.Equals(parsed.ToString("N"), lessonId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lektion-ID.", nameof(lessonId));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        var key = LearningLessonKey(lessonId);
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", key);
        var json = command.ExecuteScalar() as string;
        return json is null ? null : RestoreLesson(key, json);
    }

    internal IReadOnlyList<WorkspaceLearningLesson> ListLessons(string pathId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(pathId, "N", out var parsed) ||
            !string.Equals(parsed.ToString("N"), pathId, StringComparison.Ordinal))
            throw new ArgumentException("Ungültige Lernpfad-ID.", nameof(pathId));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        using (var parent = connection.CreateCommand())
        {
            parent.CommandText = "SELECT 1 FROM learning_paths WHERE path_id=$path LIMIT 1;";
            parent.Parameters.AddWithValue("$path", pathId);
            if (parent.ExecuteScalar() is null) throw new LearningPathNotFoundException();
        }
        var prefix = LearningLessonKeyPrefix;
        command.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,length($prefix))=$prefix ORDER BY key;";
        command.Parameters.AddWithValue("$prefix", prefix);
        using var reader = command.ExecuteReader();
        var lessons = new List<WorkspaceLearningLesson>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Validate all namespaced values before filtering so a corrupt lesson cannot masquerade as an empty list.
            var lesson = RestoreLesson(reader.GetString(0), reader.GetString(1));
            if (string.Equals(lesson.PathId, pathId, StringComparison.Ordinal)) lessons.Add(lesson);
        }
        return lessons.OrderBy(lesson => lesson.CreatedAtUtc.UtcTicks)
            .ThenBy(lesson => lesson.Id, StringComparer.Ordinal).ToArray();
    }

    private static string LearningLessonKey(string lessonId) => LearningLessonKeyPrefix + lessonId;

    internal static WorkspaceLearningLesson RestoreLesson(string key, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty(nameof(StoredLearningLesson.Id), out var idElement) ||
                idElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningLesson.PathId), out var pathIdElement) ||
                pathIdElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningLesson.Title), out var titleElement) ||
                titleElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty(nameof(StoredLearningLesson.CreatedAtUtcTicks), out var ticksElement) ||
                ticksElement.ValueKind != JsonValueKind.Number || !ticksElement.TryGetInt64(out _) ||
                root.TryGetProperty(nameof(StoredLearningLesson.Text), out var textElement) &&
                textElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Null) ||
                root.TryGetProperty(nameof(WorkspaceLearningLesson.IsCompleted), out var completedElement) &&
                completedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Lektion.");
            // Match snapshot restore: no last-wins interpretation of known lesson fields.
            var knownNames = new HashSet<string>(StringComparer.Ordinal)
            {
                nameof(StoredLearningLesson.Id), nameof(StoredLearningLesson.PathId),
                nameof(StoredLearningLesson.Title), nameof(StoredLearningLesson.Text),
                nameof(StoredLearningLesson.IsCompleted), nameof(StoredLearningLesson.CreatedAtUtcTicks)
            };
            var seenKnownNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (knownNames.Contains(property.Name) && !seenKnownNames.Add(property.Name))
                    throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine mehrdeutige Lektion.");
            }
            var stored = JsonSerializer.Deserialize<StoredLearningLesson>(json);
            if (stored is null || !string.Equals(key, LearningLessonKey(stored.Id ?? ""), StringComparison.Ordinal) ||
                !WorkspaceLearningLesson.TryCreateStored(stored.Id ?? "", stored.PathId ?? "", stored.Title ?? "",
                    stored.Text, stored.CreatedAtUtcTicks, out var lesson,
                    root.TryGetProperty(nameof(WorkspaceLearningLesson.IsCompleted), out var isCompletedElement) &&
                    isCompletedElement.GetBoolean()))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Lektion.");
            return lesson!;
        }
        catch (JsonException exception)
        {
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Lektion.", exception);
        }
    }

    private sealed class StoredLearningLesson
    {
        public string? Id { get; set; }
        public string? PathId { get; set; }
        public string? Title { get; set; }
        public string? Text { get; set; }
        public bool IsCompleted { get; set; }
        public long CreatedAtUtcTicks { get; set; }

        internal static StoredLearningLesson From(WorkspaceLearningLesson lesson) => new()
        {
            Id = lesson.Id, PathId = lesson.PathId, Title = lesson.Title, Text = lesson.Text,
            IsCompleted = lesson.IsCompleted,
            CreatedAtUtcTicks = lesson.CreatedAtUtc.UtcTicks
        };
    }

    internal Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(experiment);
        if (!ResearchExperiment.TryRestore(experiment.Id, experiment.Kind, experiment.Question, experiment.Setup,
                experiment.SoftwareVersion, experiment.DataVersion, experiment.ReproductionSteps,
                experiment.SourceReferences, experiment.Measures, experiment.RawObservations, out _))
            throw new ArgumentException("Ungültiges Forschungsexperiment.", nameof(experiment));

        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
            command.Parameters.AddWithValue("$key", ResearchExperimentKeyPrefix + experiment.Id);
            command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(StoredResearchExperiment.From(experiment), ResearchJsonOptions));
            command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task<bool> CreateConversationAsync(WorkspaceConversation conversation, WorkspaceId workspaceId,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(conversation);
        if (!string.Equals(conversation.WorkspaceId, workspaceId.Value, StringComparison.Ordinal) ||
            !WorkspaceConversation.TryParseStorageJson(conversation.ToStorageJson(), out _)) return false;
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value) ON CONFLICT(key) DO NOTHING;";
            command.Parameters.AddWithValue("$key", ConversationKeyPrefix + conversation.Id);
            command.Parameters.AddWithValue("$value", conversation.ToStorageJson());
            var inserted = command.ExecuteNonQuery() == 1;
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return inserted;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    private const int ConversationMaximumStorageBytes = WorkspaceConversation.MaximumSerializedJsonLength * 3;
    private const string ConversationValueProjection =
        "CASE WHEN typeof(value) = 'text' AND length(CAST(value AS BLOB)) <= $maxbytes THEN value ELSE NULL END";

    internal Task<string?> GetConversationJsonAsync(string conversationId,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT " + ConversationValueProjection + " FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", ConversationKeyPrefix + conversationId);
        command.Parameters.AddWithValue("$maxbytes", ConversationMaximumStorageBytes);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        // A stored row rejected by the byte/type gate is invalid, not missing.
        return reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
    }, cancellationToken);

    // The projected fields are byte-bounded before the managed adapter materializes them.
    // SQLite length(TEXT) stops at an embedded NUL, unlike length(CAST(... AS BLOB)).
    internal static string ConversationListSql(bool firstPage) =>
        "SELECT CASE WHEN typeof(key) = 'text' AND length(CAST(key AS BLOB)) = $keybytes THEN key ELSE NULL END, " +
        ConversationValueProjection + " " +
        "FROM workspace_values WHERE key " + (firstPage ? ">=" : ">") +
        " $lower AND key < $upper ORDER BY key LIMIT $limit;";

    internal Task<ConversationListPage> ListConversationsAsync(WorkspaceId workspaceId, string? afterId,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (afterId is not null && (!Guid.TryParseExact(afterId, "N", out var cursor) ||
                !string.Equals(cursor.ToString("N"), afterId, StringComparison.Ordinal)))
            return new ConversationListPage(ConversationListStatus.Invalid, [], null);
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        // The key range selects only this authoritative value family. The extra bounded row
        // establishes whether another page exists without counting or copying the whole workspace.
        var lower = afterId is null ? ConversationKeyPrefix : ConversationKeyPrefix + afterId;
        var upper = ConversationKeyPrefix[..^1] + ";";
        command.CommandText = ConversationListSql(afterId is null);
        command.Parameters.AddWithValue("$lower", lower);
        command.Parameters.AddWithValue("$upper", upper);
        command.Parameters.AddWithValue("$limit", ListWorkspaceConversations.PageSize + 1);
        // UTF-8 takes at most three bytes per UTF-16 code unit. The parser still checks
        // the exact serialized UTF-16 limit after this conservative storage byte gate.
        command.Parameters.AddWithValue("$maxbytes", ConversationMaximumStorageBytes);
        command.Parameters.AddWithValue("$keybytes", ConversationKeyPrefix.Length + 32);
        using var reader = command.ExecuteReader();
        var entries = new List<ConversationListEntry>();
        string? next = null;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.IsDBNull(0) || reader.IsDBNull(1) ||
                !WorkspaceConversation.TryParseStorageJson(reader.GetString(1), out var conversation) ||
                !string.Equals(conversation!.WorkspaceId, workspaceId.Value, StringComparison.Ordinal) ||
                !string.Equals(reader.GetString(0), ConversationKeyPrefix + conversation.Id, StringComparison.Ordinal))
                return new ConversationListPage(ConversationListStatus.Invalid, [], null);
            if (entries.Count == ListWorkspaceConversations.PageSize)
            {
                next = entries[^1].Id;
                break;
            }
            entries.Add(new(conversation.Id, conversation.CreatedAtUtc, conversation.Messages.Count));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new ConversationListPage(ConversationListStatus.Completed, entries.AsReadOnly(), next);
    }, cancellationToken);

    internal Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
        WorkspaceId workspaceId, CancellationToken cancellationToken, Action? beforeCommit = null,
        Action? afterCommit = null) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.WorkspaceId, workspaceId.Value, StringComparison.Ordinal) ||
            !WorkspaceConversation.TryParseStorageJson(snapshot.ToStorageJson(), out _))
            return ConversationDeleteStoreStatus.Conflict;
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using var read = connection.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = "SELECT " + ConversationValueProjection + " FROM workspace_values WHERE key=$key;";
            read.Parameters.AddWithValue("$key", ConversationKeyPrefix + snapshot.Id);
            read.Parameters.AddWithValue("$maxbytes", ConversationMaximumStorageBytes);
            using var reader = read.ExecuteReader();
            if (!reader.Read()) return ConversationDeleteStoreStatus.NotFound;
            if (reader.IsDBNull(0)) return ConversationDeleteStoreStatus.Conflict;
            var current = reader.GetString(0);
            reader.Close();
            var expected = snapshot.ToStorageJson();
            if (!string.Equals(current, expected, StringComparison.Ordinal))
                return ConversationDeleteStoreStatus.Conflict;
            cancellationToken.ThrowIfCancellationRequested();
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM workspace_values WHERE key=$key AND value=$value;";
            delete.Parameters.AddWithValue("$key", ConversationKeyPrefix + snapshot.Id);
            delete.Parameters.AddWithValue("$value", expected);
            if (delete.ExecuteNonQuery() != 1) return ConversationDeleteStoreStatus.Conflict;
            beforeCommit?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            afterCommit?.Invoke();
            return ConversationDeleteStoreStatus.Deleted;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal ResearchExperiment? GetResearchExperiment(string experimentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", ResearchExperimentKeyPrefix + experimentId);
        var json = command.ExecuteScalar() as string;
        return json is null ? null : RestoreResearchExperiment(experimentId, json);
    }

    internal Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ResearchExperiment.HasText(question))
            throw new ArgumentException("Ungültige Experimentänderung.");
        return UpdateExperimentAsync(experimentId, record => record[nameof(ResearchExperiment.Question)] = question, cancellationToken);
    }

    internal Task<ResearchExperiment?> UpdateResearchExperimentRawObservationsAsync(string experimentId,
        string expectedRawObservations, string rawObservations,
        CancellationToken cancellationToken)
    {
        if (expectedRawObservations is null || !ResearchExperiment.IsValidRawObservations(rawObservations))
            throw new ArgumentException("Ungültige Rohbeobachtungen.", nameof(rawObservations));
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = database.Open();
            using var transaction = connection.BeginTransaction(deferred: false);
            try
            {
                var key = ResearchExperimentKeyPrefix + experimentId;
                string? json;
                using (var read = connection.CreateCommand())
                {
                    read.Transaction = transaction;
                    read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                    read.Parameters.AddWithValue("$key", key);
                    json = read.ExecuteScalar() as string;
                }
                if (json is null) { transaction.Commit(); return null; }
                var original = RestoreResearchExperiment(experimentId, json);
                if (!string.Equals(original.RawObservations, expectedRawObservations, StringComparison.Ordinal))
                { transaction.Commit(); return null; }
                var record = JsonNode.Parse(json) as JsonObject ??
                    throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ein ungültiges Forschungsexperiment.");
                if (rawObservations.Length == 0)
                    record.Remove(nameof(ResearchExperiment.RawObservations));
                else
                    record[nameof(ResearchExperiment.RawObservations)] = rawObservations;
                var updatedJson = record.ToJsonString(ResearchJsonOptions);
                var updated = RestoreResearchExperiment(experimentId, updatedJson);
                cancellationToken.ThrowIfCancellationRequested();
                using (var write = connection.CreateCommand())
                {
                    write.Transaction = transaction;
                    write.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                    write.Parameters.AddWithValue("$key", key);
                    write.Parameters.AddWithValue("$value", updatedJson);
                    if (write.ExecuteNonQuery() != 1) { transaction.Commit(); return null; }
                }
                cancellationToken.ThrowIfCancellationRequested();
                transaction.Commit();
                return updated;
            }
            catch { transaction.Rollback(); throw; }
        }, cancellationToken);
    }

    internal Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ResearchExperiment.HasText(setup))
            throw new ArgumentException("Ungültige Experimentänderung.");
        return UpdateExperimentAsync(experimentId, record => record[nameof(ResearchExperiment.Setup)] = setup, cancellationToken);
    }

    internal Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
        string softwareVersion, string dataVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ResearchExperiment.HasText(softwareVersion) || !ResearchExperiment.HasText(dataVersion))
            throw new ArgumentException("Ungültige Experimentänderung.");
        return UpdateExperimentAsync(experimentId, record =>
        {
            record[nameof(ResearchExperiment.SoftwareVersion)] = softwareVersion;
            record[nameof(ResearchExperiment.DataVersion)] = dataVersion;
        }, cancellationToken);
    }

    internal Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
        IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ResearchExperiment.TryCopyText(reproductionSteps, out var snapshot))
            throw new ArgumentException("Ungültige Experimentänderung.");
        return UpdateExperimentAsync(experimentId, record =>
            record[nameof(ResearchExperiment.ReproductionSteps)] = JsonSerializer.SerializeToNode(snapshot, ResearchJsonOptions),
            cancellationToken);
    }

    internal Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
        IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ResearchExperiment.TryCopyText(sourceReferences, out var snapshot))
            throw new ArgumentException("Ungültige Experimentänderung.");
        return UpdateExperimentAsync(experimentId, record =>
            record[nameof(ResearchExperiment.SourceReferences)] = JsonSerializer.SerializeToNode(snapshot, ResearchJsonOptions),
            cancellationToken);
    }

    internal Task<ResearchExperiment?> UpdateResearchExperimentMeasureAsync(string experimentId, int measureIndex,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ResearchExperiment.IsValidMeasure(measure))
            throw new ArgumentException("Ungültige Messgröße.", nameof(measure));
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            var key = ResearchExperimentKeyPrefix + experimentId;
            string? json;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                read.Parameters.AddWithValue("$key", key);
                json = read.ExecuteScalar() as string;
            }
            if (json is null) { transaction.Commit(); return null; }
            var original = RestoreResearchExperiment(experimentId, json);
            var record = JsonNode.Parse(json) as JsonObject ??
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ein ungültiges Forschungsexperiment.");
            if (record[nameof(ResearchExperiment.Measures)] is not JsonArray measures || measureIndex < 0 ||
                measureIndex >= measures.Count || measures.Count != expectedMeasures.Count)
            { transaction.Commit(); return null; }
            if (!original.Measures.SequenceEqual(expectedMeasures)) { transaction.Commit(); return null; }
            if (measures[measureIndex] is not JsonObject measureObject)
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Messgröße.");
            measureObject[nameof(ResearchExperimentMeasure.Name)] = measure.Name;
            measureObject[nameof(ResearchExperimentMeasure.Value)] = measure.Value;
            measureObject[nameof(ResearchExperimentMeasure.Unit)] = measure.Unit is null ? null : JsonValue.Create(measure.Unit);
            var updatedJson = record.ToJsonString(ResearchJsonOptions);
            var updated = RestoreResearchExperiment(experimentId, updatedJson);
            cancellationToken.ThrowIfCancellationRequested();
            using (var write = connection.CreateCommand())
            {
                write.Transaction = transaction;
                write.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                write.Parameters.AddWithValue("$key", key);
                write.Parameters.AddWithValue("$value", updatedJson);
                if (write.ExecuteNonQuery() != 1) { transaction.Commit(); return null; }
            }
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return updated;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task<ResearchExperiment?> AppendResearchExperimentMeasureAsync(string experimentId,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken)
    {
        var expectedSnapshot = expectedMeasures?.ToArray();
        var measureSnapshot = measure is null ? null : new ResearchExperimentMeasure(measure.Name, measure.Value, measure.Unit);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(experimentId) || expectedSnapshot is null || measureSnapshot is null ||
                !expectedSnapshot.All(ResearchExperiment.IsValidMeasure) || !ResearchExperiment.IsValidMeasure(measureSnapshot))
                throw new ArgumentException("Ungültige Messgrößen.");
            using var connection = database.Open();
            using var transaction = connection.BeginTransaction(deferred: false);
            try
            {
                var key = ResearchExperimentKeyPrefix + experimentId;
                string? json;
                using (var read = connection.CreateCommand())
                {
                    read.Transaction = transaction;
                    read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                    read.Parameters.AddWithValue("$key", key);
                    json = read.ExecuteScalar() as string;
                }
                if (json is null) { transaction.Commit(); return null; }
                var original = RestoreResearchExperiment(experimentId, json);
                var record = JsonNode.Parse(json) as JsonObject ??
                    throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ein ungültiges Forschungsexperiment.");
                if (record[nameof(ResearchExperiment.Measures)] is not JsonArray measures ||
                    !original.Measures.SequenceEqual(expectedSnapshot))
                { transaction.Commit(); return null; }
                measures.Add(JsonSerializer.SerializeToNode(measureSnapshot, ResearchJsonOptions));
                var updatedJson = record.ToJsonString(ResearchJsonOptions);
                var updated = RestoreResearchExperiment(experimentId, updatedJson);
                cancellationToken.ThrowIfCancellationRequested();
                using (var write = connection.CreateCommand())
                {
                    write.Transaction = transaction;
                    write.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                    write.Parameters.AddWithValue("$key", key);
                    write.Parameters.AddWithValue("$value", updatedJson);
                    if (write.ExecuteNonQuery() != 1) { transaction.Commit(); return null; }
                }
                cancellationToken.ThrowIfCancellationRequested();
                transaction.Commit();
                return updated;
            }
            catch { transaction.Rollback(); throw; }
        }, cancellationToken);
    }

    private Task<ResearchExperiment?> UpdateExperimentAsync(string experimentId, Action<JsonObject> edit,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            var key = ResearchExperimentKeyPrefix + experimentId;
            string? json;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                read.Parameters.AddWithValue("$key", key);
                json = read.ExecuteScalar() as string;
            }
            if (json is null)
            {
                transaction.Commit();
                return null;
            }

            // Validate the original too, so editing cannot silently repair a corrupt record.
            _ = RestoreResearchExperiment(experimentId, json);
            var record = JsonNode.Parse(json) as JsonObject ??
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ein ungültiges Forschungsexperiment.");
            edit(record);
            var updatedJson = record.ToJsonString(ResearchJsonOptions);
            ResearchExperiment updated;
            try { updated = RestoreResearchExperiment(experimentId, updatedJson); }
            catch (WorkspaceDatabaseException exception)
            {
                throw new ArgumentException("Ungültige Experimentänderung.", nameof(edit), exception);
            }

            cancellationToken.ThrowIfCancellationRequested();
            using (var write = connection.CreateCommand())
            {
                write.Transaction = transaction;
                write.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                write.Parameters.AddWithValue("$key", key);
                write.Parameters.AddWithValue("$value", updatedJson);
                if (write.ExecuteNonQuery() != 1)
                    throw new WorkspaceDatabaseException("Das Forschungsexperiment wurde während der Aktualisierung entfernt.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return updated;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal IReadOnlyList<ResearchExperiment> ListResearchExperiments(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT key,value FROM workspace_values WHERE substr(key,1,length($prefix))=$prefix ORDER BY key;";
        command.Parameters.AddWithValue("$prefix", ResearchExperimentKeyPrefix);
        using var reader = command.ExecuteReader();
        var experiments = new List<ResearchExperiment>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = reader.GetString(0);
            var id = key[ResearchExperimentKeyPrefix.Length..];
            experiments.Add(RestoreResearchExperiment(id, reader.GetString(1)));
        }
        return experiments;
    }

    private static ResearchExperiment RestoreResearchExperiment(string expectedId, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty(nameof(ResearchExperiment.Kind), out var kindElement) ||
                kindElement.ValueKind != JsonValueKind.Number || !kindElement.TryGetInt32(out var kindValue) ||
                !Enum.IsDefined((ResearchExperimentKind)kindValue))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ein ungültiges Forschungsexperiment.");

            var rawObservations = string.Empty;
            if (document.RootElement.TryGetProperty(nameof(ResearchExperiment.RawObservations), out var observationsElement))
            {
                if (observationsElement.ValueKind != JsonValueKind.String)
                    throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ungültige Rohbeobachtungen.");
                rawObservations = observationsElement.GetString()!;
            }

            var stored = JsonSerializer.Deserialize<StoredResearchExperiment>(json, ResearchJsonOptions);
            if (stored is null || !string.Equals(stored.Id, expectedId, StringComparison.Ordinal) ||
                !ResearchExperiment.TryRestore(stored.Id, stored.Kind, stored.Question, stored.Setup,
                    stored.SoftwareVersion, stored.DataVersion, stored.ReproductionSteps,
                    stored.SourceReferences, stored.Measures, rawObservations, out var experiment))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ein ungültiges Forschungsexperiment.");
            return experiment!;
        }
        catch (JsonException exception)
        {
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält ein ungültiges Forschungsexperiment.", exception);
        }
    }

    private sealed class StoredResearchExperiment
    {
        public StoredResearchExperiment() { }

        public string? Id { get; set; }
        public ResearchExperimentKind Kind { get; set; }
        public string? Question { get; set; }
        public string? Setup { get; set; }
        public string? SoftwareVersion { get; set; }
        public string? DataVersion { get; set; }
        public string[]? ReproductionSteps { get; set; }
        public string[]? SourceReferences { get; set; }
        public ResearchExperimentMeasure[]? Measures { get; set; }

        internal static StoredResearchExperiment From(ResearchExperiment experiment) => new()
        {
            Id = experiment.Id, Kind = experiment.Kind, Question = experiment.Question, Setup = experiment.Setup,
            SoftwareVersion = experiment.SoftwareVersion, DataVersion = experiment.DataVersion,
            ReproductionSteps = experiment.ReproductionSteps.ToArray(),
            SourceReferences = experiment.SourceReferences.ToArray(), Measures = experiment.Measures.ToArray()
        };
    }

    internal Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, WorkspaceId workspaceId,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (reference.WorkspaceId != workspaceId) return BookmarkSaveStatus.WorkspaceMismatch;
        if (!SourceDocumentPathRules.IsCanonicalIdentityPath(reference.RelativePath) ||
            reference.Revision is not { Length: 64 } revision ||
            !revision.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f') ||
            !Guid.TryParseExact(reference.SourceId, "N", out _))
            throw new ArgumentException("Ungültige Lesezeichenreferenz.", nameof(reference));

        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using var grant = connection.CreateCommand(); grant.Transaction = transaction;
            grant.CommandText = "SELECT 1 FROM source_grants WHERE source_id=$source AND enabled=1 LIMIT 1;";
            grant.Parameters.AddWithValue("$source", reference.SourceId);
            if (grant.ExecuteScalar() is null)
            {
                transaction.Rollback();
                return BookmarkSaveStatus.SourceNotAuthorized;
            }

            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO bookmarks(workspace_id,source_id,relative_path,revision) VALUES($workspace,$source,$path,$revision) " +
                                  "ON CONFLICT(workspace_id,source_id,relative_path) DO UPDATE SET revision=excluded.revision;";
            command.Parameters.AddWithValue("$workspace", workspaceId.Value);
            command.Parameters.AddWithValue("$source", reference.SourceId);
            command.Parameters.AddWithValue("$path", reference.RelativePath);
            command.Parameters.AddWithValue("$revision", revision);
            command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return BookmarkSaveStatus.Saved;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal IReadOnlyList<BookmarkReference> ListBookmarks(WorkspaceId workspaceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT workspace_id,source_id,relative_path,revision FROM bookmarks WHERE workspace_id=$workspace ORDER BY source_id,relative_path;";
        command.Parameters.AddWithValue("$workspace", workspaceId.Value);
        using var reader = command.ExecuteReader(); var references = new List<BookmarkReference>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!WorkspaceId.TryParse(reader.GetString(0), out var savedWorkspace) ||
                !BookmarkReference.TryCreate(savedWorkspace, reader.GetString(1), reader.GetString(2), reader.GetString(3), out var reference))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Lesezeichenreferenz.");
            references.Add(reference!);
        }
        return references;
    }

    internal bool RemoveBookmark(WorkspaceId workspaceId, string sourceId, string relativePath,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(sourceId, "N", out _) || !SourceDocumentPathRules.IsCanonicalIdentityPath(relativePath))
            throw new ArgumentException("Ungültige Lesezeichenreferenz.");
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "DELETE FROM bookmarks WHERE workspace_id=$workspace AND source_id=$source AND relative_path=$path;";
        command.Parameters.AddWithValue("$workspace", workspaceId.Value);
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$path", relativePath);
        var removed = command.ExecuteNonQuery() == 1;
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return removed;
    }

    internal Task CreateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(note);
        ValidateNote(note);
        if (note.SourceReference is not null)
            throw new ArgumentException("Eine neue Notiz muss ohne Fundstellenreferenz angelegt werden.", nameof(note));
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO notes(note_id,content,created_utc_ticks,updated_utc_ticks,revision,source_workspace_id,source_id,source_relative_path,source_revision) VALUES($id,$content,$created,$updated,$revision,$sourceWorkspace,$source,$path,$sourceRevision);";
            BindNote(command, note);
            command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!WorkspaceLearningPath.TryCreateStored(path.Id, path.Name, path.CreatedAtUtc.UtcTicks, out _))
            throw new ArgumentException("Ungültiger Lernpfad.", nameof(path));
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO learning_paths(path_id,name,created_utc_ticks) VALUES($id,$name,$created);";
            command.Parameters.AddWithValue("$id", path.Id);
            command.Parameters.AddWithValue("$name", path.Name);
            command.Parameters.AddWithValue("$created", path.CreatedAtUtc.UtcTicks);
            command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!WorkspaceLearningPath.TryCreateStored(path.Id, path.Name, path.CreatedAtUtc.UtcTicks, out _))
            throw new ArgumentException("Ungültiger Lernpfad.", nameof(path));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "UPDATE learning_paths SET name=$name WHERE path_id=$id;";
            command.Parameters.AddWithValue("$id", path.Id);
            command.Parameters.AddWithValue("$name", path.Name);
            var updated = command.ExecuteNonQuery() == 1;
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return updated;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal WorkspaceLearningPath? GetLearningPath(string pathId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT path_id,name,created_utc_ticks FROM learning_paths WHERE path_id=$id;";
        command.Parameters.AddWithValue("$id", pathId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadLearningPath(reader) : null;
    }

    internal IReadOnlyList<WorkspaceLearningPath> ListLearningPaths(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CASE WHEN typeof(path_id)='text' THEN path_id ELSE NULL END,
                   CASE WHEN typeof(name)='text' THEN name ELSE NULL END,
                   CASE WHEN typeof(created_utc_ticks)='integer' THEN created_utc_ticks ELSE NULL END
            FROM learning_paths ORDER BY created_utc_ticks,path_id;
            """;
        using var reader = command.ExecuteReader();
        var paths = new List<WorkspaceLearningPath>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            paths.Add(ReadLearningPath(reader));
        }
        return paths;
    }

    internal static WorkspaceLearningPath ReadLearningPath(SqliteDataReader reader)
    {
        if (reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2) ||
            !WorkspaceLearningPath.TryCreateStored(reader.GetString(0), reader.GetString(1),
                reader.GetInt64(2), out var path))
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält einen ungültigen Lernpfad.");
        return path!;
    }

    internal WorkspaceNote? GetNote(string workspaceId, string noteId, CancellationToken cancellationToken, Action? afterRead = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT note_id,content,created_utc_ticks,updated_utc_ticks,revision,source_workspace_id,source_id,source_relative_path,source_revision FROM notes WHERE note_id=$id;";
        command.Parameters.AddWithValue("$id", noteId);
        using var reader = command.ExecuteReader();
        var hasNote = reader.Read();
        afterRead?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        return hasNote ? ReadNote(reader, workspaceId) : null;
    }

    internal IReadOnlyList<BookmarkReference>? ReadNoteReferences(string workspaceId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        // Bound rows before filtering. Reject malformed or oversized fields before materializing strings.
        command.CommandText = """
            SELECT source_workspace_id, source_id, source_relative_path, source_revision,
                (source_workspace_id IS NULL OR (typeof(source_workspace_id)='text' AND length(CAST(source_workspace_id AS BLOB))<=128))
                AND (source_id IS NULL OR (typeof(source_id)='text' AND length(CAST(source_id AS BLOB))<=128))
                AND (source_relative_path IS NULL OR (typeof(source_relative_path)='text' AND length(CAST(source_relative_path AS BLOB))<=16384))
                AND (source_revision IS NULL OR (typeof(source_revision)='text' AND length(CAST(source_revision AS BLOB))<=256))
            FROM notes LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", IWorkspaceNoteStore.ReferenceScanLimit + 1);
        using var reader = command.ExecuteReader();
        var references = new List<BookmarkReference>();
        var count = 0;
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (++count > IWorkspaceNoteStore.ReferenceScanLimit || !reader.GetBoolean(4)) return null;
            if (ReadSourceReference(reader, workspaceId) is { } reference) references.Add(reference);
        }
        return references.AsReadOnly();
    }

    internal IReadOnlyList<WorkspaceNote> ListNotes(string workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT note_id,content,created_utc_ticks,updated_utc_ticks,revision,source_workspace_id,source_id,source_relative_path,source_revision FROM notes ORDER BY created_utc_ticks,note_id;";
        using var reader = command.ExecuteReader();
        var notes = new List<WorkspaceNote>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            notes.Add(ReadNote(reader, workspaceId));
        }
        return notes;
    }

    internal Task<bool> UpdateNoteAsync(string workspaceId, WorkspaceNote note, WorkspaceNote expectedSnapshot,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(expectedSnapshot);
        ValidateNote(note);
        if (!string.Equals(note.Id, expectedSnapshot.Id, StringComparison.Ordinal) ||
            note.CreatedAtUtc != expectedSnapshot.CreatedAtUtc || expectedSnapshot.Revision < 0 ||
            note.Revision != checked(expectedSnapshot.Revision + 1))
            throw new ArgumentException("Der Notiz-Snapshot passt nicht zur Schreibvorbedingung.", nameof(note));
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            // The row is authoritative for the binding decision; caller snapshots only supply the CAS revision.
            BookmarkReference? currentReference;
            using (var current = connection.CreateCommand())
            {
                current.Transaction = transaction;
                current.CommandText = "SELECT source_workspace_id,source_id,source_relative_path,source_revision FROM notes WHERE note_id=$expectedId AND revision=$expectedRevision;";
                current.Parameters.AddWithValue("$expectedId", expectedSnapshot.Id);
                current.Parameters.AddWithValue("$expectedRevision", expectedSnapshot.Revision);
                using var reader = current.ExecuteReader();
                if (!reader.Read()) { transaction.Rollback(); return false; }
                currentReference = ReadSourceReference(reader, workspaceId);
            }

            var startsNewBinding = note.SourceReference is not null && note.SourceReference != currentReference;
            if (startsNewBinding && note.SourceReference is { } reference)
            {
                if (!string.Equals(reference.WorkspaceId.Value, workspaceId, StringComparison.Ordinal))
                { transaction.Rollback(); return false; }
                using var grant = connection.CreateCommand(); grant.Transaction = transaction;
                grant.CommandText = "SELECT 1 FROM source_grants WHERE source_id=$source AND enabled=1 LIMIT 1;";
                grant.Parameters.AddWithValue("$source", reference.SourceId);
                if (grant.ExecuteScalar() is null) { transaction.Rollback(); return false; }
            }
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "UPDATE notes SET content=$content,updated_utc_ticks=$updated,revision=$revision,source_workspace_id=$sourceWorkspace,source_id=$source,source_relative_path=$path,source_revision=$sourceRevision WHERE note_id=$expectedId AND revision=$expectedRevision;";
            BindNote(command, note);
            command.Parameters.AddWithValue("$expectedId", expectedSnapshot.Id);
            command.Parameters.AddWithValue("$expectedRevision", expectedSnapshot.Revision);
            var updated = command.ExecuteNonQuery() == 1;
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return updated;
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    internal Task<bool> DeleteNoteAsync(WorkspaceNote snapshot,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!IsNoteId(snapshot.Id) || snapshot.Revision < 0)
            throw new ArgumentException("Ungültige Notiz-ID oder Revision.", nameof(snapshot));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "DELETE FROM notes WHERE note_id=$id AND revision=$revision;";
        command.Parameters.AddWithValue("$id", snapshot.Id);
        command.Parameters.AddWithValue("$revision", snapshot.Revision);
        var removed = command.ExecuteNonQuery() == 1;
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return removed;
    }, cancellationToken);

    internal Task WriteAsync(Action<WorkspaceWriteSession> write, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(write);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            write(new WorkspaceWriteSession((key, value) => SetInTransaction(connection, transaction, key, value)));
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    private static void SetInTransaction(SqliteConnection connection, SqliteTransaction transaction, string key, string value)
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "INSERT INTO workspace_values(key, value) VALUES($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key); command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static void BindNote(SqliteCommand command, WorkspaceNote note)
    {
        command.Parameters.AddWithValue("$id", note.Id);
        command.Parameters.AddWithValue("$content", note.Content);
        command.Parameters.AddWithValue("$created", note.CreatedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$updated", note.UpdatedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$revision", note.Revision);
        command.Parameters.AddWithValue("$sourceWorkspace", (object?)note.SourceReference?.WorkspaceId.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)note.SourceReference?.SourceId ?? DBNull.Value);
        command.Parameters.AddWithValue("$path", (object?)note.SourceReference?.RelativePath ?? DBNull.Value);
        command.Parameters.AddWithValue("$sourceRevision", (object?)note.SourceReference?.Revision ?? DBNull.Value);
    }

    private static WorkspaceNote ReadNote(SqliteDataReader reader, string workspaceId)
    {
        var reference = ReadSourceReference(reader, workspaceId, 5);
        if (!WorkspaceNote.TryCreateStored(reader.GetString(0), reader.GetString(1), reader.GetInt64(2),
                reader.GetInt64(3), reader.GetInt64(4), out var note, reference))
            throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Notiz.");
        return note!;
    }

    private static BookmarkReference? ReadSourceReference(SqliteDataReader reader, string workspaceId,
        int firstColumn = 0)
    {
        BookmarkReference? reference = null;
        var hasReference = !reader.IsDBNull(firstColumn) || !reader.IsDBNull(firstColumn + 1) ||
                           !reader.IsDBNull(firstColumn + 2) || !reader.IsDBNull(firstColumn + 3);
        if (hasReference)
        {
            if (reader.IsDBNull(firstColumn) || reader.IsDBNull(firstColumn + 1) ||
                reader.IsDBNull(firstColumn + 2) || reader.IsDBNull(firstColumn + 3) ||
                !WorkspaceId.TryParse(reader.GetString(firstColumn), out var sourceWorkspace) ||
                !string.Equals(sourceWorkspace.Value, workspaceId, StringComparison.Ordinal) ||
                !BookmarkReference.TryCreate(sourceWorkspace, reader.GetString(firstColumn + 1),
                    reader.GetString(firstColumn + 2), reader.GetString(firstColumn + 3), out reference))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige Notizreferenz.");
        }
        return reference;
    }

    private static void ValidateNote(WorkspaceNote note)
    {
        if (!WorkspaceNote.TryCreateStored(note.Id, note.Content, note.CreatedAtUtc.UtcTicks,
                note.UpdatedAtUtc.UtcTicks, note.Revision, out _))
            throw new ArgumentException("Ungültige Notiz.", nameof(note));
    }

    private static bool IsNoteId(string? noteId) => Guid.TryParseExact(noteId, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), noteId, StringComparison.Ordinal);

    internal SourceGrant? CommitGrant(string sourceId, string root, int maxSources,
        SourceFormats formats, SourceGrant? expected, bool compare, Action clearIndex, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(formats)) throw new ArgumentOutOfRangeException(nameof(formats));
        if (!Guid.TryParseExact(sourceId, "N", out _) || string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Ungültige Quellenidentität oder Wurzel.");
        var fullRoot = Path.GetFullPath(root);
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var previous = ReadGrant(connection, transaction, sourceId);
        if (compare)
        {
            if (previous != expected || previous is { IsEnabled: true }) return null;
            using var roots = connection.CreateCommand();
            roots.Transaction = transaction;
            roots.CommandText = "SELECT root FROM source_grants WHERE enabled=1;";
            using var reader = roots.ExecuteReader();
            while (reader.Read())
                if (SourcePathRules.Overlaps(reader.GetString(0), fullRoot)) return null;
        }
        var previousRoot = previous?.Root;
        if (previousRoot is not null)
        {
            if (!MaiksB.Studio.Core.Sources.SourcePathRules.SamePath(previousRoot, fullRoot))
                throw new InvalidOperationException("Eine Quellen-ID ist unveränderlich an ihre ausgewählte Wurzel gebunden.");
            fullRoot = previousRoot;
        }
        using (var count = connection.CreateCommand())
        {
            count.Transaction = transaction;
            count.CommandText = "SELECT COUNT(*) FROM source_grants WHERE enabled=1 AND source_id<>$id;";
            count.Parameters.AddWithValue("$id", sourceId);
            if (Convert.ToInt32(count.ExecuteScalar()) >= maxSources)
                throw new InvalidOperationException("Der Arbeitsbereich hat die maximale Anzahl an aktiven Quellen erreicht.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        // Keep the workspace writer reservation until old derived rows are gone.
        // A failed regrant can leave an empty index, never a new grant over stale rows.
        var generation = previous is null ? 0 : checked(previous.Generation + 1);
        clearIndex();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO source_grants(source_id,root,enabled,formats,generation) VALUES($id,$root,1,$formats,$generation)
            ON CONFLICT(source_id) DO UPDATE SET enabled=1, formats=excluded.formats, generation=excluded.generation, access_mode=0;
            """;
        command.Parameters.AddWithValue("$id", sourceId);
        command.Parameters.AddWithValue("$root", fullRoot);
        command.Parameters.AddWithValue("$formats", (int)formats);
        command.Parameters.AddWithValue("$generation", generation);
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return new(sourceId, fullRoot, true, formats, generation);
    }

    private static SourceGrant? ReadGrant(SqliteConnection connection, SqliteTransaction transaction, string sourceId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT root,enabled,formats,generation,access_mode FROM source_grants WHERE source_id=$id;";
        command.Parameters.AddWithValue("$id", sourceId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var grant = new SourceGrant(sourceId, reader.GetString(0), reader.GetInt32(1) == 1,
            (SourceFormats)reader.GetInt32(2), reader.GetInt64(3)) { AccessMode = ReadAccessMode(reader, 4) };
        if (reader.Read()) throw new WorkspaceDatabaseException("Mehrdeutige Quellenfreigabe.");
        return grant;
    }

    private static SourceAccessMode ReadAccessMode(SqliteDataReader reader, int ordinal)
    {
        if (reader.GetValue(ordinal) is not long value || value is not (0 or 1))
            throw new WorkspaceDatabaseException("Ungültiger Quellenzugriffsmodus.");
        return (SourceAccessMode)value;
    }

    internal SourceAccessModeChangeResult ChangeAccessMode(SourceGrant expected, SourceAccessMode mode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = ReadGrant(connection, transaction, expected.SourceId);
        if (current is not { IsEnabled: true } || current != expected)
            return new(SourceAccessModeChangeStatus.StaleOrUnavailable);
        if (current.AccessMode == mode)
            return new(SourceAccessModeChangeStatus.Unchanged, current);
        var generation = checked(current.Generation + 1);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE source_grants SET access_mode=$mode,generation=$generation WHERE source_id=$id AND enabled=1;";
        command.Parameters.AddWithValue("$mode", (int)mode);
        command.Parameters.AddWithValue("$generation", generation);
        command.Parameters.AddWithValue("$id", current.SourceId);
        if (command.ExecuteNonQuery() != 1)
            throw new WorkspaceDatabaseException("Veraltete Quellenfreigabe.");
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return new(SourceAccessModeChangeStatus.Changed, current with { AccessMode = mode, Generation = generation });
    }

    internal void PublishWhileAuthorized(SourceGrant expected, Action publish)
    {
        // Same lock order as grant changes: workspace first, then derived index.
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!expected.IsEnabled || ReadGrant(connection, transaction, expected.SourceId) != expected)
            throw new InvalidOperationException("Veraltete Quellenfreigabe.");
        publish();
        transaction.Commit();
    }

    internal WorkspaceDatabaseFiles.TextFilePublicationStatus PublishDraftCopyWhileAuthorized(SourceGrant expected,
        string destination, Func<bool> isCurrent, CancellationToken token,
        Func<WorkspaceDatabaseFiles.TextFilePublicationStatus> publish)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        // Serialize the short publication boundary with source grant changes, exactly as index publication does.
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!expected.PermitsExplicitWrite || ReadGrant(connection, transaction, expected.SourceId) != expected || !isCurrent())
            return WorkspaceDatabaseFiles.TextFilePublicationStatus.NotAuthorized;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT root FROM source_grants;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                if (SourcePathRules.Overlaps(reader.GetString(0), Path.GetFullPath(destination)))
                    return WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed;
            }
        }
        token.ThrowIfCancellationRequested();
        if (!isCurrent()) return WorkspaceDatabaseFiles.TextFilePublicationStatus.NotAuthorized;
        var result = publish();
        // There is no DB mutation. If lock/transaction completion fails after publication, do not claim no effect.
        try { transaction.Commit(); }
        catch (SqliteException) when (result is WorkspaceDatabaseFiles.TextFilePublicationStatus.Exported or
            WorkspaceDatabaseFiles.TextFilePublicationStatus.OutcomeUnknown)
        { return WorkspaceDatabaseFiles.TextFilePublicationStatus.OutcomeUnknown; }
        return result;
    }

    internal MarkdownOriginalSaveResult PublishOriginalWhileAuthorized(SourceGrant expected,
        Func<bool> isCurrent, CancellationToken token, Func<MarkdownOriginalSaveResult> publish)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!expected.PermitsExplicitWrite || ReadGrant(connection, transaction, expected.SourceId) != expected || !isCurrent())
            return new(MarkdownOriginalSaveStatus.NotAuthorized);
        token.ThrowIfCancellationRequested();
        if (!isCurrent()) return new(MarkdownOriginalSaveStatus.NotAuthorized);
        var result = publish();
        try { transaction.Commit(); }
        catch (SqliteException) when (result.RecoveryEntry is not null)
        { return result with { Status = MarkdownOriginalSaveStatus.OutcomeUnknown, NativeIdentity = null }; }
        return result;
    }

    internal MarkdownSourceCreateStatus PublishCreateWhileAuthorized(SourceGrant expected,
        Func<bool> isCurrent, CancellationToken token, Func<MarkdownSourceCreateStatus> publish)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!expected.PermitsExplicitWrite || ReadGrant(connection, transaction, expected.SourceId) != expected || !isCurrent())
            return MarkdownSourceCreateStatus.NotAuthorized;
        token.ThrowIfCancellationRequested();
        var result = publish();
        try { transaction.Commit(); }
        catch (SqliteException) when (result is MarkdownSourceCreateStatus.Created or MarkdownSourceCreateStatus.OutcomeUnknown)
        { return MarkdownSourceCreateStatus.OutcomeUnknown; }
        return result;
    }

    internal MarkdownSourceMoveStatus PublishMoveWhileAuthorized(SourceGrant expected,
        Func<bool> isCurrent, CancellationToken token, Func<MarkdownSourceMoveStatus> publish)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!expected.PermitsExplicitWrite || ReadGrant(connection, transaction, expected.SourceId) != expected || !isCurrent())
            return MarkdownSourceMoveStatus.NotAuthorized;
        token.ThrowIfCancellationRequested();
        var result = publish();
        try { transaction.Commit(); }
        catch (SqliteException) when (result is MarkdownSourceMoveStatus.Moved or MarkdownSourceMoveStatus.OutcomeUnknown)
        { return MarkdownSourceMoveStatus.OutcomeUnknown; }
        return result;
    }

    internal MarkdownSourceDeleteResult PublishDeleteWhileAuthorized(SourceGrant expected,
        Func<bool> isCurrent, CancellationToken token, Func<MarkdownSourceDeleteResult> publish)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!expected.PermitsExplicitWrite || ReadGrant(connection, transaction, expected.SourceId) != expected || !isCurrent())
            return new(MarkdownSourceDeleteStatus.NotAuthorized);
        token.ThrowIfCancellationRequested();
        var result = publish();
        try { transaction.Commit(); }
        catch (SqliteException) when (result.RecoveryEntry is not null)
        { return result with { Status = MarkdownSourceDeleteStatus.OutcomeUnknown }; }
        return result;
    }

    internal bool CleanupIfDisabled(string sourceId, Action cleanup)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (ReadGrant(connection, transaction, sourceId) is { IsEnabled: true }) return false;
        cleanup();
        transaction.Commit();
        return true;
    }

    internal void DisableGrant(string sourceId, SourceGrant? expected = null)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (expected is not null && ReadGrant(connection, transaction, sourceId) != expected)
            throw new WorkspaceDatabaseException("Veraltete Quellenfreigabe.");
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "UPDATE source_grants SET enabled=0,access_mode=0,generation=generation+1 WHERE source_id=$id AND enabled=1;";
        command.Parameters.AddWithValue("$id", sourceId); command.ExecuteNonQuery(); transaction.Commit();
    }

    internal bool IsGrantEnabled(string sourceId)
    {
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM source_grants WHERE source_id=$id AND enabled=1 LIMIT 1;";
        command.Parameters.AddWithValue("$id", sourceId); return command.ExecuteScalar() is not null;
    }

    internal IReadOnlyList<string> GetEnabledSourceIds(int limit, CancellationToken cancellationToken) =>
        GetEnabledSearchGrants(limit, cancellationToken).Select(grant => grant.SourceId).ToArray();

    internal IReadOnlyList<SearchGrantVersion> GetEnabledSearchGrants(int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT source_id,generation FROM source_grants WHERE enabled=1 ORDER BY source_id LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader(); var grants = new List<SearchGrantVersion>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            grants.Add(new(reader.GetString(0), reader.GetInt64(1)));
        }
        return grants;
    }

    internal IReadOnlyList<MaiksB.Studio.Core.Sources.SourceGrant> GetGrants(CancellationToken cancellationToken,
        Action? afterRead = null) => ReadGrants(includeDisabled: true, cancellationToken, afterRead);

    internal IReadOnlyList<MaiksB.Studio.Core.Sources.SourceGrant> GetEnabledGrants(CancellationToken cancellationToken) =>
        ReadGrants(includeDisabled: false, cancellationToken, afterRead: null);

    private IReadOnlyList<MaiksB.Studio.Core.Sources.SourceGrant> ReadGrants(bool includeDisabled,
        CancellationToken cancellationToken, Action? afterRead)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = includeDisabled
            ? "SELECT source_id,root,enabled,formats,generation,access_mode FROM source_grants ORDER BY source_id;"
            : "SELECT source_id,root,enabled,formats,generation,access_mode FROM source_grants WHERE enabled=1 ORDER BY source_id;";
        using var reader = command.ExecuteReader(); var grants = new List<MaiksB.Studio.Core.Sources.SourceGrant>();
        while (reader.Read())
        {
            afterRead?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            grants.Add(new SourceGrant(reader.GetString(0), reader.GetString(1), reader.GetInt32(2) == 1,
                (SourceFormats)reader.GetInt32(3), reader.GetInt64(4)) { AccessMode = ReadAccessMode(reader, 5) });
        }
        return grants;
    }

    internal async Task SetAsync(string key, string value, CancellationToken cancellationToken) => await Task.Run(() =>
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO workspace_values(key, value) VALUES($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken).ConfigureAwait(false);

    internal Task<string?> GetAsync(string key, CancellationToken cancellationToken) => Task.Run(() =>
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }, cancellationToken);
}
