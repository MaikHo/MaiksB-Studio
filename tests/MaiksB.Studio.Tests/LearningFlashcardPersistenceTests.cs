using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningFlashcardPersistenceTests
{
    [Fact]
    [Trait("Suite", "Core")]
    public void CoreValidatesBothRequiredSidesBoundsIdentityAndStrictUtf16()
    {
        var lessonId = Guid.NewGuid().ToString("N");
        var card = WorkspaceLearningFlashcard.Create(lessonId, "  Frage 😀  ", "  Antwort �  ");
        Assert.Equal("Frage 😀", card.Front);
        Assert.Equal("Antwort �", card.Back);
        Assert.Equal(lessonId, card.LessonId);
        Assert.Matches("^[0-9a-f]{32}$", card.Id);
        Assert.Throws<ArgumentException>(() => WorkspaceLearningFlashcard.Create("bad", "Front", "Back"));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningFlashcard.Create(lessonId, " ", "Back"));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningFlashcard.Create(lessonId, "Front", "\t"));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningFlashcard.Create(lessonId,
            new string('x', WorkspaceLearningFlashcard.MaximumSideLength + 1), "Back"));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningFlashcard.Create(lessonId, "Front",
            string.Concat("bad", '\uD800')));
        Assert.False(WorkspaceLearningFlashcard.TryCreateStored(card.Id, lessonId,
            string.Concat("bad", '\uDC00'), "Back", card.CreatedAtUtc.UtcTicks, out _));
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task FlashcardsStayWorkspaceBoundAreLessonScopedOrderedAndRoundTripAfterReopen()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var otherWorkspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var otherStore = await WorkspaceStore.OpenAsync(root, otherWorkspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            await otherStore.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var otherLesson = WorkspaceLearningLesson.Create(path.Id, "Other lesson");
            await store.CreateLessonAsync(lesson);
            await store.CreateLessonAsync(otherLesson);
            var cards = (IWorkspaceLearningFlashcardStore)store;
            var otherCards = (IWorkspaceLearningFlashcardStore)otherStore;
            var operations = new LearningFlashcardOperations();

            var invalid = string.Concat("invalid", '\uD800');
            var beforeInvalid = await cards.ListFlashcardsAsync(lesson.Id);
            Assert.Equal(LearningFlashcardOperationStatus.InvalidFlashcard,
                (await operations.CreateAsync(workspace, cards, lesson.Id, invalid, "Valid back")).Status);
            Assert.Equal(LearningFlashcardOperationStatus.InvalidFlashcard,
                (await operations.CreateAsync(workspace, cards, lesson.Id, "Valid front", invalid)).Status);
            Assert.Equal(beforeInvalid, await cards.ListFlashcardsAsync(lesson.Id));

            Assert.Equal(LearningFlashcardOperationStatus.WorkspaceMismatch,
                (await operations.CreateAsync(otherWorkspace, cards, lesson.Id, "Front", "Back")).Status);
            Assert.Equal(LearningFlashcardOperationStatus.WorkspaceMismatch,
                (await operations.ListAsync(otherWorkspace, cards, lesson.Id)).Status);
            var missingId = Guid.NewGuid().ToString("N");
            Assert.Equal(LearningFlashcardOperationStatus.LessonNotFound,
                (await operations.CreateAsync(workspace, cards, missingId, "Front", "Back")).Status);
            Assert.Equal(LearningFlashcardOperationStatus.LessonNotFound,
                (await operations.ListAsync(workspace, cards, missingId)).Status);

            var first = Assert.IsType<WorkspaceLearningFlashcard>((await operations.CreateAsync(workspace, cards,
                lesson.Id, " Frage 😀 ", " Antwort 🧠 ")).Flashcard);
            var second = Assert.IsType<WorkspaceLearningFlashcard>((await operations.CreateAsync(workspace, cards,
                lesson.Id, "  Was bleibt exakt?  ", "Literal replacement glyph �")).Flashcard);
            var anotherLessonCard = Assert.IsType<WorkspaceLearningFlashcard>((await operations.CreateAsync(workspace,
                cards, otherLesson.Id, "Isolated", "Card")).Flashcard);
            Assert.NotEqual(first.Id, second.Id);
            Assert.Equal(new[] { "Frage 😀", "Antwort 🧠" }, new[] { first.Front, first.Back });
            Assert.Equal(LearningFlashcardOperationStatus.Completed,
                (await operations.ListAsync(workspace, cards, otherLesson.Id)).Status);
            Assert.Equal(new[] { anotherLessonCard }, (await cards.ListFlashcardsAsync(otherLesson.Id)).ToArray());

            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            var reopenedCards = (IWorkspaceLearningFlashcardStore)reopened;
            Assert.Equal(new[] { first, second }, (await reopenedCards.ListFlashcardsAsync(lesson.Id)).ToArray());
            Assert.Equal(first, (await reopenedCards.ListFlashcardsAsync(lesson.Id)).First());
            Assert.Equal(LearningFlashcardOperationStatus.LessonNotFound,
                (await operations.ListAsync(otherWorkspace, otherCards, lesson.Id)).Status);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ListingRejectsCorruptSavedCardWithoutRewritingIt()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await store.CreateLessonAsync(lesson);
            var cards = (IWorkspaceLearningFlashcardStore)store;
            var card = WorkspaceLearningFlashcard.Create(lesson.Id, "Front", "Back");
            await cards.CreateFlashcardAsync(card);
            var damaged = System.Text.Json.JsonSerializer.Serialize(new
            {
                Id = card.Id,
                LessonId = card.LessonId,
                Front = "   ",
                Back = card.Back,
                CreatedAtUtcTicks = card.CreatedAtUtc.UtcTicks
            });
            using (var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath, SqliteOpenMode.ReadWrite))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                command.Parameters.AddWithValue("$value", damaged);
                command.Parameters.AddWithValue("$key", "learning.flashcard.v1:" + card.Id);
                Assert.Equal(1, command.ExecuteNonQuery());
            }
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => cards.ListFlashcardsAsync(lesson.Id));
            using var readOnly = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath, SqliteOpenMode.ReadOnly);
            using var read = readOnly.CreateCommand();
            read.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
            read.Parameters.AddWithValue("$key", "learning.flashcard.v1:" + card.Id);
            Assert.Equal(damaged, read.ExecuteScalar());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task LessonCardLimitIsEnforcedBeforeTheAdditionalCardCanBeStored()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await store.CreateLessonAsync(lesson);
            var cards = (IWorkspaceLearningFlashcardStore)store;
            var operations = new LearningFlashcardOperations();
            for (var index = 0; index < WorkspaceLearningFlashcard.MaximumPerLesson; index++)
            {
                var result = await operations.CreateAsync(workspace, cards, lesson.Id, $"Front {index}", $"Back {index}");
                Assert.Equal(LearningFlashcardOperationStatus.Completed, result.Status);
            }
            var rejected = await operations.CreateAsync(workspace, cards, lesson.Id, "Overflow", "Not persisted");
            Assert.Equal(LearningFlashcardOperationStatus.LessonLimitReached, rejected.Status);
            Assert.Null(rejected.Flashcard);
            var listed = await operations.ListAsync(workspace, cards, lesson.Id);
            Assert.Equal(WorkspaceLearningFlashcard.MaximumPerLesson, listed.Flashcards.Count);
            Assert.DoesNotContain(listed.Flashcards, card => card.Front == "Overflow");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-flashcards-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
