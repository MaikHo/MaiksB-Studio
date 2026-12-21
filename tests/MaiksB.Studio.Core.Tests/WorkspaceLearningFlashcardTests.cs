using MaiksB.Studio.Core.LearningPaths;

namespace MaiksB.Studio.Core.Tests;

public sealed class WorkspaceLearningFlashcardTests
{
    [Fact]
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
}
