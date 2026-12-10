using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace MaiksB.Studio.Tests;

/// <summary>Exercises the two-file workspace persistence boundary with synthetic data.</summary>
public sealed class WorkspaceStoreTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task BookmarksAreGrantCheckedWorkspaceBoundAndIndependentFromTheSearchIndex()
    {
        var dataRoot = NewRoot();
        var firstSourceRoot = NewRoot();
        var secondSourceRoot = NewRoot();
        try
        {
            const string relativePath = "notes/same.md";
            Directory.CreateDirectory(Path.Combine(firstSourceRoot, "notes"));
            Directory.CreateDirectory(Path.Combine(secondSourceRoot, "notes"));
            await File.WriteAllTextAsync(Path.Combine(firstSourceRoot, relativePath), "source one bookmark needle", cancellationToken: TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(secondSourceRoot, relativePath), "source two bookmark needle", cancellationToken: TestContext.Current.CancellationToken);

            var workspaceId = WorkspaceId.Create();
            var otherWorkspaceId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(dataRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            var other = await WorkspaceStore.OpenAsync(dataRoot, otherWorkspaceId, cancellationToken: TestContext.Current.CancellationToken);
            var firstSourceId = Guid.NewGuid().ToString("N");
            var secondSourceId = Guid.NewGuid().ToString("N");
            await first.GrantSourceAsync(firstSourceId, firstSourceRoot, cancellationToken: TestContext.Current.CancellationToken);
            await first.GrantSourceAsync(secondSourceId, secondSourceRoot, cancellationToken: TestContext.Current.CancellationToken);

            var scanner = new MarkdownSourceScanner();
            await first.IndexCompleteSourceAsync(firstSourceId, await scanner.ScanAsync(firstSourceRoot, cancellationToken: TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);
            await first.IndexCompleteSourceAsync(secondSourceId, await scanner.ScanAsync(secondSourceRoot, cancellationToken: TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);
            var firstHit = Assert.Single(await first.SearchAsync(workspaceId.Value, "source one bookmark needle", 10,
                [firstSourceId], CancellationToken.None));
            var secondHit = Assert.Single(await first.SearchAsync(workspaceId.Value, "source two bookmark needle", 10,
                [secondSourceId], CancellationToken.None));
            var firstOpened = await new OpenSearchHit(scanner).ExecuteAsync(first, workspaceId.Value, firstHit, [new(firstSourceId, firstSourceRoot, true)], cancellationToken: TestContext.Current.CancellationToken);
            var secondOpened = await new OpenSearchHit(scanner).ExecuteAsync(first, workspaceId.Value, secondHit, [new(secondSourceId, secondSourceRoot, true)], cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(BookmarkReference.TryCapture(firstOpened.OpenedDocumentIdentity, out var firstReference));
            Assert.True(BookmarkReference.TryCapture(secondOpened.OpenedDocumentIdentity, out var secondReference));
            var operations = new BookmarkOperations();

            Assert.Equal(BookmarkSaveStatus.Saved, await operations.AddAsync(workspaceId, first, firstReference!, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(BookmarkSaveStatus.Saved, await operations.AddAsync(workspaceId, first, secondReference!, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(BookmarkSaveStatus.WorkspaceMismatch, await operations.AddAsync(otherWorkspaceId, other, firstReference!, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(BookmarkListStatus.WorkspaceMismatch,
                (await operations.ListAsync(workspaceId, other, cancellationToken: TestContext.Current.CancellationToken)).Status);
            Assert.Empty((await operations.ListAsync(otherWorkspaceId, other, cancellationToken: TestContext.Current.CancellationToken)).Bookmarks);

            await first.RebuildIndexAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(2, (await operations.ListAsync(workspaceId, first, cancellationToken: TestContext.Current.CancellationToken)).Bookmarks.Count);
            first = await WorkspaceStore.OpenAsync(dataRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            var reopened = await operations.ListAsync(workspaceId, first, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BookmarkListStatus.Listed, reopened.Status);
            Assert.Equal(new[] { firstSourceId, secondSourceId }.Order(StringComparer.Ordinal),
                reopened.Bookmarks.Select(item => item.SourceId).Order(StringComparer.Ordinal));
            Assert.All(reopened.Bookmarks, item => Assert.Equal(relativePath, item.RelativePath));
            Assert.All(reopened.Bookmarks, item => Assert.Equal(workspaceId, item.WorkspaceId));

            await first.DisableSourceAsync(firstSourceId, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BookmarkSaveStatus.SourceNotAuthorized, await operations.AddAsync(workspaceId, first, firstReference!, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(2, (await operations.ListAsync(workspaceId, first, cancellationToken: TestContext.Current.CancellationToken)).Bookmarks.Count);
            Assert.Equal(BookmarkRemoveStatus.Removed,
                await operations.RemoveAsync(workspaceId, first, firstSourceId, relativePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(BookmarkRemoveStatus.NotFound,
                await operations.RemoveAsync(workspaceId, first, firstSourceId, relativePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Single((await operations.ListAsync(workspaceId, first, cancellationToken: TestContext.Current.CancellationToken)).Bookmarks);

            using var connection = SqliteTestConnectionFactory.Open(first.WorkspaceFilePath, SqliteOpenMode.ReadOnly);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(bookmarks);";
            using var columns = command.ExecuteReader();
            var names = new List<string>();
            while (columns.Read()) names.Add(columns.GetString(1));
            Assert.Equal(new[] { "workspace_id", "source_id", "relative_path", "revision" }, names);
            Assert.DoesNotContain("content", names);
            Assert.DoesNotContain("root", names);
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
            Directory.Delete(firstSourceRoot, recursive: true);
            Directory.Delete(secondSourceRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ReopeningBookmarkUsesCurrentGrantAndSourceBrowserNotTheSearchIndex()
    {
        var dataRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            const string relativePath = "notes/reopen.md";
            const string originalContent = "synthetic bookmark reopen original";
            const string changedContent = "synthetic bookmark reopen changed";
            Directory.CreateDirectory(Path.Combine(sourceRoot, "notes"));
            var sourceFile = Path.Combine(sourceRoot, relativePath);
            await File.WriteAllTextAsync(sourceFile, originalContent, cancellationToken: TestContext.Current.CancellationToken);

            var workspaceId = WorkspaceId.Create();
            var otherWorkspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(dataRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            var other = await WorkspaceStore.OpenAsync(dataRoot, otherWorkspaceId, cancellationToken: TestContext.Current.CancellationToken);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root, cancellationToken: TestContext.Current.CancellationToken);

            var browser = new BrowseSourceDocuments(new MarkdownSourceScanner());
            var listing = await browser.ListAsync(store, workspaceId.Value, grant, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BrowseSourceDisposition.Complete, listing.Disposition);
            var candidate = Assert.Single(listing.Candidates);
            Assert.Equal(relativePath, candidate.RelativePath);
            var firstOpen = await browser.OpenAsync(store, workspaceId.Value, grant, [grant], candidate, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BrowseSourceDisposition.Complete, firstOpen.Disposition);
            Assert.True(BookmarkReference.TryCapture(firstOpen.OpenedDocumentIdentity, out var reference));
            var savedReference = reference!;
            Assert.Equal(BookmarkSaveStatus.Saved, await store.SaveBookmarkAsync(savedReference, cancellationToken: TestContext.Current.CancellationToken));

            // The saved reference survives rebuild; reopening performs no FTS query or index repair.
            await store.RebuildIndexAsync(cancellationToken: TestContext.Current.CancellationToken);
            store = await WorkspaceStore.OpenAsync(dataRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            var useCase = new OpenBookmark(browser);
            var opened = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenBookmarkStatus.Opened, opened.Status);
            Assert.Equal(originalContent, opened.Document?.Content);

            var wrongWorkspace = await useCase.ExecuteAsync(other, workspaceId.Value, savedReference, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenBookmarkStatus.WorkspaceMismatch, wrongWorkspace.Status);
            Assert.Null(wrongWorkspace.Document);

            await File.WriteAllTextAsync(sourceFile, changedContent, cancellationToken: TestContext.Current.CancellationToken);
            var changed = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenBookmarkStatus.Changed, changed.Status);
            Assert.Null(changed.Document);
            var unchangedReference = Assert.Single(await store.ListBookmarksAsync(workspaceId.Value, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(savedReference.Revision, unchangedReference.Revision);

            File.Delete(sourceFile);
            var missing = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenBookmarkStatus.Missing, missing.Status);
            Assert.Null(missing.Document);

            await store.DisableSourceAsync(grant.SourceId, cancellationToken: TestContext.Current.CancellationToken);
            var revoked = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenBookmarkStatus.Revoked, revoked.Status);
            Assert.Null(revoked.Document);
            Assert.Equal(savedReference.Revision,
                Assert.Single(await store.ListBookmarksAsync(workspaceId.Value, cancellationToken: TestContext.Current.CancellationToken)).Revision);
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task IncompleteBookmarkListingWithoutTargetIsUnavailableAndNeverMissing()
    {
        var workspaceRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, workspaceId, cancellationToken: TestContext.Current.CancellationToken);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root, cancellationToken: TestContext.Current.CancellationToken);
            const string content = "synthetic bookmark target";
            var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
            Assert.True(BookmarkReference.TryCreate(workspaceId, grant.SourceId, "target.md", revision, out var reference));
            Assert.Equal(BookmarkSaveStatus.Saved, await store.SaveBookmarkAsync(reference!, cancellationToken: TestContext.Current.CancellationToken));
            var browserFixture = new IncompleteBookmarkBrowser(sourceRoot);
            var opener = new OpenBookmark(new BrowseSourceDocuments(browserFixture));

            var noTarget = await opener.ExecuteAsync(store, workspaceId.Value, reference!, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenBookmarkStatus.Unavailable, noTarget.Status);
            Assert.Null(noTarget.Document);
            Assert.Equal(1, browserFixture.ListCalls);
            Assert.Equal(0, browserFixture.OpenCalls);

            browserFixture.IncludeTarget = true;
            var targetPresent = await opener.ExecuteAsync(store, workspaceId.Value, reference!, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenBookmarkStatus.Opened, targetPresent.Status);
            Assert.Equal(content, targetPresent.Document?.Content);
            Assert.Equal(3, browserFixture.ListCalls);
            Assert.Equal(1, browserFixture.OpenCalls);
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task OpenSearchHitUsesRealSqliteRevisionAndExistingReconciliationForChangedContent()
    {
        var workspaceRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            const string originalContent = "revision-bound SQLite needle original";
            const string changedContent = "revision-bound SQLite needle changed";
            var nestedRoot = Path.Combine(sourceRoot, "nested");
            Directory.CreateDirectory(nestedRoot);
            var sourceFile = Path.Combine(nestedRoot, "note.md");
            await File.WriteAllTextAsync(sourceFile, originalContent, cancellationToken: TestContext.Current.CancellationToken);
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, id, cancellationToken: TestContext.Current.CancellationToken);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root, cancellationToken: TestContext.Current.CancellationToken);
            var scanner = new MarkdownSourceScanner();
            await store.IndexCompleteSourceAsync(grant.SourceId, await scanner.ScanAsync(grant.Root, cancellationToken: TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);

            var hit = Assert.Single(await store.SearchAsync(id.Value, "revision bound SQLite needle", 10,
                [grant.SourceId], CancellationToken.None));
            Assert.Equal(Path.Combine("nested", "note.md"), hit.RelativePath);
            Assert.Equal(DocumentRevision.Compute(originalContent), hit.Revision);
            var opened = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
            Assert.Equal(originalContent, opened.Document?.Content);
            Assert.Equal("nested/note.md", opened.OpenedDocumentIdentity?.RelativePath);

            await File.WriteAllTextAsync(sourceFile, changedContent, cancellationToken: TestContext.Current.CancellationToken);
            var stale = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit, [grant], cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(OpenSearchHitDisposition.Stale, stale.Disposition);
            Assert.Null(stale.Document);
            Assert.Null(stale.Scan);
            Assert.Single(await store.SearchAsync(id.Value, "original", 10, [grant.SourceId], CancellationToken.None));

            var reconciled = await new ReconcileSource(scanner).ExecuteAsync(store, id.Value, grant, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(SourceReconciliationDisposition.Indexed, reconciled.Disposition);
            var refreshedHit = Assert.Single(await store.SearchAsync(id.Value, "changed", 10,
                [grant.SourceId], CancellationToken.None));
            Assert.Equal(DocumentRevision.Compute(changedContent), refreshedHit.Revision);
            Assert.Empty(await store.SearchAsync(id.Value, "original", 10, [grant.SourceId], CancellationToken.None));
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task TwoWorkspacesStaySeparateAcrossReopenAndIndexRebuild()
    {
        var root = NewRoot();
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, firstId, cancellationToken: TestContext.Current.CancellationToken);
            var second = await WorkspaceStore.OpenAsync(root, secondId, cancellationToken: TestContext.Current.CancellationToken);
            await first.SetAsync("profile", "alpha", cancellationToken: TestContext.Current.CancellationToken);
            await second.SetAsync("profile", "beta", cancellationToken: TestContext.Current.CancellationToken);
            await first.SetIndexEntryAsync("note", "derived-alpha", cancellationToken: TestContext.Current.CancellationToken);

            first = await WorkspaceStore.OpenAsync(root, firstId, cancellationToken: TestContext.Current.CancellationToken);
            second = await WorkspaceStore.OpenAsync(root, secondId, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("alpha", await first.GetAsync("profile", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal("beta", await second.GetAsync("profile", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Null(await second.GetIndexEntryAsync("note", cancellationToken: TestContext.Current.CancellationToken));
            await first.RebuildIndexAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal("alpha", await first.GetAsync("profile", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Null(await first.GetIndexEntryAsync("note", cancellationToken: TestContext.Current.CancellationToken));
            Assert.True(File.Exists(Path.Combine(root, firstId.Value, "workspace.sqlite")));
            Assert.True(File.Exists(Path.Combine(root, firstId.Value, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ActiveGrantReadUsesOnlyEnabledRowsWhileGrantHistoryRetainsDisabledRows()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);
            var disabledId = Guid.NewGuid().ToString("N");
            var activeId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(disabledId, Path.Combine(root, "revoked"), cancellationToken: TestContext.Current.CancellationToken);
            await store.DisableSourceAsync(disabledId, cancellationToken: TestContext.Current.CancellationToken);
            await store.GrantSourceAsync(activeId, Path.Combine(root, "active"), cancellationToken: TestContext.Current.CancellationToken);

            var enabled = await store.ReadEnabledGrantsForTestAsync(cancellationToken: TestContext.Current.CancellationToken);
            var allGrants = await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, CancellationToken.None);

            Assert.Equal(activeId, Assert.Single(enabled).SourceId);
            Assert.Equal(new[] { disabledId, activeId }.Order(StringComparer.Ordinal),
                allGrants.Select(grant => grant.SourceId));
            Assert.False(Assert.Single(allGrants, grant => grant.SourceId == disabledId).IsEnabled);
            Assert.True(Assert.Single(allGrants, grant => grant.SourceId == activeId).IsEnabled);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspaceStateSurvivesFreshTestHostProcess()
    {
        var inheritedRoot = Environment.GetEnvironmentVariable("MAIKSB_PROCESS_STORE_ROOT");
        if (inheritedRoot is not null)
        {
            var inheritedId = WorkspaceId.Parse(Environment.GetEnvironmentVariable("MAIKSB_PROCESS_WORKSPACE_ID")!);
            var childStore = await WorkspaceStore.OpenAsync(inheritedRoot, inheritedId, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal("written-by-parent-process", await childStore.GetAsync("process-restart", cancellationToken: TestContext.Current.CancellationToken));
            var childBookmarks = await childStore.ListBookmarksAsync(inheritedId.Value, cancellationToken: TestContext.Current.CancellationToken);
            var childBookmark = Assert.Single(childBookmarks);
            Assert.Equal(Environment.GetEnvironmentVariable("MAIKSB_PROCESS_BOOKMARK_SOURCE"), childBookmark.SourceId);
            Assert.Equal(Environment.GetEnvironmentVariable("MAIKSB_PROCESS_BOOKMARK_PATH"), childBookmark.RelativePath);
            Assert.Equal(Environment.GetEnvironmentVariable("MAIKSB_PROCESS_BOOKMARK_REVISION"), childBookmark.Revision);
            return;
        }

        var root = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);
            await store.SetAsync("process-restart", "written-by-parent-process", cancellationToken: TestContext.Current.CancellationToken);
            Directory.CreateDirectory(sourceRoot);
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "restart.md"), "fresh process bookmark record", cancellationToken: TestContext.Current.CancellationToken);
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, sourceRoot, cancellationToken: TestContext.Current.CancellationToken);
            var scanner = new MarkdownSourceScanner();
            await store.IndexCompleteSourceAsync(sourceId, await scanner.ScanAsync(sourceRoot, cancellationToken: TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);
            var hit = Assert.Single(await store.SearchAsync(id.Value, "fresh process bookmark", 10,
                [sourceId], CancellationToken.None));
            var opened = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit,
                [new(sourceId, sourceRoot, true)], cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(BookmarkReference.TryCapture(opened.OpenedDocumentIdentity, out var reference));
            Assert.Equal(BookmarkSaveStatus.Saved, await store.SaveBookmarkAsync(reference!, cancellationToken: TestContext.Current.CancellationToken));

            var projectPath = FindTestProjectPath();
            var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add(projectPath);
            startInfo.ArgumentList.Add("--configuration");
            startInfo.ArgumentList.Add("Release");
            startInfo.ArgumentList.Add("--no-build");
            startInfo.ArgumentList.Add("--no-restore");
            startInfo.ArgumentList.Add("--filter");
            startInfo.ArgumentList.Add("FullyQualifiedName=MaiksB.Studio.Tests.WorkspaceStoreTests.WorkspaceStateSurvivesFreshTestHostProcess");
            startInfo.Environment["MAIKSB_PROCESS_STORE_ROOT"] = root;
            startInfo.Environment["MAIKSB_PROCESS_WORKSPACE_ID"] = id.Value;
            startInfo.Environment["MAIKSB_PROCESS_BOOKMARK_SOURCE"] = reference!.SourceId;
            startInfo.Environment["MAIKSB_PROCESS_BOOKMARK_PATH"] = reference.RelativePath;
            startInfo.Environment["MAIKSB_PROCESS_BOOKMARK_REVISION"] = reference.Revision;

            using var process = Process.Start(startInfo)!;
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken: TestContext.Current.CancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken: TestContext.Current.CancellationToken);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            var output = await outputTask;
            var error = await errorTask;
            Assert.True(process.ExitCode == 0, $"Child test host exited {process.ExitCode}.\n{output}\n{error}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData("workspace.sqlite")]
    [InlineData("index.sqlite")]
    [Trait("Suite", "Integration")]
    public async Task NewerSchemaIsRejectedWithoutChangingDatabaseBytes(string fileName)
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, fileName);
            using (var connection = SqliteTestConnectionFactory.Open(path))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE future_data(secret TEXT); PRAGMA user_version = 42;";
                command.ExecuteNonQuery();
            }
            var before = await File.ReadAllBytesAsync(path, cancellationToken: TestContext.Current.CancellationToken);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("Schema 42", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(path, cancellationToken: TestContext.Current.CancellationToken));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SwappedDatabaseRolesAreRejectedOnOpenAndEveryAccessWithoutChangingBytes()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);
            await store.SetAsync("authoritative", "keep", cancellationToken: TestContext.Current.CancellationToken);
            await store.SetIndexEntryAsync("derived", "rebuildable", cancellationToken: TestContext.Current.CancellationToken);
            var directory = Path.Combine(root, id.Value);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            var workspaceBytes = await File.ReadAllBytesAsync(workspacePath, cancellationToken: TestContext.Current.CancellationToken);
            var indexBytes = await File.ReadAllBytesAsync(indexPath, cancellationToken: TestContext.Current.CancellationToken);
            var temporaryPath = Path.Combine(directory, "swap.tmp");
            File.Move(workspacePath, temporaryPath);
            File.Move(indexPath, workspacePath);
            File.Move(temporaryPath, indexPath);

            var openError = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Contains("Rolle", openError.Message);
            var accessError = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => store.GetAsync("authoritative", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Contains("Rolle", accessError.Message);
            Assert.Equal(indexBytes, await File.ReadAllBytesAsync(workspacePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(workspaceBytes, await File.ReadAllBytesAsync(indexPath, cancellationToken: TestContext.Current.CancellationToken));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("workspace.sqlite", "index.sqlite")]
    [InlineData("index.sqlite", "workspace.sqlite")]
    [Trait("Suite", "Integration")]
    public async Task ForeignUnmarkedSqliteFileIsRejectedWithoutMutationOrCounterpartCreation(
        string existingFileName, string missingFileName)
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, existingFileName);
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE user_data(secret TEXT); INSERT INTO user_data VALUES('preserve'); PRAGMA user_version = 0;";
                command.ExecuteNonQuery();
            }
            var before = await File.ReadAllBytesAsync(workspacePath, cancellationToken: TestContext.Current.CancellationToken);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("eigene Tabellen", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(workspacePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(directory, missingFileName)));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MalformedExistingFileIsRejectedWithoutMutationOrCounterpartCreation()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var bytes = "not a SQLite database"u8.ToArray();
            await File.WriteAllBytesAsync(workspacePath, bytes, cancellationToken: TestContext.Current.CancellationToken);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("SQLite", error.Message);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(workspacePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(directory, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CorruptWorkspaceRoleMetadataIsRejectedWithoutMutation()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL, kind TEXT NOT NULL); " +
                                      "CREATE TABLE workspace_values(key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); " +
                                      "INSERT INTO workspace_identity(id, kind) VALUES($id, 'unknown-role'); " +
                                      "PRAGMA user_version = 2;";
                command.Parameters.AddWithValue("$id", id.Value);
                command.ExecuteNonQuery();
            }
            var before = await File.ReadAllBytesAsync(workspacePath, cancellationToken: TestContext.Current.CancellationToken);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("unknown-role", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(workspacePath, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(directory, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RecognizedVersionOneWorkspaceMigratesWithoutLosingValues()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL); " +
                                      "CREATE TABLE workspace_values(key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); " +
                                      "INSERT INTO workspace_identity(id) VALUES($id); " +
                                      "INSERT INTO workspace_values(key, value) VALUES('kept', 'existing-value'); " +
                                      "PRAGMA user_version = 1;";
                command.Parameters.AddWithValue("$id", id.Value);
                command.ExecuteNonQuery();
            }

            var store = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("existing-value", await store.GetAsync("kept", cancellationToken: TestContext.Current.CancellationToken));
            using var migrated = SqliteTestConnectionFactory.Open(workspacePath, SqliteOpenMode.ReadOnly);
            using var version = migrated.CreateCommand();
            version.CommandText = "PRAGMA user_version;";
            Assert.Equal(4L, (long)version.ExecuteScalar()!);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task TransactionFailureRollsBackEveryWrite()
    {
        var root = NewRoot();
        try
        {
            var store = await WorkspaceStore.OpenAsync(root, WorkspaceId.Create(), cancellationToken: TestContext.Current.CancellationToken);
            await store.SetAsync("stable", "before", cancellationToken: TestContext.Current.CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteAsync(session =>
            {
                session.Set("stable", "after");
                session.Set("partial", "must rollback");
                throw new InvalidOperationException("synthetic failure");
            }, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal("before", await store.GetAsync("stable", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Null(await store.GetAsync("partial", cancellationToken: TestContext.Current.CancellationToken));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task IndependentConnectionsPreserveEverySuccessfulWriteUnderConcurrentLoad()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);
            var second = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);
            var writes = Enumerable.Range(0, 32).Select(async i =>
            {
                try
                {
                    await (i % 2 == 0 ? first : second).SetAsync($"key-{i}", $"value-{i}");
                    return (Index: i, Busy: false);
                }
                catch (Exception error) when (TestSqliteBusyClassification.IsConfirmedBusy(error))
                {
                    return (Index: i, Busy: true);
                }
            });
            var outcomes = await Task.WhenAll(writes);
            Assert.Equal(32, outcomes.Length);
            Assert.Contains(outcomes, outcome => !outcome.Busy);

            foreach (var outcome in outcomes)
            {
                var expected = outcome.Busy ? null : $"value-{outcome.Index}";
                Assert.Equal(expected, await first.GetAsync($"key-{outcome.Index}", cancellationToken: TestContext.Current.CancellationToken));
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task LockedDatabaseStopsWaitingWithinConfiguredBusyBound()
    {
        var root = NewRoot();
        try
        {
            var store = await WorkspaceStore.OpenAsync(root, WorkspaceId.Create(), cancellationToken: TestContext.Current.CancellationToken);
            await store.SetAsync("locked", "initial", cancellationToken: TestContext.Current.CancellationToken);
            using var locker = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath);
            using var transaction = locker.BeginTransaction(deferred: false);
            using (var command = locker.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE workspace_values SET value = 'held' WHERE key = 'locked';";
                command.ExecuteNonQuery();
            }

            using (var version = locker.CreateCommand())
            {
                version.CommandText = "SELECT sqlite_version();";
                Assert.Equal("3.53.3", version.ExecuteScalar());
            }

            var timer = Stopwatch.StartNew();
            var error = await Assert.ThrowsAsync<SqliteException>(() => store.SetAsync("blocked", "value", cancellationToken: TestContext.Current.CancellationToken));
            timer.Stop();

            Assert.Equal(5, error.SqliteErrorCode);
            Assert.Equal(5, error.SqliteExtendedErrorCode);
            Assert.InRange(timer.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
            Assert.Equal("initial", await store.GetAsync("locked", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Null(await store.GetAsync("blocked", cancellationToken: TestContext.Current.CancellationToken));
            transaction.Rollback();

            await store.SetAsync("blocked", "after-release", cancellationToken: TestContext.Current.CancellationToken);
            var reopened = await WorkspaceStore.OpenAsync(root, WorkspaceId.Parse(store.Id), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal("initial", await reopened.GetAsync("locked", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal("after-release", await reopened.GetAsync("blocked", cancellationToken: TestContext.Current.CancellationToken));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspaceIdentityMismatchIsRejected()
    {
        var root = NewRoot();
        try
        {
            var originalId = WorkspaceId.Create();
            var original = await WorkspaceStore.OpenAsync(root, originalId, cancellationToken: TestContext.Current.CancellationToken);
            var otherDirectory = Path.Combine(root, WorkspaceId.Create().Value);
            Directory.CreateDirectory(otherDirectory);
            File.Copy(original.WorkspaceFilePath, Path.Combine(otherDirectory, "workspace.sqlite"));

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                WorkspaceStore.OpenAsync(root, WorkspaceId.Parse(Path.GetFileName(otherDirectory)), cancellationToken: TestContext.Current.CancellationToken));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class IncompleteBookmarkBrowser(string root) : IMarkdownSourceBrowser
    {
        public bool IncludeTarget { get; set; }
        public int ListCalls { get; private set; }
        public int OpenCalls { get; private set; }
        public Task<MarkdownDocumentListResult> ListAsync(string _, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ListCalls++;
            IReadOnlyList<MarkdownDocumentCandidate> candidates = IncludeTarget
                ? [new MarkdownDocumentCandidate("target.md", 25)] : Array.Empty<MarkdownDocumentCandidate>();
            return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Incomplete, candidates, "file-count-limit", root));
        }
        public Task<MarkdownDocument?> OpenAsync(string _, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenCalls++;
            return Task.FromResult<MarkdownDocument?>(new MarkdownDocument(candidate.RelativePath, "synthetic bookmark target"));
        }
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-workspace-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        var fullPath = Path.GetFullPath(path);
        var current = Path.GetPathRoot(fullPath)!;
        foreach (var component in Path.GetRelativePath(current, fullPath)
                     .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(current, component);
            var entry = new DirectoryInfo(candidate);
            current = entry.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? candidate;
        }
        return current;
    }

    private static string FindTestProjectPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var projectPath = Path.Combine(directory.FullName, "MaiksB.Studio.Tests.csproj");
            if (File.Exists(projectPath)) return projectPath;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Das Testprojekt wurde im Buildpfad nicht gefunden.");
    }
}
