using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

/// <summary>Accepts that an active workspace's authoritative note survives a real FTS rebuild.</summary>
public sealed class WorkspaceNoteIndexRebuildAcceptanceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ActiveWorkspaceNoteRetainsIdContentAndRevisionAfterFtsRebuild()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), "maiksb-note-index-rebuild-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataRoot);

        try
        {
            var workspaceId = WorkspaceId.Create();
            var initial = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var operations = new NoteOperations();
            const string originalContent = "synthetic note before index rebuild";
            const string expectedContent = "synthetic note retained through FTS rebuild";

            var created = await operations.CreateAsync(workspaceId, initial.Notes, originalContent);
            Assert.Equal(NoteOperationStatus.Completed, created.Status);
            var saved = Assert.IsType<WorkspaceNote>(created.Note);
            Assert.Equal(NoteOperationStatus.Completed,
                await operations.UpdateAsync(workspaceId, initial.Notes, saved, expectedContent));

            var beforeRebuild = Assert.IsType<WorkspaceNote>(
                (await operations.GetAsync(workspaceId, initial.Notes, saved.Id)).Note);
            Assert.Equal(expectedContent, beforeRebuild.Content);
            Assert.Equal(1, beforeRebuild.Revision);

            // Reopen the same active workspace, then perform the actual derived-index rebuild.
            var active = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            await active.RebuildIndexAsync();

            var afterRebuild = Assert.IsType<WorkspaceNote>(
                (await operations.GetAsync(workspaceId, active.Notes, saved.Id)).Note);
            Assert.Equal(saved.Id, afterRebuild.Id);
            Assert.Equal(expectedContent, afterRebuild.Content);
            Assert.Equal(beforeRebuild.Revision, afterRebuild.Revision);
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
        }
    }
}
