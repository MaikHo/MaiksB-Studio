using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceNoteMarkdownExportTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExportsExactUnicodeMarkdownFromSelectedWorkspaceAndLeavesOtherDataAlone()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes,
                "# Grüße 世界\n\n- **fett** `code`\n")).Note);
            var sourceRoot = Path.Combine(output, "source");
            Directory.CreateDirectory(sourceRoot);
            var sourceFile = Path.Combine(sourceRoot, "original.md");
            const string sourceText = "source remains unchanged";
            await File.WriteAllTextAsync(sourceFile, sourceText);
            await store.GrantSourceAsync(Guid.NewGuid().ToString("N"), sourceRoot);
            await store.SetIndexEntryAsync("index-secret", "derived-value");
            var workspacePath = Path.Combine(root, id.Value, "workspace.sqlite");
            var indexPath = Path.Combine(root, id.Value, "index.sqlite");
            var workspaceBefore = await File.ReadAllBytesAsync(workspacePath);
            var indexBefore = await File.ReadAllBytesAsync(indexPath);
            var destination = Path.Combine(output, "chosen.md");

            var result = await Export(id, store, note.Id, destination);

            Assert.Equal(WorkspaceNoteMarkdownExportStatus.Exported, result.Status);
            Assert.Equal(note.Content, await File.ReadAllTextAsync(destination, new System.Text.UTF8Encoding(false, true)));
            Assert.Equal(sourceText, await File.ReadAllTextAsync(sourceFile));
            Assert.Equal(workspaceBefore, await File.ReadAllBytesAsync(workspacePath));
            Assert.Equal(indexBefore, await File.ReadAllBytesAsync(indexPath));
            Assert.Empty(Directory.GetFiles(output, ".maiksb-note-export-*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RejectsWorkspaceMismatchManagedDataAndBothEnabledAndRevokedSourceRoots()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "note")).Note);
            var enabledRoot = Path.Combine(output, "enabled");
            var revokedRoot = Path.Combine(output, "revoked");
            Directory.CreateDirectory(enabledRoot);
            Directory.CreateDirectory(revokedRoot);
            await store.GrantSourceAsync(Guid.NewGuid().ToString("N"), enabledRoot);
            var revokedId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(revokedId, revokedRoot);
            await store.DisableSourceAsync(revokedId);

            Assert.Equal(WorkspaceNoteMarkdownExportStatus.WorkspaceMismatch,
                (await new ExportWorkspaceNoteMarkdown().ExecuteAsync(WorkspaceId.Create(), store.NoteMarkdownExport,
                    note.Id, Path.Combine(output, "wrong.md"))).Status);
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.DestinationNotAllowed,
                (await Export(id, store, note.Id, Path.Combine(root, id.Value, "managed.md"))).Status);
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.DestinationNotAllowed,
                (await Export(id, store, note.Id, Path.Combine(enabledRoot, "source.md"))).Status);
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.DestinationNotAllowed,
                (await Export(id, store, note.Id, Path.Combine(revokedRoot, "revoked.md"))).Status);
            Assert.False(File.Exists(Path.Combine(enabledRoot, "source.md")));
            Assert.False(File.Exists(Path.Combine(revokedRoot, "revoked.md")));
            Assert.All(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, CancellationToken.None), grant =>
                Assert.Equal(grant.SourceId == revokedId, !grant.IsEnabled));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExistingTargetAndConcurrentPublicationNeverOverwrite()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var first = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "# first")).Note);
            var second = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "# second")).Note);
            var existing = Path.Combine(output, "existing.md");
            await File.WriteAllTextAsync(existing, "keep this");
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.DestinationExists,
                (await Export(id, store, first.Id, existing)).Status);
            Assert.Equal("keep this", await File.ReadAllTextAsync(existing));

            var shared = Path.Combine(output, "race.md");
            using var bothStaged = new Barrier(2);
            store.NoteExportStagedCheckpointOverride = () =>
            {
                if (!bothStaged.SignalAndWait(TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("Both concurrent exports must reach the staged publication boundary.");
            };
            var one = Export(id, store, first.Id, shared);
            var two = Export(id, store, second.Id, shared);
            var results = await Task.WhenAll(one, two);
            Assert.Single(results, result => result.Status == WorkspaceNoteMarkdownExportStatus.Exported);
            Assert.Single(results, result => result.Status == WorkspaceNoteMarkdownExportStatus.DestinationExists);
            var winnerContent = results[0].Status == WorkspaceNoteMarkdownExportStatus.Exported
                ? first.Content
                : second.Content;
            Assert.Equal(winnerContent, await File.ReadAllTextAsync(shared));
            Assert.Empty(Directory.GetFiles(output, ".maiksb-note-export-*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CleanupFailureAfterPublicationKeepsExportSuccessfulAndComplete()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            const string content = "# published completely\n\nsynthetic cleanup failure";
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, content)).Note);
            store.NoteExportCleanupCheckpointOverride = () => throw new IOException("synthetic cleanup failure");
            var destination = Path.Combine(output, "published.md");

            var result = await Export(id, store, note.Id, destination);

            Assert.Equal(WorkspaceNoteMarkdownExportStatus.Exported, result.Status);
            Assert.Equal(content, await File.ReadAllTextAsync(destination, new System.Text.UTF8Encoding(false, true)));
            var stagingFiles = Directory.GetFiles(output, ".maiksb-note-export-*.tmp");
            Assert.Single(stagingFiles);
            Assert.Equal(content, await File.ReadAllTextAsync(stagingFiles[0], new System.Text.UTF8Encoding(false, true)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CancellationAfterNoteRowIsReadReturnsCancelledWithoutCreatingOutput()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "note")).Note);
            var reachedReadCheckpoint = false;
            using var cancellation = new CancellationTokenSource();
            store.NoteExportReadCheckpointOverride = () =>
            {
                reachedReadCheckpoint = true;
                cancellation.Cancel();
            };
            var destination = Path.Combine(output, "cancelled-during-read.md");

            var result = await new ExportWorkspaceNoteMarkdown().ExecuteAsync(id, store.NoteMarkdownExport, note.Id,
                destination, cancellation.Token);

            Assert.True(reachedReadCheckpoint);
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.Cancelled, result.Status);
            Assert.False(File.Exists(destination));
            Assert.Empty(Directory.GetFiles(output, ".maiksb-note-export-*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExpectedGrantReadFailureReturnsFailedWithoutCreatingOutput()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "note")).Note);
            await store.GrantSourceAsync(Guid.NewGuid().ToString("N"), Path.Combine(output, "source"));
            var reachedReadCheckpoint = false;
            store.NoteExportGrantReadCheckpointOverride = () =>
            {
                reachedReadCheckpoint = true;
                throw new WorkspaceDatabaseException("synthetic expected read failure");
            };
            var destination = Path.Combine(output, "failed-during-grant-read.md");

            var result = await Export(id, store, note.Id, destination);

            Assert.True(reachedReadCheckpoint);
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.Failed, result.Status);
            Assert.False(File.Exists(destination));
            Assert.Empty(Directory.GetFiles(output, ".maiksb-note-export-*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CancellationAfterStagingRemovesTemporaryOutputBeforeReturning()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "note")).Note);
            using var cancellation = new CancellationTokenSource();
            var sawCompleteStaging = false;
            store.NoteExportStagedCheckpointOverride = () =>
            {
                Assert.Single(Directory.GetFiles(output, ".maiksb-note-export-*.tmp"));
                sawCompleteStaging = true;
                cancellation.Cancel();
            };
            var destination = Path.Combine(output, "cancelled-after-staging.md");

            var result = await new ExportWorkspaceNoteMarkdown().ExecuteAsync(id, store.NoteMarkdownExport, note.Id,
                destination, cancellation.Token);

            Assert.True(sawCompleteStaging);
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.Cancelled, result.Status);
            Assert.False(File.Exists(destination));
            Assert.Empty(Directory.GetFiles(output, ".maiksb-note-export-*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CancellationFailureAndMissingNoteLeaveNoPublishedOrTemporaryFile()
    {
        var root = NewRoot();
        var output = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, store.Notes, "note")).Note);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var cancelledPath = Path.Combine(output, "cancelled.md");
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.Cancelled,
                (await new ExportWorkspaceNoteMarkdown().ExecuteAsync(id, store.NoteMarkdownExport, note.Id,
                    cancelledPath, cancellation.Token)).Status);
            Assert.False(File.Exists(cancelledPath));

            var failedPath = Path.Combine(output, "missing-directory", "failed.md");
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.Failed, (await Export(id, store, note.Id, failedPath)).Status);
            Assert.False(File.Exists(failedPath));
            Assert.Equal(WorkspaceNoteMarkdownExportStatus.NoteNotFound,
                (await Export(id, store, Guid.NewGuid().ToString("N"), Path.Combine(output, "missing.md"))).Status);
            Assert.Empty(Directory.GetFiles(output, ".maiksb-note-export-*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }

    private static Task<WorkspaceNoteMarkdownExportResult> Export(WorkspaceId id, WorkspaceStore store,
        string noteId, string path) => new ExportWorkspaceNoteMarkdown().ExecuteAsync(id, store.NoteMarkdownExport, noteId, path);

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"MaiksB-note-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
