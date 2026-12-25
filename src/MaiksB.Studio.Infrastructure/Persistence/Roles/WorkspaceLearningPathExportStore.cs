using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Builds a complete selected-path projection from a single read-only SQLite snapshot.</summary>
internal sealed class WorkspaceLearningPathExportStore(IWorkspaceDatabaseOpener database, WorkspaceId id,
    WorkspaceLearningSourceReferenceStore sources)
{
    // Existing learning content is stored in prefix rows, not relational child tables.
    // Bound the entire scan as well as the selected payload; an incomplete scan never succeeds.
    private const int MaximumScannedRowsPerKind = 10000;
    private const int MaximumRowBytes = 131072;

    internal Task<LearningPathExportPayload> PrepareAsync(string selectedPath, CancellationToken token) => Task.Run(() =>
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!WorkspaceId.TryParse(selectedPath, out _) || sources.WorkspaceId != id.Value)
                return Result(LearningPathExportStatus.SelectionMismatch);
            using var connection = database.Open();
            using var transaction = connection.BeginTransaction(deferred: true);
            var path = ReadPath(connection, transaction, selectedPath);
            if (path is null) return Result(LearningPathExportStatus.NotFound);
            var lessons = new List<WorkspaceLearningLesson>();
            var exercises = new List<WorkspaceLearningExercise>();
            var flashcards = new List<WorkspaceLearningFlashcard>();
            var attempts = new List<WorkspaceLearningExerciseAttempt>();
            var references = new List<WorkspaceLearningSourceReferences>();
            var lessonIds = new HashSet<string>(StringComparer.Ordinal);
            var exerciseIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (var (key, json) in ReadRows(connection, transaction, "learning.lesson.v1:", token))
            {
                var lesson = WorkspaceValuesStore.RestoreLesson(key, json);
                if (lesson.PathId != path.Id) continue;
                lessons.Add(lesson);
                if (!lessonIds.Add(lesson.Id)) return Result(LearningPathExportStatus.Invalid);
                CheckSelectedSize();
            }
            foreach (var (key, json) in ReadRows(connection, transaction, "learning.exercise.v1:", token))
            {
                // The existing restore parser alone accepts repeated exercise fields; export cannot.
                using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
                var exercise = WorkspaceValuesStore.RestoreExercise(key, json);
                if (!lessonIds.Contains(exercise.LessonId)) continue;
                exercises.Add(exercise);
                if (!exerciseIds.Add(exercise.Id)) return Result(LearningPathExportStatus.Invalid);
                CheckSelectedSize();
            }
            foreach (var (key, json) in ReadRows(connection, transaction, "learning.flashcard.v1:", token))
            {
                var card = WorkspaceValuesStore.RestoreFlashcard(key, json);
                if (!lessonIds.Contains(card.LessonId)) continue;
                flashcards.Add(card);
                CheckSelectedSize();
            }
            var scannedAttempts = 0;
            foreach (var (_, _, attempt) in WorkspaceLearningExerciseAttemptStore.ReadAttemptRows(connection, transaction,
                token, limit: MaximumScannedRowsPerKind + 1))
            {
                if (++scannedAttempts > MaximumScannedRowsPerKind) throw new ScanLimitException();
                if (!lessonIds.Contains(attempt.LessonId) && !exerciseIds.Contains(attempt.ExerciseId)) continue;
                attempts.Add(attempt);
                CheckSelectedSize();
            }
            AddReferences(LearningSourceOwnerKind.Path, null, path.Id);
            foreach (var lesson in lessons) AddReferences(LearningSourceOwnerKind.Lesson, lesson.Id, lesson.Id);
            foreach (var exercise in exercises) AddReferences(LearningSourceOwnerKind.Exercise, exercise.LessonId, exercise.Id);
            foreach (var card in flashcards) AddReferences(LearningSourceOwnerKind.Flashcard, card.LessonId, card.Id);
            var result = WorkspaceLearningPathExport.Create(id, selectedPath,
                new(id.Value, path, lessons, exercises, flashcards, attempts, references));
            token.ThrowIfCancellationRequested();
            return result;

            void AddReferences(LearningSourceOwnerKind kind, string? lesson, string item)
            {
                if (!LearningSourceOwner.TryCreate(kind, path.Id, lesson, item, out var owner))
                    throw InvalidRow();
                var result = sources.Read(connection, transaction, owner!, token);
                if (result.Status != LearningSourceReferenceStatus.Completed || result.Snapshot is null)
                    throw InvalidRow();
                references.Add(result.Snapshot);
                CheckSelectedSize();
            }

            void CheckSelectedSize()
            {
                if (1L + lessons.Count + exercises.Count + flashcards.Count + attempts.Count + references.Count >
                    WorkspaceLearningPathExport.MaximumRecords) throw new ScanLimitException();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Result(LearningPathExportStatus.Cancelled); }
        catch (ScanLimitException) { return Result(LearningPathExportStatus.TooLarge); }
        catch (Exception ex) when (ex is WorkspacePersistenceException or SqliteException or JsonException or InvalidOperationException or ArgumentException or IOException)
        {
            return Result(LearningPathExportStatus.Unavailable);
        }
    }, CancellationToken.None);

    private static WorkspaceLearningPath? ReadPath(SqliteConnection connection, SqliteTransaction transaction, string pathId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT CASE WHEN typeof(path_id)='text' THEN path_id ELSE NULL END,
                   CASE WHEN typeof(name)='text' AND length(CAST(name AS BLOB)) <= $max THEN name ELSE NULL END,
                   CASE WHEN typeof(created_utc_ticks)='integer' THEN created_utc_ticks ELSE NULL END
            FROM learning_paths WHERE path_id=$id OR
                (typeof(path_id)='blob' AND (path_id=CAST($id AS BLOB) OR path_id=$asciiId));
            """;
        command.Parameters.AddWithValue("$id", pathId);
        command.Parameters.AddWithValue("$asciiId", Encoding.ASCII.GetBytes(pathId));
        command.Parameters.AddWithValue("$max", 1024);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var path = WorkspaceValuesStore.ReadLearningPath(reader);
        if (path.Id != pathId || reader.Read()) throw InvalidRow();
        return path;
    }

    private static IEnumerable<(string Key, string Json)> ReadRows(SqliteConnection connection,
        SqliteTransaction transaction, string prefix, CancellationToken token)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT CASE WHEN typeof(key)='text' AND length(CAST(key AS BLOB))=length(CAST($prefix || $idWidth AS BLOB)) THEN key ELSE NULL END,
                   CASE WHEN typeof(value)='text' AND length(CAST(value AS BLOB))<=$max THEN value ELSE NULL END
            FROM workspace_values
            WHERE substr(CAST(key AS BLOB),1,length(CAST($prefix AS BLOB)))=CAST($prefix AS BLOB)
                OR (typeof(key)='blob' AND substr(key,1,length($asciiPrefix))=$asciiPrefix)
            ORDER BY key COLLATE BINARY LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$prefix", prefix);
        command.Parameters.AddWithValue("$asciiPrefix", Encoding.ASCII.GetBytes(prefix));
        command.Parameters.AddWithValue("$idWidth", new string('0', 32));
        command.Parameters.AddWithValue("$max", MaximumRowBytes);
        command.Parameters.AddWithValue("$limit", MaximumScannedRowsPerKind + 1);
        using var reader = command.ExecuteReader();
        var scanned = 0;
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (++scanned > MaximumScannedRowsPerKind) throw new ScanLimitException();
            if (reader.IsDBNull(0) || reader.IsDBNull(1)) throw InvalidRow();
            yield return (reader.GetString(0), reader.GetString(1));
        }
    }

    private static WorkspaceDatabaseException InvalidRow() => new("Der ausgewählte Lernpfad konnte nicht vollständig gelesen werden.");
    private static LearningPathExportPayload Result(LearningPathExportStatus status) => new(status);
    private sealed class ScanLimitException : Exception;
}
