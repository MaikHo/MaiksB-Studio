using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Data for one selected path read by a workspace-bound adapter in one consistent snapshot.</summary>
/// <remarks>The adapter must prove workspace ownership and complete enumeration independently. This is not a grant.</remarks>
public sealed record LearningPathExportSnapshot(
    string WorkspaceId,
    WorkspaceLearningPath Path,
    IReadOnlyList<WorkspaceLearningLesson> Lessons,
    IReadOnlyList<WorkspaceLearningExercise> Exercises,
    IReadOnlyList<WorkspaceLearningFlashcard> Flashcards,
    IReadOnlyList<WorkspaceLearningExerciseAttempt> Attempts,
    IReadOnlyList<WorkspaceLearningSourceReferences> SourceReferences);

/// <summary>Validation and serialization outcome, without partial payloads.</summary>
public enum LearningPathExportStatus
{
    /// <summary>A complete versioned JSON payload was produced.</summary>
    Ready,
    /// <summary>The selection and workspace do not match.</summary>
    SelectionMismatch,
    /// <summary>Data is structurally inconsistent or cannot be represented losslessly.</summary>
    Invalid,
    /// <summary>The explicit export size or record limit would be exceeded.</summary>
    TooLarge,
    /// <summary>The selected path was not found in the bound store.</summary>
    NotFound,
    /// <summary>The caller cancelled before a complete payload was returned.</summary>
    Cancelled,
    /// <summary>The store could not supply a consistent snapshot.</summary>
    Unavailable
}

/// <summary>A result for the payload only; no file was created.</summary>
public sealed record LearningPathExportPayload(LearningPathExportStatus Status, string? Json = null);

/// <summary>Reads one complete selected path from a bound workspace; never publishes a file.</summary>
public interface IWorkspaceLearningPathExportStore
{
    /// <summary>Identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }
    /// <summary>Returns a complete JSON projection or a typed failure.</summary>
    Task<LearningPathExportPayload> PrepareAsync(string selectedPathId, CancellationToken cancellationToken = default);
}

/// <summary>Validates a complete selected learning path before projecting its data as portable JSON.</summary>
public static class WorkspaceLearningPathExport
{
    /// <summary>Total number of records, including citation containers, allowed in one export.</summary>
    public const int MaximumRecords = 2000;
    /// <summary>Maximum UTF-8 bytes for the serialized complete payload.</summary>
    public const int MaximumBytes = 4 * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <summary>Checks the supplied active workspace against the capability before reading.</summary>
    public static Task<LearningPathExportPayload> PrepareAsync(WorkspaceId workspace, IWorkspaceLearningPathExportStore store,
        string selectedPathId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!WorkspaceId.TryParse(workspace.Value, out _) || workspace.Value != store.WorkspaceId ||
            !WorkspaceId.TryParse(selectedPathId, out _))
            return Task.FromResult(new LearningPathExportPayload(LearningPathExportStatus.SelectionMismatch));
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(new LearningPathExportPayload(LearningPathExportStatus.Cancelled));
        return store.PrepareAsync(selectedPathId, cancellationToken);
    }

    /// <summary>Checks parent chains and workspace binding, then serializes without resolving any source.</summary>
    public static LearningPathExportPayload Create(WorkspaceId workspace, string selectedPathId,
        LearningPathExportSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!WorkspaceId.TryParse(workspace.Value, out _) || workspace.Value != snapshot.WorkspaceId ||
            snapshot.Path is null || selectedPathId != snapshot.Path.Id)
            return new(LearningPathExportStatus.SelectionMismatch);
        if (snapshot.Lessons is null || snapshot.Exercises is null || snapshot.Flashcards is null ||
            snapshot.Attempts is null || snapshot.SourceReferences is null)
            return new(LearningPathExportStatus.Invalid);
        if (1L + snapshot.Lessons.Count + snapshot.Exercises.Count + snapshot.Flashcards.Count +
            snapshot.Attempts.Count + snapshot.SourceReferences.Count > MaximumRecords)
            return new(LearningPathExportStatus.TooLarge);

        var owners = new Dictionary<string, LearningSourceOwner>(StringComparer.Ordinal);
        var allIds = new HashSet<string>(StringComparer.Ordinal);
        var lessonIds = new HashSet<string>(StringComparer.Ordinal);
        var exerciseParents = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenReferences = new HashSet<string>(StringComparer.Ordinal);

        bool AddOwner(LearningSourceOwnerKind kind, string? lesson, string item) =>
            allIds.Add(item) && LearningSourceOwner.TryCreate(kind, selectedPathId, lesson, item, out var owner) &&
            owners.TryAdd(item, owner!);

        if (!AddOwner(LearningSourceOwnerKind.Path, null, selectedPathId) || !IsLossless(snapshot.Path.Name))
            return new(LearningPathExportStatus.Invalid);
        foreach (var lesson in snapshot.Lessons)
        {
            if (lesson is null || lesson.PathId != selectedPathId ||
                !AddOwner(LearningSourceOwnerKind.Lesson, lesson.Id, lesson.Id) ||
                !IsLossless(lesson.Title) || !IsLossless(lesson.Text))
                return new(LearningPathExportStatus.Invalid);
            lessonIds.Add(lesson.Id);
        }
        foreach (var exercise in snapshot.Exercises)
        {
            if (exercise is null || !lessonIds.Contains(exercise.LessonId) ||
                !AddOwner(LearningSourceOwnerKind.Exercise, exercise.LessonId, exercise.Id) ||
                !IsLossless(exercise.Prompt) || !IsLossless(exercise.SolutionHint))
                return new(LearningPathExportStatus.Invalid);
            exerciseParents.Add(exercise.Id, exercise.LessonId);
        }
        foreach (var card in snapshot.Flashcards)
            if (card is null || !lessonIds.Contains(card.LessonId) ||
                !AddOwner(LearningSourceOwnerKind.Flashcard, card.LessonId, card.Id) ||
                !IsLossless(card.Front) || !IsLossless(card.Back))
                return new(LearningPathExportStatus.Invalid);
        foreach (var attempt in snapshot.Attempts)
            if (attempt is null || attempt.WorkspaceId != workspace.Value || !allIds.Add(attempt.Id) ||
                !exerciseParents.TryGetValue(attempt.ExerciseId, out var parent) || parent != attempt.LessonId)
                return new(LearningPathExportStatus.Invalid);
        foreach (var references in snapshot.SourceReferences)
            if (references is null || references.WorkspaceId != workspace.Value ||
                !seenReferences.Add(references.Owner.ItemId) ||
                !owners.TryGetValue(references.Owner.ItemId, out var expected) || expected != references.Owner)
                return new(LearningPathExportStatus.Invalid);
        // Every item must supply its reference snapshot, including an explicit empty one.
        if (seenReferences.Count != owners.Count)
            return new(LearningPathExportStatus.Invalid);

        var document = new
        {
            format = "maiksb.learning-path", formatVersion = 1,
            workspaceId = workspace.Value,
            path = snapshot.Path,
            lessons = snapshot.Lessons.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id, StringComparer.Ordinal),
            exercises = snapshot.Exercises.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id, StringComparer.Ordinal),
            flashcards = snapshot.Flashcards.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id, StringComparer.Ordinal),
            attempts = snapshot.Attempts.OrderBy(x => x.AttemptedAtUtc).ThenBy(x => x.Id, StringComparer.Ordinal),
            sourceReferences = snapshot.SourceReferences.OrderBy(x => x.Owner.ItemId, StringComparer.Ordinal)
                .Select(x => new { x.Owner, x.References })
        };
        var json = JsonSerializer.Serialize(document, JsonOptions);
        return StrictUtf8.GetByteCount(json) <= MaximumBytes
            ? new(LearningPathExportStatus.Ready, json)
            : new(LearningPathExportStatus.TooLarge);
    }

    private static bool IsLossless(string? text)
    {
        if (text is null) return true;
        try { _ = StrictUtf8.GetByteCount(text); return true; }
        catch (EncoderFallbackException) { return false; }
    }
}
