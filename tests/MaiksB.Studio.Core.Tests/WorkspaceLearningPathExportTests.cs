using System.Text.Json;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class WorkspaceLearningPathExportTests
{
    [Fact]
    public void CompletePathIncludesProgressAttemptsAndLiteralReferences()
    {
        var (workspace, snapshot) = Sample();
        var result = WorkspaceLearningPathExport.Create(workspace, snapshot.Path.Id, snapshot);
        Assert.Equal(LearningPathExportStatus.Ready, result.Status);
        using var document = JsonDocument.Parse(result.Json!);
        var root = document.RootElement;
        Assert.Equal("maiksb.learning-path", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("formatVersion").GetInt32());
        Assert.Equal(workspace.Value, root.GetProperty("workspaceId").GetString());
        Assert.True(root.GetProperty("lessons")[0].GetProperty("isCompleted").GetBoolean());
        Assert.Equal("correct", root.GetProperty("attempts")[0].GetProperty("outcome").GetString());
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("attempts")[0].GetProperty("nextReviewAtUtc").ValueKind);
        Assert.Equal("Antwort 📕", root.GetProperty("flashcards")[0].GetProperty("back").GetString());
        Assert.Equal(4, root.GetProperty("sourceReferences").GetArrayLength());
        var path = root.GetProperty("sourceReferences").EnumerateArray().Single(x => x.GetProperty("owner").GetProperty("kind").GetString() == "path");
        Assert.Equal("https://example.invalid/quelle", path.GetProperty("references")[0].GetString());
        Assert.Equal("Buch S. 12", path.GetProperty("references")[1].GetString());
        Assert.False(root.TryGetProperty("grants", out _));
        Assert.Equal(result.Json, WorkspaceLearningPathExport.Create(workspace, snapshot.Path.Id,
            snapshot with { SourceReferences = snapshot.SourceReferences.Reverse().ToArray() }).Json);
    }

    [Fact]
    public void WrongSelectionAndForeignWorkspaceHaveNoPayload()
    {
        var (workspace, snapshot) = Sample();
        Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.SelectionMismatch),
            WorkspaceLearningPathExport.Create(WorkspaceId.Create(), snapshot.Path.Id, snapshot));
        Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.SelectionMismatch),
            WorkspaceLearningPathExport.Create(workspace, WorkspaceLearningPath.Create("Other").Id, snapshot));
    }

    [Fact]
    public void CrossPathOrMissingAndDuplicateChildrenAreRejected()
    {
        var (workspace, s) = Sample();
        var foreign = WorkspaceLearningLesson.Create(WorkspaceLearningPath.Create("Other").Id, "Foreign");
        CheckInvalid(s with { Lessons = [s.Lessons[0], foreign] });
        CheckInvalid(s with { Lessons = [] });
        CheckInvalid(s with { Exercises = [s.Exercises[0], s.Exercises[0]] });
        CheckInvalid(s with { Attempts = [WorkspaceLearningExerciseAttempt.Create(WorkspaceId.Create(), s.Exercises[0],
            LearningExerciseAttemptOutcome.Incorrect, DateTimeOffset.UtcNow)] });
        void CheckInvalid(LearningPathExportSnapshot value) => Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.Invalid),
            WorkspaceLearningPathExport.Create(workspace, s.Path.Id, value));
    }

    [Fact]
    public void MissingDuplicateForeignAndWrongKindReferencesAreRejected()
    {
        var (workspace, s) = Sample();
        var path = s.Path;
        CheckInvalid(s with { SourceReferences = s.SourceReferences.Skip(1).ToArray() });
        CheckInvalid(s with { SourceReferences = [.. s.SourceReferences, s.SourceReferences[0]] });
        CheckInvalid(s with { SourceReferences = [.. s.SourceReferences.Skip(1), Ref(WorkspaceId.Create(), LearningSourceOwnerKind.Path, path.Id, null, path.Id)] });
        CheckInvalid(s with { SourceReferences = [.. s.SourceReferences.Skip(2), s.SourceReferences[0],
            Ref(workspace, LearningSourceOwnerKind.Flashcard, path.Id, s.Lessons[0].Id, s.Lessons[0].Id)] });
        void CheckInvalid(LearningPathExportSnapshot value) => Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.Invalid),
            WorkspaceLearningPathExport.Create(workspace, path.Id, value));
    }

    [Fact]
    public void RecordLimitAndInvalidUnicodeAreRejectedWithoutPartialJson()
    {
        var (workspace, s) = Sample();
        var huge = s with { Lessons = Enumerable.Repeat(s.Lessons[0], WorkspaceLearningPathExport.MaximumRecords).ToArray() };
        Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.TooLarge), WorkspaceLearningPathExport.Create(workspace, s.Path.Id, huge));
        var bad = s with { Path = s.Path.Rename("invalid\ud800") };
        Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.Invalid), WorkspaceLearningPathExport.Create(workspace, s.Path.Id, bad));
    }

    [Fact]
    public void SerializedByteLimitPreventsLargeCompleteSnapshotFromBeingTruncated()
    {
        var workspace = WorkspaceId.Create();
        var path = WorkspaceLearningPath.Create("Large path");
        var lessons = Enumerable.Range(0, 200).Select(i => WorkspaceLearningLesson.Create(path.Id, $"Lesson {i}", new string('日', 4000))).ToArray();
        var refs = lessons.Select(l => Ref(workspace, LearningSourceOwnerKind.Lesson, path.Id, l.Id, l.Id, new string('日', 1024))).Prepend(Ref(workspace, LearningSourceOwnerKind.Path, path.Id, null, path.Id)).ToArray();
        var snapshot = new LearningPathExportSnapshot(workspace.Value, path, lessons, [], [], [], refs);
        Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.TooLarge), WorkspaceLearningPathExport.Create(workspace, path.Id, snapshot));
    }

    [Fact]
    public async Task FileExportUseCaseDelegatesOnlyValidReadySelection()
    {
        var (workspace, snapshot) = Sample();
        var capability = new FileExportProbe(workspace.Value);
        var prepared = WorkspaceLearningPathExport.Create(workspace, snapshot.Path.Id, snapshot);
        Assert.Equal(LearningPathFileExportStatus.SelectionMismatch,
            await WorkspaceLearningPathFileExport.ExecuteAsync(WorkspaceId.Create(), capability, snapshot.Path.Id, prepared, "target.json"));
        Assert.Equal(LearningPathFileExportStatus.SelectionMismatch,
            await WorkspaceLearningPathFileExport.ExecuteAsync(workspace, capability, "not-an-id", prepared, "target.json"));
        Assert.Equal(LearningPathFileExportStatus.Cancelled,
            await WorkspaceLearningPathFileExport.ExecuteAsync(workspace, capability, snapshot.Path.Id, prepared, "target.json", new CancellationToken(true)));
        Assert.Equal(LearningPathFileExportStatus.Failed,
            await WorkspaceLearningPathFileExport.ExecuteAsync(workspace, capability, snapshot.Path.Id, new(LearningPathExportStatus.Invalid), "target.json"));
        Assert.Equal(0, capability.Calls);
        Assert.Equal(LearningPathFileExportStatus.Exported,
            await WorkspaceLearningPathFileExport.ExecuteAsync(workspace, capability, snapshot.Path.Id, prepared, "target.json"));
        Assert.Equal(1, capability.Calls);
        Assert.Equal((snapshot.Path.Id, prepared.Json, "target.json"), capability.Received);
    }

    private sealed class FileExportProbe(string workspaceId) : IWorkspaceLearningPathFileExportStore
    {
        public string WorkspaceId => workspaceId;
        public int Calls { get; private set; }
        public (string Id, string? Json, string Target) Received { get; private set; }
        public Task<LearningPathExportPayload> PrepareAsync(string selectedPathId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The publication use case must not prepare a new payload itself.");
        public Task<LearningPathFileExportStatus> ExportFileAsync(string selectedPathId, string expectedJson,
            string destinationPath, CancellationToken cancellationToken = default)
        {
            Calls++;
            Received = (selectedPathId, expectedJson, destinationPath);
            return Task.FromResult(LearningPathFileExportStatus.Exported);
        }
    }

    private static (WorkspaceId, LearningPathExportSnapshot) Sample()
    {
        var workspace = WorkspaceId.Create();
        var path = WorkspaceLearningPath.Create("Wissen");
        var lesson = WorkspaceLearningLesson.Create(path.Id, "Lektion", "Text").WithCompletion(true);
        var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Frage", "Tipp");
        var card = WorkspaceLearningFlashcard.Create(lesson.Id, "Frage", "Antwort 📕");
        var time = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);
        var attempt = WorkspaceLearningExerciseAttempt.Create(workspace, exercise, LearningExerciseAttemptOutcome.Correct, time, time.AddDays(1));
        return (workspace, new(workspace.Value, path, [lesson], [exercise], [card], [attempt], [
            Ref(workspace, LearningSourceOwnerKind.Path, path.Id, null, path.Id, "https://example.invalid/quelle", "Buch S. 12"),
            Ref(workspace, LearningSourceOwnerKind.Lesson, path.Id, lesson.Id, lesson.Id),
            Ref(workspace, LearningSourceOwnerKind.Exercise, path.Id, lesson.Id, exercise.Id),
            Ref(workspace, LearningSourceOwnerKind.Flashcard, path.Id, lesson.Id, card.Id)]));
    }

    private static WorkspaceLearningSourceReferences Ref(WorkspaceId workspace, LearningSourceOwnerKind kind, string path,
        string? lesson, string item, params string[] references)
    {
        Assert.True(LearningSourceOwner.TryCreate(kind, path, lesson, item, out var owner));
        Assert.True(WorkspaceLearningSourceReferences.TryCreate(workspace.Value, owner, references, out var result));
        return result!;
    }
}
