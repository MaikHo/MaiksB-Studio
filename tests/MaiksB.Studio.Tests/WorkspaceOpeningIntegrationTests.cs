using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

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
            Assert.Equal(identity, (await File.ReadAllTextAsync(Path.Combine(root, ".maiksb-workspace-id"), cancellationToken: TestContext.Current.CancellationToken)).Trim());
            Assert.True(File.Exists(Path.Combine(root, ".maiksb-workspace-id.lock")));
            Assert.Empty(Directory.EnumerateFiles(root, ".maiksb-workspace-id.*.tmp"));

            var openWorkspace = CreateOpenWorkspace();
            await using var first = await openWorkspace.PrepareAsync(root, cancellationToken: TestContext.Current.CancellationToken);
            var firstSessionId = first.Resources.Session.Id;
            Assert.Equal(identity, firstSessionId);
            Assert.True(File.Exists(Path.Combine(root, identity, "workspace.sqlite")));
            Assert.True(File.Exists(Path.Combine(root, identity, "index.sqlite")));
            await using var reopened = await openWorkspace.PrepareAsync(root, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(firstSessionId, reopened.Resources.Session.Id);

            // Repeat first-publication races on fresh roots so callers exercise both marker-missing
            // probes and the atomic-publish observation, rather than only reopening one established marker.
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var competingRoot = NewRoot();
                try
                {
                    var concurrent = await Task.WhenAll(Enumerable.Range(0, 24)
                        .Select(_ => resolver.ResolveAsync(competingRoot, CancellationToken.None)));
                    var concurrentIdentity = Assert.Single(concurrent.Select(item => item.Id.Value).Distinct(StringComparer.Ordinal));
                    Assert.All(concurrent, item => Assert.Equal(competingRoot, item.Root));
                    Assert.Equal(concurrentIdentity,
                        (await File.ReadAllTextAsync(Path.Combine(competingRoot, ".maiksb-workspace-id"), cancellationToken: TestContext.Current.CancellationToken)).Trim());
                    Assert.Empty(Directory.EnumerateFiles(competingRoot, ".maiksb-workspace-id.*.tmp"));
                }
                finally { Directory.Delete(competingRoot, recursive: true); }
            }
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
            var store = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);
            await store.SetAsync("preserve", "synthetic-value", cancellationToken: TestContext.Current.CancellationToken);
            var workspaceFile = store.WorkspaceFilePath;
            var before = await File.ReadAllBytesAsync(workspaceFile, cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(File.Exists(Path.Combine(root, ".maiksb-workspace-id")));

            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => new WorkspaceIdentityResolver()
                .ResolveAsync(root, CancellationToken.None));

            Assert.Equal(before, await File.ReadAllBytesAsync(workspaceFile, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(root, ".maiksb-workspace-id")));
            Assert.False(File.Exists(Path.Combine(root, ".maiksb-workspace-id.lock")));

            // A stale non-authoritative lock sidecar does not turn marker-less stores into an adoptable workspace.
            await File.WriteAllTextAsync(Path.Combine(root, ".maiksb-workspace-id.lock"), string.Empty, cancellationToken: TestContext.Current.CancellationToken);
            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => new WorkspaceIdentityResolver()
                .ResolveAsync(root, CancellationToken.None));
            Assert.Equal(before, await File.ReadAllBytesAsync(workspaceFile, cancellationToken: TestContext.Current.CancellationToken));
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
            await File.WriteAllTextAsync(marker, "../not-an-id", cancellationToken: TestContext.Current.CancellationToken);
            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => new WorkspaceIdentityResolver()
                .ResolveAsync(root, CancellationToken.None));
            Assert.Equal("../not-an-id", await File.ReadAllTextAsync(marker, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Empty(Directory.EnumerateDirectories(root));

            File.Delete(marker);
            var originalId = WorkspaceId.Create();
            var foreignId = WorkspaceId.Create();
            var original = await WorkspaceStore.OpenAsync(root, originalId, cancellationToken: TestContext.Current.CancellationToken);
            await original.SetAsync("foreign", "must-remain-byte-identical", cancellationToken: TestContext.Current.CancellationToken);
            var foreignDirectory = Path.Combine(root, foreignId.Value);
            Directory.CreateDirectory(foreignDirectory);
            var foreignWorkspaceFile = Path.Combine(foreignDirectory, "workspace.sqlite");
            File.Copy(original.WorkspaceFilePath, foreignWorkspaceFile);
            var before = await File.ReadAllBytesAsync(foreignWorkspaceFile, cancellationToken: TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(marker, foreignId.Value, cancellationToken: TestContext.Current.CancellationToken);

            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => CreateOpenWorkspace().PrepareAsync(root, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(before, await File.ReadAllBytesAsync(foreignWorkspaceFile, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(foreignDirectory, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MarkerDirectoryIsRejectedBeforeLockOrStoreInitialization()
    {
        var root = NewRoot();
        try
        {
            var marker = Path.Combine(root, ".maiksb-workspace-id");
            Directory.CreateDirectory(marker);

            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => new WorkspaceIdentityResolver()
                .ResolveAsync(root, CancellationToken.None));

            Assert.True(Directory.Exists(marker));
            Assert.False(File.Exists(Path.Combine(root, ".maiksb-workspace-id.lock")));
            Assert.Equal(marker, Assert.Single(Directory.EnumerateDirectories(root)));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MarkerReadIsByteBoundedAndAcceptsExistingCrLfFormat()
    {
        var validRoot = NewRoot();
        var oversizedRoot = NewRoot();
        try
        {
            var expected = WorkspaceId.Create();
            var validMarker = Path.Combine(validRoot, ".maiksb-workspace-id");
            await File.WriteAllTextAsync(validMarker, expected.Value + "\r\n", cancellationToken: TestContext.Current.CancellationToken);
            var resolved = await new WorkspaceIdentityResolver().ResolveAsync(validRoot, CancellationToken.None);
            Assert.Equal(expected, resolved.Id);
            Assert.False(File.Exists(Path.Combine(validRoot, ".maiksb-workspace-id.lock")));

            var oversizedMarker = Path.Combine(oversizedRoot, ".maiksb-workspace-id");
            var bytes = System.Text.Encoding.UTF8.GetBytes(expected.Value + new string(' ', 256));
            await File.WriteAllBytesAsync(oversizedMarker, bytes, cancellationToken: TestContext.Current.CancellationToken);
            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => new WorkspaceIdentityResolver()
                .ResolveAsync(oversizedRoot, CancellationToken.None));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(oversizedMarker, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(oversizedRoot, ".maiksb-workspace-id.lock")));
        }
        finally
        {
            Directory.Delete(validRoot, recursive: true);
            Directory.Delete(oversizedRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task PreparedResourcesStayPassiveUntilActivationAndOwnerDisposeDrainsStartedWork()
    {
        var workspaceRoot = NewRoot();
        var sourceRoot = Path.Combine(workspaceRoot, "source");
        Directory.CreateDirectory(sourceRoot);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, id, cancellationToken: TestContext.Current.CancellationToken);
            var grant = new SourceGrant(WorkspaceId.Create().Value, sourceRoot, true);
            await ((ISourceGrantStore)store).GrantSourceAsync(id.Value, grant.SourceId, sourceRoot, CancellationToken.None);
            var scanner = new DelayedScanner();
            var resources = (WorkspaceResources)new WorkspaceResourcesFactory(scanner).Create(store, [grant], CancellationToken.None);
            var reconciler = Assert.IsType<MarkdownSourceReconciler>(resources.GetReconciler(grant.SourceId));

            reconciler.SignalForReconciliation();
            Assert.Equal(0, scanner.Calls);
            resources.Activate();
            resources.Activate();
            reconciler.SignalForReconciliation();
            await scanner.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1, scanner.Calls);

            var stop = resources.StopWatchersAsync().AsTask();
            var dispose = resources.DisposeAsync().AsTask();
            Assert.False(stop.IsCompleted);
            Assert.False(dispose.IsCompleted);
            reconciler.SignalForReconciliation();
            Assert.Equal(1, scanner.Calls);
            scanner.Complete(new MarkdownScanResult(ScanStatus.Cancelled, Array.Empty<MarkdownDocument>(), "cancelled", sourceRoot));
            await Task.WhenAll(stop, dispose).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(resources.IsDisposed);
            Assert.Equal(1, scanner.Calls);
        }
        finally { Directory.Delete(workspaceRoot, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SourceRemovedAfterPreparationIsExcludedBeforeAnyWatcherScan()
    {
        var workspaceRoot = NewRoot();
        var sourceRoot = Path.Combine(workspaceRoot, "source");
        Directory.CreateDirectory(sourceRoot);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, id, cancellationToken: TestContext.Current.CancellationToken);
            var grant = new SourceGrant(WorkspaceId.Create().Value, sourceRoot, true);
            await ((ISourceGrantStore)store).GrantSourceAsync(id.Value, grant.SourceId, sourceRoot, CancellationToken.None);
            var scanner = new DelayedScanner();
            var resources = (WorkspaceResources)new WorkspaceResourcesFactory(scanner).Create(store, [grant], CancellationToken.None);
            Assert.Empty(resources.UnavailableSourceIds);

            Directory.Delete(sourceRoot);
            resources.Activate();

            Assert.Contains(grant.SourceId, resources.UnavailableSourceIds);
            Assert.Null(resources.GetReconciler(grant.SourceId));
            Assert.Equal(0, scanner.Calls);
            await resources.DisposeAsync();
        }
        finally { Directory.Delete(workspaceRoot, recursive: true); }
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

    private sealed class DelayedScanner : IMarkdownSourceScanner
    {
        private readonly TaskCompletionSource<MarkdownScanResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls => Volatile.Read(ref _calls);
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            Interlocked.Increment(ref _calls);
            Started.TrySetResult();
            return _result.Task;
        }
        public void Complete(MarkdownScanResult result) => _result.TrySetResult(result);
    }
}
