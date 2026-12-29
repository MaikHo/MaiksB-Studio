using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningFlashcardPersistenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DirectStoreEditEnforcesTextBoundsAndPreservesNestedUnknownJson()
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
            var baseline = LearningFlashcardEditBaseline.Capture(workspace, card);
            var json = System.Text.Encoding.UTF8.GetString(ReadCardBytes(store.WorkspaceFilePath, card.Id));
            var extendedJson = json.Replace("\"CreatedAtUtcTicks\":", "\"Future\":{\"nested\":[1,{\"text\":\"kept\"}]},\"CreatedAtUtcTicks\":", StringComparison.Ordinal);
            SetCardJson(store.WorkspaceFilePath, card.Id, extendedJson);

            var result = await cards.UpdateFlashcardAsync(baseline, "Edited 😀", "Response 🧠");
            Assert.Equal(LearningFlashcardOperationStatus.Completed, result.Status);
            var updatedJson = System.Text.Encoding.UTF8.GetString(ReadCardBytes(store.WorkspaceFilePath, card.Id));
            using var document = System.Text.Json.JsonDocument.Parse(updatedJson);
            Assert.Equal("kept", document.RootElement.GetProperty("Future").GetProperty("nested")[1].GetProperty("text").GetString());

            var saved = (await cards.ListFlashcardsAsync(lesson.Id)).Single(item => item.Id == card.Id);
            var current = LearningFlashcardEditBaseline.Capture(workspace, saved);
            foreach (var (front, back) in new[]
            {
                (" ", "Valid"), ("Valid", "\t"),
                (new string('x', WorkspaceLearningFlashcard.MaximumSideLength + 1), "Valid"),
                (string.Concat("x", '\uD800'), "Valid")
            })
            {
                var before = ReadCardBytes(store.WorkspaceFilePath, card.Id);
                var rejected = await cards.UpdateFlashcardAsync(current, front, back);
                Assert.Equal(LearningFlashcardOperationStatus.InvalidFlashcard, rejected.Status);
                Assert.Equal(before, ReadCardBytes(store.WorkspaceFilePath, card.Id));
            }
            var maxLength = await cards.UpdateFlashcardAsync(current, new string('z', WorkspaceLearningFlashcard.MaximumSideLength), "Valid 🧾");
            Assert.Equal(LearningFlashcardOperationStatus.Completed, maxLength.Status);
            Assert.Equal(WorkspaceLearningFlashcard.MaximumSideLength, maxLength.Flashcard!.Front.Length);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ConcurrentEditsFromOneSnapshotCommitOnceAndLeaveRejectedWriteUntouched()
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
            var card = WorkspaceLearningFlashcard.Create(lesson.Id, "Before", "Original");
            await cards.CreateFlashcardAsync(card);
            var baseline = LearningFlashcardEditBaseline.Capture(workspace, card);
            var contenders = await Task.WhenAll(
                cards.UpdateFlashcardAsync(baseline, "Winner A", "A"),
                cards.UpdateFlashcardAsync(baseline, "Winner B", "B"));
            var completed = Assert.Single(contenders, result => result.Status == LearningFlashcardOperationStatus.Completed);
            Assert.Single(contenders, result => result.Status == LearningFlashcardOperationStatus.Stale);
            var completedCard = Assert.IsType<WorkspaceLearningFlashcard>(completed.Flashcard);
            var saved = (await cards.ListFlashcardsAsync(lesson.Id)).Single();
            Assert.Equal(completedCard.Id, saved.Id);
            Assert.Equal(completedCard.LessonId, saved.LessonId);
            Assert.Equal(completedCard.Front, saved.Front);
            Assert.Equal(completedCard.Back, saved.Back);
            var bytesAfterWinner = ReadCardBytes(store.WorkspaceFilePath, card.Id);
            var stale = await cards.UpdateFlashcardAsync(baseline, "Late writer", "Must not persist");
            Assert.Equal(LearningFlashcardOperationStatus.Stale, stale.Status);
            Assert.Equal(bytesAfterWinner, ReadCardBytes(store.WorkspaceFilePath, card.Id));
            DeleteLessonValue(store.WorkspaceFilePath, lesson.Id);
            var latest = LearningFlashcardEditBaseline.Capture(workspace, saved);
            var missingParent = await cards.UpdateFlashcardAsync(latest, "No parent", "Must not persist");
            Assert.Equal(LearningFlashcardOperationStatus.LessonNotFound, missingParent.Status);
            Assert.Equal(bytesAfterWinner, ReadCardBytes(store.WorkspaceFilePath, card.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task EditUpdatesOnlySelectedCardPreservesMetadataAndRejectsStaleOrInvalidRequests()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var otherLesson = WorkspaceLearningLesson.Create(path.Id, "Other");
            await store.CreateLessonAsync(lesson);
            await store.CreateLessonAsync(otherLesson);
            var cards = (IWorkspaceLearningFlashcardStore)store;
            var operations = new LearningFlashcardOperations();
            var target = WorkspaceLearningFlashcard.Create(lesson.Id, "Same", "Same");
            var duplicate = WorkspaceLearningFlashcard.Create(lesson.Id, "Same", "Same");
            var neighbor = WorkspaceLearningFlashcard.Create(otherLesson.Id, "Neighbor", "Untouched");
            await cards.CreateFlashcardAsync(target);
            await cards.CreateFlashcardAsync(duplicate);
            await cards.CreateFlashcardAsync(neighbor);
            var baseline = LearningFlashcardEditBaseline.Capture(workspace, target);
            var rawBefore = System.Text.Encoding.UTF8.GetString(ReadCardBytes(store.WorkspaceFilePath, target.Id));
            var edited = await operations.UpdateAsync(workspace, cards, baseline, "  Front 😀  ", "  Back 🧠  ");
            Assert.Equal(LearningFlashcardOperationStatus.Completed, edited.Status);
            Assert.Equal(target.Id, edited.Flashcard!.Id);
            Assert.Equal(target.LessonId, edited.Flashcard.LessonId);
            Assert.Equal(target.CreatedAtUtc, edited.Flashcard.CreatedAtUtc);
            Assert.Equal("Front 😀", edited.Flashcard.Front);
            Assert.Equal("Back 🧠", edited.Flashcard.Back);
            var rawAfter = System.Text.Encoding.UTF8.GetString(ReadCardBytes(store.WorkspaceFilePath, target.Id));
            using (var beforeDocument = System.Text.Json.JsonDocument.Parse(rawBefore))
            using (var afterDocument = System.Text.Json.JsonDocument.Parse(rawAfter))
            {
                var beforeProperties = beforeDocument.RootElement.EnumerateObject().ToDictionary(item => item.Name, item => item.Value.GetRawText());
                var afterProperties = afterDocument.RootElement.EnumerateObject().ToDictionary(item => item.Name, item => item.Value.GetRawText());
                Assert.Equal(beforeProperties.Keys.Order(), afterProperties.Keys.Order());
                foreach (var property in beforeProperties.Keys.Where(name => name is not "Front" and not "Back"))
                    Assert.Equal(beforeProperties[property], afterProperties[property]);
                Assert.Equal("Front 😀", System.Text.Json.JsonSerializer.Deserialize<string>(afterProperties["Front"]));
                Assert.Equal("Back 🧠", System.Text.Json.JsonSerializer.Deserialize<string>(afterProperties["Back"]));
            }
            Assert.Equal(duplicate, (await cards.ListFlashcardsAsync(lesson.Id)).Single(card => card.Id == duplicate.Id));
            Assert.Equal(neighbor, (await cards.ListFlashcardsAsync(otherLesson.Id)).Single());
            Assert.Equal(LearningFlashcardOperationStatus.Stale,
                (await operations.UpdateAsync(workspace, cards, baseline, "Stale", "Rejected")).Status);
            Assert.Equal(LearningFlashcardOperationStatus.InvalidFlashcard,
                (await operations.UpdateAsync(workspace, cards, LearningFlashcardEditBaseline.Capture(workspace, edited.Flashcard!),
                    string.Concat("x", '\uD800'), "Rejected")).Status);
            Assert.Equal(LearningFlashcardOperationStatus.WorkspaceMismatch,
                (await operations.UpdateAsync(WorkspaceId.Create(), cards, baseline, "Rejected", "Rejected")).Status);
            Assert.Equal(LearningFlashcardOperationStatus.LessonMismatch,
                (await operations.UpdateAsync(workspace, cards, baseline with { LessonId = otherLesson.Id }, "Rejected", "Rejected")).Status);
            Assert.Equal(LearningFlashcardOperationStatus.NotFound,
                (await operations.UpdateAsync(workspace, cards, baseline with { FlashcardId = Guid.NewGuid().ToString("N") }, "Rejected", "Rejected")).Status);
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.UpdateAsync(workspace, cards,
                LearningFlashcardEditBaseline.Capture(workspace, edited.Flashcard!), "Cancelled", "Cancelled", cancelled.Token));
            var reopened = (IWorkspaceLearningFlashcardStore)await WorkspaceStore.OpenAsync(root, workspace);
            Assert.Equal(edited.Flashcard, (await reopened.ListFlashcardsAsync(lesson.Id)).Single(card => card.Id == target.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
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
            Assert.Equal(LearningFlashcardOperationStatus.InvalidFlashcard,
                (await operations.ListAsync(workspace, cards, "bad")).Status);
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
            // The wall clock and generated IDs do not guarantee invocation order.
            var expected = new[] { first, second }.OrderBy(card => card.CreatedAtUtc.UtcTicks)
                .ThenBy(card => card.Id, StringComparer.Ordinal).ToArray();
            Assert.Equal(expected, (await reopenedCards.ListFlashcardsAsync(lesson.Id)).ToArray());
            Assert.Equal(expected[0], (await reopenedCards.ListFlashcardsAsync(lesson.Id)).First());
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
    public async Task FlashcardListingUsesCreationTicksBeforeOrdinalIdAfterReopen()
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
            var olderTicks = new DateTimeOffset(2026, 12, 10, 12, 30, 0, TimeSpan.Zero).UtcTicks;
            const string earlierLowId = "00000000000000000000000000000002";
            const string earlierHighId = "fffffffffffffffffffffffffffffff1";
            const string laterId = "00000000000000000000000000000001";
            Assert.True(WorkspaceLearningFlashcard.TryCreateStored(earlierHighId, lesson.Id,
                "Earlier high ID", "Same ticks", olderTicks, out var earlierHigh));
            Assert.True(WorkspaceLearningFlashcard.TryCreateStored(earlierLowId, lesson.Id,
                "Earlier low ID", "Same ticks", olderTicks, out var earlierLow));
            Assert.True(WorkspaceLearningFlashcard.TryCreateStored(laterId, lesson.Id,
                "Later", "Lower ID", olderTicks + 1, out var later));

            // Neither insertion order nor key order alone is the expected order.
            await cards.CreateFlashcardAsync(Assert.IsType<WorkspaceLearningFlashcard>(later));
            await cards.CreateFlashcardAsync(Assert.IsType<WorkspaceLearningFlashcard>(earlierHigh));
            await cards.CreateFlashcardAsync(Assert.IsType<WorkspaceLearningFlashcard>(earlierLow));

            var expectedIds = new[] { earlierLowId, earlierHighId, laterId };
            Assert.Equal(expectedIds, (await cards.ListFlashcardsAsync(lesson.Id)).Select(card => card.Id));
            var reopened = (IWorkspaceLearningFlashcardStore)await WorkspaceStore.OpenAsync(root, workspace);
            Assert.Equal(expectedIds, (await reopened.ListFlashcardsAsync(lesson.Id)).Select(card => card.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ListingRejectsUnscopedCorruptCardInsteadOfReturningItsValidSibling()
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
            // Equal creation ticks are legal; the stable tie-break is ordinal card ID.
            const long sameTicks = 639000000000000000L;
            Assert.True(WorkspaceLearningFlashcard.TryCreateStored("fffffffffffffffffffffffffffffff1",
                lesson.Id, "Damaged", "Unscoped", sameTicks, out var damagedStored));
            Assert.True(WorkspaceLearningFlashcard.TryCreateStored("00000000000000000000000000000001",
                lesson.Id, "Valid sibling", "Must not partially return", sameTicks, out var validStored));
            var damaged = Assert.IsType<WorkspaceLearningFlashcard>(damagedStored);
            var valid = Assert.IsType<WorkspaceLearningFlashcard>(validStored);
            await cards.CreateFlashcardAsync(damaged);
            await cards.CreateFlashcardAsync(valid);
            Assert.Equal(new[] { valid, damaged }, (await cards.ListFlashcardsAsync(lesson.Id)).ToArray());
            var damagedJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                damaged.Id,
                damaged.Front,
                damaged.Back,
                CreatedAtUtcTicks = damaged.CreatedAtUtc.UtcTicks
            });
            SetCardJson(store.WorkspaceFilePath, damaged.Id, damagedJson);

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => cards.ListFlashcardsAsync(lesson.Id));
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(damagedJson), ReadCardBytes(store.WorkspaceFilePath, damaged.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ListAndCreateRejectUnreadableAndDuplicateKnownPropertiesWithoutRewritingThem()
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
            var card = WorkspaceLearningFlashcard.Create(lesson.Id, "Damaged", "Card");
            var sibling = WorkspaceLearningFlashcard.Create(lesson.Id, "Valid", "Sibling");
            await cards.CreateFlashcardAsync(card);
            await cards.CreateFlashcardAsync(sibling);
            var invalidStoredValues = new[]
            {
                "{",
                $"{{\"Id\":\"{card.Id}\",\"LessonId\":\"{lesson.Id}\",\"LessonId\":\"{Guid.NewGuid():N}\",\"Front\":\"Damaged\",\"Back\":\"Card\",\"CreatedAtUtcTicks\":{card.CreatedAtUtc.UtcTicks}}}"
            };
            foreach (var damagedJson in invalidStoredValues)
            {
                SetCardJson(store.WorkspaceFilePath, card.Id, damagedJson);
                var originalBytes = ReadCardBytes(store.WorkspaceFilePath, card.Id);
                await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => cards.ListFlashcardsAsync(lesson.Id));
                await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => cards.UpdateFlashcardAsync(
                    LearningFlashcardEditBaseline.Capture(workspace, card), "Would overwrite", "Corrupt record"));
                await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => cards.CreateFlashcardAsync(
                    WorkspaceLearningFlashcard.Create(lesson.Id, "Must not write", "Must not write")));
                Assert.Equal(originalBytes, ReadCardBytes(store.WorkspaceFilePath, card.Id));
            }
            var duplicateUnknownProperty = $"{{\"Id\":\"{card.Id}\",\"LessonId\":\"{lesson.Id}\",\"Front\":\"Damaged\",\"Back\":\"Card\",\"Future\":1,\"Future\":2,\"CreatedAtUtcTicks\":{card.CreatedAtUtc.UtcTicks}}}";
            SetCardJson(store.WorkspaceFilePath, card.Id, duplicateUnknownProperty);
            var duplicateBytes = ReadCardBytes(store.WorkspaceFilePath, card.Id);
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => cards.UpdateFlashcardAsync(
                LearningFlashcardEditBaseline.Capture(workspace, card), "Would overwrite", "Ambiguous record"));
            Assert.Equal(duplicateBytes, ReadCardBytes(store.WorkspaceFilePath, card.Id));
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

    private static void SetCardJson(string databasePath, string cardId, string json)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$value", json);
        command.Parameters.AddWithValue("$key", "learning.flashcard.v1:" + cardId);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static void DeleteLessonValue(string databasePath, string lessonId)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", "learning.lesson.v1:" + lessonId);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static byte[] ReadCardBytes(string databasePath, string cardId)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(value AS BLOB) FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", "learning.flashcard.v1:" + cardId);
        return Assert.IsType<byte[]>(command.ExecuteScalar());
    }
}
