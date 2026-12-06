using MaiksB.Studio.Core;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceOpeningIntegrationTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ConcurrentFirstOpenPublishesOneCompleteMarkerAndReopensSameStores()
    {
        var root = NewRoot();
        try
        {
            var resolver = new WorkspaceIdentityResolver();
            var identities = await Task.WhenAll(Enumerable.Range(0, 12)
                .Select(_ => resolver.ResolveAsync(root, CancellationToken.None)));

            var identity = Assert.Single(identities.Select(item => item.Id.Value).Distinct(StringComparer.Ordinal));
            Assert.All(identities, item => Assert.Equal(root, item.Root));
            Assert.Equal(identity, (await File.ReadAllTextAsync(Path.Combine(root, ".maiksb-workspace-id"))).Trim());
            Assert.True(File.Exists(Path.Combine(root, ".maiksb-workspace-id.lock")));
            Assert.Empty(Directory.EnumerateFiles(root, ".maiksb-workspace-id.*.tmp"));

            var openWorkspace = CreateOpenWorkspace();
            await using var first = await openWorkspace.PrepareAsync(root);
            var firstSessionId = first.Resources.Session.Id;
            Assert.Equal(identity, firstSessionId);
            Assert.True(File.Exists(Path.Combine(root, identity, "workspace.sqlite")));
            Assert.True(File.Exists(Path.Combine(root, identity, "index.sqlite")));
            await using var reopened = await openWorkspace.PrepareAsync(root);
            Assert.Equal(firstSessionId, reopened.Resources.Session.Id);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MissingMarkerWithExistingWorkspaceFilesFailsClosedWithoutMutation()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("preserve", "synthetic-value");
            var workspaceFile = store.WorkspaceFilePath;
            var before = await File.ReadAllBytesAsync(workspaceFile);
            Assert.False(File.Exists(Path.Combine(root, ".maiksb-workspace-id")));

            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => new WorkspaceIdentityResolver()
                .ResolveAsync(root, CancellationToken.None));

            Assert.Equal(before, await File.ReadAllBytesAsync(workspaceFile));
            Assert.False(File.Exists(Path.Combine(root, ".maiksb-workspace-id")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DamagedMarkerAndForeignBoundDatabaseAreRejectedWithoutMutation()
    {
        var root = NewRoot();
        try
        {
            var marker = Path.Combine(root, ".maiksb-workspace-id");
            await File.WriteAllTextAsync(marker, "../not-an-id");
            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => new WorkspaceIdentityResolver()
                .ResolveAsync(root, CancellationToken.None));
            Assert.Equal("../not-an-id", await File.ReadAllTextAsync(marker));
            Assert.Empty(Directory.EnumerateDirectories(root));

            File.Delete(marker);
            var originalId = WorkspaceId.Create();
            var foreignId = WorkspaceId.Create();
            var original = await WorkspaceStore.OpenAsync(root, originalId);
            await original.SetAsync("foreign", "must-remain-byte-identical");
            var foreignDirectory = Path.Combine(root, foreignId.Value);
            Directory.CreateDirectory(foreignDirectory);
            var foreignWorkspaceFile = Path.Combine(foreignDirectory, "workspace.sqlite");
            File.Copy(original.WorkspaceFilePath, foreignWorkspaceFile);
            var before = await File.ReadAllBytesAsync(foreignWorkspaceFile);
            await File.WriteAllTextAsync(marker, foreignId.Value);

            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => CreateOpenWorkspace().PrepareAsync(root));

            Assert.Equal(before, await File.ReadAllBytesAsync(foreignWorkspaceFile));
            Assert.False(File.Exists(Path.Combine(foreignDirectory, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static OpenWorkspace CreateOpenWorkspace()
    {
        var scanner = new MarkdownSourceScanner();
        return new OpenWorkspace(new WorkspaceIdentityResolver(), new WorkspaceStoreFactory(),
            new WorkspaceResourcesFactory(scanner));
    }

    private static string NewRoot()
    {
        // macOS exposes its per-user temp directory below /var, whose /var -> /private/var
        // system symlink is intentionally rejected by the scanner's no-link root policy.
        // Use the canonical system temp path there so this fixture models an ordinary selected directory.
        var tempRoot = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp")
            ? "/private/tmp"
            : Path.GetTempPath();
        var path = Path.Combine(tempRoot, "maiksb-workspace-open-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
