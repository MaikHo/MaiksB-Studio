using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class WorkspaceLearningSourceReferenceTests
{
    [Fact]
    public void LiteralReferencesRetainOrderAndCannotGrantDocumentAccess()
    {
        var path = WorkspaceLearningPath.Create("Practice");
        Assert.True(LearningSourceOwner.TryCreate(LearningSourceOwnerKind.Path, path.Id, null, path.Id, out var owner));
        var input = new[] { "Book, p. 12", "https://example.invalid/reference", "📕 日本語" };
        Assert.True(WorkspaceLearningSourceReferences.TryCreate(WorkspaceId.Create().Value, owner, input, out var value));
        input[0] = "changed";
        Assert.Equal("Book, p. 12", value!.References[0]);
        Assert.Equal("https://example.invalid/reference", value.References[1]);
        Assert.Equal("📕 日本語", value.References[2]);
    }

    [Fact]
    public void InvalidParentsUnicodeAndSizeFailClosed()
    {
        var path = WorkspaceLearningPath.Create("Path");
        var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
        Assert.False(LearningSourceOwner.TryCreate(LearningSourceOwnerKind.Lesson, path.Id, lesson.Id, path.Id, out _));
        Assert.False(LearningSourceOwner.TryCreate(LearningSourceOwnerKind.Path, path.Id, lesson.Id, path.Id, out _));
        Assert.True(LearningSourceOwner.TryCreate(LearningSourceOwnerKind.Lesson, path.Id, lesson.Id, lesson.Id, out var owner));
        var id = WorkspaceId.Create().Value;
        foreach (var invalid in new[] { " ", " padded ", "line\nnext", "nul\0text", "\ud800", new string('x', 1025) })
            Assert.False(WorkspaceLearningSourceReferences.TryCreate(id, owner, [invalid], out _));
        Assert.False(WorkspaceLearningSourceReferences.TryCreate(id, owner, Enumerable.Repeat("valid", 21), out _));
        Assert.False(WorkspaceLearningSourceReferences.TryCreate(id, owner, Enumerable.Repeat(new string('x', 1024), 9), out _));
        Assert.True(WorkspaceLearningSourceReferences.TryCreate(id, owner, [], out var empty));
        Assert.Empty(empty!.References);
    }
}
