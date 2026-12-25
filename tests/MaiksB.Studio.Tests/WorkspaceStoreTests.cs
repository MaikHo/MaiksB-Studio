using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Sources;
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
    public async Task ResearchExperimentsPersistInTheirWorkspaceAndRehydrateWithTheStoredId()
    {
        var dataRoot = NewRoot();
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var firstStore = await WorkspaceStore.OpenAsync(dataRoot, firstId);
            var secondStore = await WorkspaceStore.OpenAsync(dataRoot, secondId);
            var firstCapability = (IWorkspaceResearchExperimentStore)firstStore;
            var secondCapability = (IWorkspaceResearchExperimentStore)secondStore;
            var operations = new ResearchExperimentOperations();

            await firstStore.SetAsync("profile", "schema-eight-value");
            var note = WorkspaceNote.Create("schema-eight-note");
            var learningPath = WorkspaceLearningPath.Create("schema-eight-learning-path");
            await firstStore.CreateNoteAsync(note);
            await firstStore.CreateLearningPathAsync(learningPath);
            var sourceId = Guid.NewGuid().ToString("N");
            await firstStore.GrantSourceAsync(sourceId, Path.Combine(dataRoot, "synthetic-source"));
            var experiment = CreateResearchExperiment();

            var created = await operations.CreateAsync(firstId, firstCapability, experiment);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, created.Status);
            Assert.Equal(experiment.Id, created.Experiment?.Id);
            Assert.Equal(9, ReadSchemaVersion(firstStore.WorkspaceFilePath));

            firstStore = await WorkspaceStore.OpenAsync(dataRoot, firstId);
            firstCapability = (IWorkspaceResearchExperimentStore)firstStore;
            var read = await operations.GetAsync(firstId, firstCapability, experiment.Id);
            var reopened = Assert.IsType<ResearchExperiment>(read.Experiment);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, read.Status);
            AssertResearchExperimentEqual(experiment, reopened);
            AssertResearchExperimentEqual(experiment, Assert.Single(await firstCapability.ListResearchExperimentsAsync()));
            Assert.Equal("schema-eight-value", await firstStore.GetAsync("profile"));
            Assert.Equal(note, await firstStore.GetNoteAsync(note.Id));
            Assert.Equal(learningPath, await firstStore.GetLearningPathAsync(learningPath.Id));
            Assert.Contains(await firstStore.ReadEnabledGrantsForTestAsync(), grant => grant.SourceId == sourceId && grant.IsEnabled);
            Assert.Equal(9, ReadSchemaVersion(firstStore.WorkspaceFilePath));

            Assert.Empty(await secondCapability.ListResearchExperimentsAsync());
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.GetAsync(firstId, firstCapability, Guid.NewGuid().ToString("N"))).Status);
            var wrongWorkspace = await operations.GetAsync(secondId, firstCapability, experiment.Id);
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch, wrongWorkspace.Status);
            Assert.Null(wrongWorkspace.Experiment);

            SetStoredResearchExperimentJson(firstStore.WorkspaceFilePath, experiment.Id,
                SerializeStoredResearchExperiment(experiment, includeKind: false));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () =>
                await firstCapability.GetResearchExperimentAsync(experiment.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () =>
                await firstCapability.ListResearchExperimentsAsync());
            SetStoredResearchExperimentJson(firstStore.WorkspaceFilePath, experiment.Id,
                SerializeStoredResearchExperiment(experiment, includeKind: true, kindValue: null));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () =>
                await firstCapability.GetResearchExperimentAsync(experiment.Id));
            SetStoredResearchExperimentJson(firstStore.WorkspaceFilePath, experiment.Id,
                SerializeStoredResearchExperiment(experiment, includeKind: true, kindValue: 99));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () =>
                await firstCapability.GetResearchExperimentAsync(experiment.Id));

            SetStoredResearchExperimentJson(firstStore.WorkspaceFilePath, experiment.Id,
                SerializeStoredResearchExperiment(experiment, includeKind: true,
                    kindValue: (int)ResearchExperimentKind.Example));
            var example = Assert.IsType<ResearchExperiment>(
                await firstCapability.GetResearchExperimentAsync(experiment.Id));
            Assert.Equal(ResearchExperimentKind.Example, example.Kind);
            Assert.Equal(experiment.Id, example.Id);
            Assert.Equal(experiment.Question, example.Question);
            Assert.Equal(experiment.Setup, example.Setup);
            Assert.Equal(experiment.SoftwareVersion, example.SoftwareVersion);
            Assert.Equal(experiment.DataVersion, example.DataVersion);
            Assert.Equal(experiment.ReproductionSteps, example.ReproductionSteps);
            Assert.Equal(experiment.SourceReferences, example.SourceReferences);
            Assert.Equal(experiment.Measures, example.Measures);

            SetStoredResearchExperimentJson(firstStore.WorkspaceFilePath, experiment.Id, "{");
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () =>
                await firstCapability.GetResearchExperimentAsync(experiment.Id));
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SearchHitOpenProducesBacklinksOnlyFromItsCurrentCompleteRevisionAndWorkspace()
    {
        var workspaceRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            var guide = Path.Combine(sourceRoot, "guide");
            var notes = Path.Combine(sourceRoot, "notes");
            Directory.CreateDirectory(guide);
            Directory.CreateDirectory(notes);
            const string targetContent = "Backlink target unique phrase\n\n[return](../notes/origin.md) [self](target.md)";
            const string originContent = "[go to target](../guide/target.md) [again](../guide/target.md) and [missing](../guide/missing.md)\n\n[external](https://example.invalid) ![image](../guide/target.md)\n\n```md\n[code](../guide/target.md)\n```";
            await File.WriteAllTextAsync(Path.Combine(guide, "target.md"), targetContent);
            await File.WriteAllTextAsync(Path.Combine(notes, "origin.md"), originContent);

            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, workspaceId);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root);
            var scanner = new MarkdownSourceScanner();
            await store.IndexCompleteSourceAsync(grant.SourceId, await scanner.ScanAsync(grant.Root));

            var hit = Assert.Single(await store.SearchAsync(workspaceId.Value, "backlink target unique phrase", 10,
                [grant.SourceId], CancellationToken.None));
            var opened = await new OpenSearchHit(scanner).ExecuteAsync(store, workspaceId.Value, hit, [grant]);
            Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
            var scan = Assert.IsType<MarkdownScanResult>(opened.Scan);
            var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
            var authorizedGrant = Assert.IsType<SourceGrant>(opened.Grant);

            var backlink = Assert.Single(MarkdownBacklinkFinder.Find(scan, workspaceId.Value, authorizedGrant, identity));
            Assert.Equal("notes/origin.md", backlink.RelativePath);
            Assert.Equal(DocumentRevision.Compute(originContent), backlink.Revision);
            var graph = MarkdownExplicitLinkGraphFinder.Find(scan, workspaceId.Value, authorizedGrant, identity);
            Assert.True(graph.IsComplete);
            Assert.Equal(new[] { "guide/target.md", "notes/origin.md" }, graph.Nodes.Select(node => node.RelativePath));
            Assert.Collection(graph.Edges,
                edge => Assert.Equal(new MarkdownGraphEdge("guide/target.md", "guide/target.md", 1), edge),
                edge => Assert.Equal(new MarkdownGraphEdge("guide/target.md", "notes/origin.md", 1), edge),
                edge => Assert.Equal(new MarkdownGraphEdge("notes/origin.md", "guide/target.md", 2), edge));
            Assert.False(MarkdownExplicitLinkGraphFinder.Find(scan with { Status = ScanStatus.Incomplete },
                workspaceId.Value, authorizedGrant, identity).IsComplete);
            Assert.Empty(MarkdownExplicitLinkGraphFinder.Find(scan, WorkspaceId.Create().Value, authorizedGrant, identity).Edges);
            Assert.Empty(MarkdownExplicitLinkGraphFinder.Find(scan, workspaceId.Value,
                authorizedGrant with { IsEnabled = false }, identity).Edges);
            Assert.False(MarkdownExplicitLinkGraphFinder.Find(scan, workspaceId.Value,
                authorizedGrant with { SourceId = Guid.NewGuid().ToString("N") }, identity).IsComplete);
            var changedRevisionScan = scan with
            {
                Documents = scan.Documents.Select(document => document.RelativePath.EndsWith("target.md", StringComparison.Ordinal)
                    ? document with { Content = document.Content + " changed" } : document).ToArray()
            };
            Assert.False(MarkdownExplicitLinkGraphFinder.Find(changedRevisionScan, workspaceId.Value,
                authorizedGrant, identity).IsComplete);
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                Assert.Throws<OperationCanceledException>(() => MarkdownExplicitLinkGraphFinder.Find(
                    scan, workspaceId.Value, authorizedGrant, identity, cancelled.Token));
            }
            var crowdedScan = scan with
            {
                Documents = scan.Documents.Concat(Enumerable.Range(0, 300).Select(index =>
                    new MarkdownDocument($"crowd/{index:D3}.md", "[selected](../guide/target.md)"))).ToArray()
            };
            var crowded = MarkdownExplicitLinkGraphFinder.Find(crowdedScan, workspaceId.Value, authorizedGrant, identity);
            var crowdedAgain = MarkdownExplicitLinkGraphFinder.Find(crowdedScan, workspaceId.Value, authorizedGrant, identity);
            Assert.False(crowded.IsComplete);
            Assert.True(crowded.Nodes.Count <= MarkdownExplicitLinkGraphFinder.MaxNodes);
            Assert.True(crowded.Edges.Count <= MarkdownExplicitLinkGraphFinder.MaxEdges);
            Assert.Contains(crowded.Nodes, node => node.RelativePath == identity.RelativePath);
            Assert.Equal(crowded.Nodes, crowdedAgain.Nodes);
            Assert.Equal(crowded.Edges, crowdedAgain.Edges);
            Assert.Equal(crowded.IsComplete, crowdedAgain.IsComplete);
            var nativeSeparatorScan = scan with
            {
                Documents = scan.Documents.Select(document => document with
                {
                    RelativePath = document.RelativePath.Replace('/', Path.DirectorySeparatorChar)
                }).ToArray()
            };
            Assert.Equal(backlink, Assert.Single(MarkdownBacklinkFinder.Find(nativeSeparatorScan,
                workspaceId.Value, authorizedGrant, identity)));
            var candidates = scan.Documents
                .Where(document => SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out _))
                .Select(document =>
                {
                    SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var canonicalPath);
                    return new MarkdownDocumentCandidate(canonicalPath, Encoding.UTF8.GetByteCount(document.Content));
                }).ToArray();
            Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("notes/origin.md", "../guide/missing.md", candidates));
            var targetCandidate = Assert.Single(candidates, candidate => candidate.RelativePath == identity.RelativePath);
            Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("notes/origin.md", "../guide/target.md",
                candidates.Append(targetCandidate).ToArray()));

            Assert.Empty(MarkdownBacklinkFinder.Find(scan with { Status = ScanStatus.Incomplete },
                workspaceId.Value, authorizedGrant, identity));
            Assert.Empty(MarkdownBacklinkFinder.Find(scan, WorkspaceId.Create().Value, authorizedGrant, identity));
            var targetDocument = Assert.Single(scan.Documents, document =>
                SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var canonicalPath) &&
                canonicalPath == identity.RelativePath);
            var ambiguous = scan with { Documents = scan.Documents.Concat([targetDocument]).ToArray() };
            Assert.Empty(MarkdownBacklinkFinder.Find(ambiguous, workspaceId.Value, authorizedGrant, identity));
            Assert.False(MarkdownExplicitLinkGraphFinder.Find(ambiguous, workspaceId.Value, authorizedGrant, identity).IsComplete);

            var ambiguousOriginGraphScan = scan with
            {
                Documents = scan.Documents.Concat([
                    new MarkdownDocument("notes/origin.md", "[first candidate](../guide/target.md)"),
                    new MarkdownDocument("notes/valid.md", "[valid neighbor](../guide/target.md)"),
                    new MarkdownDocument("notes/origin.md", "[different second candidate](../guide/target.md)")
                ]).ToArray()
            };
            var unambiguousBacklink = Assert.Single(MarkdownBacklinkFinder.Find(ambiguousOriginGraphScan,
                workspaceId.Value, authorizedGrant, identity));
            Assert.Equal("notes/valid.md", unambiguousBacklink.RelativePath);
            Assert.Equal(DocumentRevision.Compute("[valid neighbor](../guide/target.md)"), unambiguousBacklink.Revision);
            var ambiguousOriginGraph = MarkdownExplicitLinkGraphFinder.Find(ambiguousOriginGraphScan,
                workspaceId.Value, authorizedGrant, identity);
            Assert.False(ambiguousOriginGraph.IsComplete);
            var ambiguousOriginNodePaths = ambiguousOriginGraph.Nodes.Select(node => node.RelativePath).ToHashSet(StringComparer.Ordinal);
            Assert.All(ambiguousOriginGraph.Edges, edge =>
            {
                Assert.Contains(edge.FromPath, ambiguousOriginNodePaths);
                Assert.Contains(edge.ToPath, ambiguousOriginNodePaths);
                Assert.NotEqual("notes/origin.md", edge.FromPath);
            });
            Assert.Contains(ambiguousOriginGraph.Edges, edge =>
                edge.FromPath == "notes/valid.md" && edge.ToPath == identity.RelativePath && edge.LinkCount == 1);

            // Rebuilding the FTS index must not retain an old backlink projection or its revision.
            await File.WriteAllTextAsync(Path.Combine(notes, "origin.md"), "No outgoing link anymore.");
            const string replacementContent = "[new neighbor](../guide/target.md)";
            await File.WriteAllTextAsync(Path.Combine(notes, "replacement.md"), replacementContent);
            await store.IndexCompleteSourceAsync(grant.SourceId, await scanner.ScanAsync(grant.Root));
            var rebuiltHit = Assert.Single(await store.SearchAsync(workspaceId.Value,
                "backlink target unique phrase", 10, [grant.SourceId], CancellationToken.None));
            var rebuilt = await new OpenSearchHit(scanner).ExecuteAsync(store, workspaceId.Value, rebuiltHit, [grant]);
            Assert.Equal(OpenSearchHitDisposition.Opened, rebuilt.Disposition);
            var rebuiltBacklink = Assert.Single(MarkdownBacklinkFinder.Find(
                Assert.IsType<MarkdownScanResult>(rebuilt.Scan), workspaceId.Value,
                Assert.IsType<SourceGrant>(rebuilt.Grant), Assert.IsType<OpenedSourceDocumentIdentity>(rebuilt.OpenedDocumentIdentity)));
            Assert.Equal("notes/replacement.md", rebuiltBacklink.RelativePath);
            Assert.Equal(DocumentRevision.Compute(replacementContent), rebuiltBacklink.Revision);
            await store.DisableSourceAsync(grant.SourceId);
            var revoked = await new OpenSearchHit(scanner).ExecuteAsync(store, workspaceId.Value, rebuiltHit, [grant]);
            Assert.Equal(OpenSearchHitDisposition.NotAuthorized, revoked.Disposition);
            Assert.Null(revoked.Scan);
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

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
            await File.WriteAllTextAsync(Path.Combine(firstSourceRoot, relativePath), "source one bookmark needle");
            await File.WriteAllTextAsync(Path.Combine(secondSourceRoot, relativePath), "source two bookmark needle");

            var workspaceId = WorkspaceId.Create();
            var otherWorkspaceId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var other = await WorkspaceStore.OpenAsync(dataRoot, otherWorkspaceId);
            var firstSourceId = Guid.NewGuid().ToString("N");
            var secondSourceId = Guid.NewGuid().ToString("N");
            await first.GrantSourceAsync(firstSourceId, firstSourceRoot);
            await first.GrantSourceAsync(secondSourceId, secondSourceRoot);

            var scanner = new MarkdownSourceScanner();
            await first.IndexCompleteSourceAsync(firstSourceId, await scanner.ScanAsync(firstSourceRoot));
            await first.IndexCompleteSourceAsync(secondSourceId, await scanner.ScanAsync(secondSourceRoot));
            var firstHit = Assert.Single(await first.SearchAsync(workspaceId.Value, "source one bookmark needle", 10,
                [firstSourceId], CancellationToken.None));
            var secondHit = Assert.Single(await first.SearchAsync(workspaceId.Value, "source two bookmark needle", 10,
                [secondSourceId], CancellationToken.None));
            var firstOpened = await new OpenSearchHit(scanner).ExecuteAsync(first, workspaceId.Value, firstHit, [new(firstSourceId, firstSourceRoot, true)]);
            var secondOpened = await new OpenSearchHit(scanner).ExecuteAsync(first, workspaceId.Value, secondHit, [new(secondSourceId, secondSourceRoot, true)]);
            Assert.True(BookmarkReference.TryCapture(firstOpened.OpenedDocumentIdentity, out var firstReference));
            Assert.True(BookmarkReference.TryCapture(secondOpened.OpenedDocumentIdentity, out var secondReference));
            var operations = new BookmarkOperations();

            Assert.Equal(BookmarkSaveStatus.Saved, await operations.AddAsync(workspaceId, first, firstReference!));
            Assert.Equal(BookmarkSaveStatus.Saved, await operations.AddAsync(workspaceId, first, secondReference!));
            Assert.Equal(BookmarkSaveStatus.WorkspaceMismatch, await operations.AddAsync(otherWorkspaceId, other, firstReference!));
            Assert.Equal(BookmarkListStatus.WorkspaceMismatch,
                (await operations.ListAsync(workspaceId, other)).Status);
            Assert.Empty((await operations.ListAsync(otherWorkspaceId, other)).Bookmarks);

            await first.RebuildIndexAsync();
            Assert.Equal(2, (await operations.ListAsync(workspaceId, first)).Bookmarks.Count);
            first = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var reopened = await operations.ListAsync(workspaceId, first);
            Assert.Equal(BookmarkListStatus.Listed, reopened.Status);
            Assert.Equal(new[] { firstSourceId, secondSourceId }.Order(StringComparer.Ordinal),
                reopened.Bookmarks.Select(item => item.SourceId).Order(StringComparer.Ordinal));
            Assert.All(reopened.Bookmarks, item => Assert.Equal(relativePath, item.RelativePath));
            Assert.All(reopened.Bookmarks, item => Assert.Equal(workspaceId, item.WorkspaceId));

            await first.DisableSourceAsync(firstSourceId);
            Assert.Equal(BookmarkSaveStatus.SourceNotAuthorized, await operations.AddAsync(workspaceId, first, firstReference!));
            Assert.Equal(2, (await operations.ListAsync(workspaceId, first)).Bookmarks.Count);
            Assert.Equal(BookmarkRemoveStatus.Removed,
                await operations.RemoveAsync(workspaceId, first, firstSourceId, relativePath));
            Assert.Equal(BookmarkRemoveStatus.NotFound,
                await operations.RemoveAsync(workspaceId, first, firstSourceId, relativePath));
            Assert.Single((await operations.ListAsync(workspaceId, first)).Bookmarks);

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
            await File.WriteAllTextAsync(sourceFile, originalContent);

            var workspaceId = WorkspaceId.Create();
            var otherWorkspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var other = await WorkspaceStore.OpenAsync(dataRoot, otherWorkspaceId);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root);

            var browser = new BrowseSourceDocuments(new MarkdownSourceScanner());
            var listing = await browser.ListAsync(store, workspaceId.Value, grant, [grant]);
            Assert.Equal(BrowseSourceDisposition.Complete, listing.Disposition);
            var candidate = Assert.Single(listing.Candidates);
            Assert.Equal(relativePath, candidate.RelativePath);
            var firstOpen = await browser.OpenAsync(store, workspaceId.Value, grant, [grant], candidate);
            Assert.Equal(BrowseSourceDisposition.Complete, firstOpen.Disposition);
            Assert.True(BookmarkReference.TryCapture(firstOpen.OpenedDocumentIdentity, out var reference));
            var savedReference = reference!;
            Assert.Equal(BookmarkSaveStatus.Saved, await store.SaveBookmarkAsync(savedReference));

            // The saved reference survives rebuild; reopening performs no FTS query or index repair.
            await store.RebuildIndexAsync();
            store = await WorkspaceStore.OpenAsync(dataRoot, workspaceId);
            var useCase = new OpenBookmark(browser);
            var opened = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant]);
            Assert.Equal(OpenBookmarkStatus.Opened, opened.Status);
            Assert.Equal(originalContent, opened.Document?.Content);

            var wrongWorkspace = await useCase.ExecuteAsync(other, workspaceId.Value, savedReference, [grant]);
            Assert.Equal(OpenBookmarkStatus.WorkspaceMismatch, wrongWorkspace.Status);
            Assert.Null(wrongWorkspace.Document);

            await File.WriteAllTextAsync(sourceFile, changedContent);
            var changed = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant]);
            Assert.Equal(OpenBookmarkStatus.Changed, changed.Status);
            Assert.Null(changed.Document);
            var unchangedReference = Assert.Single(await store.ListBookmarksAsync(workspaceId.Value));
            Assert.Equal(savedReference.Revision, unchangedReference.Revision);

            File.Delete(sourceFile);
            var missing = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant]);
            Assert.Equal(OpenBookmarkStatus.Missing, missing.Status);
            Assert.Null(missing.Document);

            await store.DisableSourceAsync(grant.SourceId);
            var revoked = await useCase.ExecuteAsync(store, workspaceId.Value, savedReference, [grant]);
            Assert.Equal(OpenBookmarkStatus.Revoked, revoked.Status);
            Assert.Null(revoked.Document);
            Assert.Equal(savedReference.Revision,
                Assert.Single(await store.ListBookmarksAsync(workspaceId.Value)).Revision);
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
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, workspaceId);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root);
            const string content = "synthetic bookmark target";
            var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
            Assert.True(BookmarkReference.TryCreate(workspaceId, grant.SourceId, "target.md", revision, out var reference));
            Assert.Equal(BookmarkSaveStatus.Saved, await store.SaveBookmarkAsync(reference!));
            var browserFixture = new IncompleteBookmarkBrowser(sourceRoot);
            var opener = new OpenBookmark(new BrowseSourceDocuments(browserFixture));

            var noTarget = await opener.ExecuteAsync(store, workspaceId.Value, reference!, [grant]);
            Assert.Equal(OpenBookmarkStatus.Unavailable, noTarget.Status);
            Assert.Null(noTarget.Document);
            Assert.Equal(1, browserFixture.ListCalls);
            Assert.Equal(0, browserFixture.OpenCalls);

            browserFixture.IncludeTarget = true;
            var targetPresent = await opener.ExecuteAsync(store, workspaceId.Value, reference!, [grant]);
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
            await File.WriteAllTextAsync(sourceFile, originalContent);
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, id);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root);
            var scanner = new MarkdownSourceScanner();
            await store.IndexCompleteSourceAsync(grant.SourceId, await scanner.ScanAsync(grant.Root));

            var hit = Assert.Single(await store.SearchAsync(id.Value, "revision bound SQLite needle", 10,
                [grant.SourceId], CancellationToken.None));
            Assert.Equal(Path.Combine("nested", "note.md"), hit.RelativePath);
            Assert.Equal(DocumentRevision.Compute(originalContent), hit.Revision);
            var opened = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit, [grant]);
            Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
            Assert.Equal(originalContent, opened.Document?.Content);
            Assert.Equal("nested/note.md", opened.OpenedDocumentIdentity?.RelativePath);

            await File.WriteAllTextAsync(sourceFile, changedContent);
            var stale = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit, [grant]);
            Assert.Equal(OpenSearchHitDisposition.Stale, stale.Disposition);
            Assert.Null(stale.Document);
            Assert.Null(stale.Scan);
            Assert.Single(await store.SearchAsync(id.Value, "original", 10, [grant.SourceId], CancellationToken.None));

            var reconciled = await new ReconcileSource(scanner).ExecuteAsync(store, id.Value, grant);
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
            var first = await WorkspaceStore.OpenAsync(root, firstId);
            var second = await WorkspaceStore.OpenAsync(root, secondId);
            await first.SetAsync("profile", "alpha");
            await second.SetAsync("profile", "beta");
            await first.SetIndexEntryAsync("note", "derived-alpha");

            first = await WorkspaceStore.OpenAsync(root, firstId);
            second = await WorkspaceStore.OpenAsync(root, secondId);

            Assert.Equal("alpha", await first.GetAsync("profile"));
            Assert.Equal("beta", await second.GetAsync("profile"));
            Assert.Null(await second.GetIndexEntryAsync("note"));
            await first.RebuildIndexAsync();
            Assert.Equal("alpha", await first.GetAsync("profile"));
            Assert.Null(await first.GetIndexEntryAsync("note"));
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
            var store = await WorkspaceStore.OpenAsync(root, id);
            var disabledId = Guid.NewGuid().ToString("N");
            var activeId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(disabledId, Path.Combine(root, "revoked"));
            await store.DisableSourceAsync(disabledId);
            await store.GrantSourceAsync(activeId, Path.Combine(root, "active"));

            var enabled = await store.ReadEnabledGrantsForTestAsync();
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
            var childStore = await WorkspaceStore.OpenAsync(inheritedRoot, inheritedId);
            Assert.Equal("written-by-parent-process", await childStore.GetAsync("process-restart"));
            var childBookmarks = await childStore.ListBookmarksAsync(inheritedId.Value);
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
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("process-restart", "written-by-parent-process");
            Directory.CreateDirectory(sourceRoot);
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "restart.md"), "fresh process bookmark record");
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, sourceRoot);
            var scanner = new MarkdownSourceScanner();
            await store.IndexCompleteSourceAsync(sourceId, await scanner.ScanAsync(sourceRoot));
            var hit = Assert.Single(await store.SearchAsync(id.Value, "fresh process bookmark", 10,
                [sourceId], CancellationToken.None));
            var opened = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit,
                [new(sourceId, sourceRoot, true)]);
            Assert.True(BookmarkReference.TryCapture(opened.OpenedDocumentIdentity, out var reference));
            Assert.Equal(BookmarkSaveStatus.Saved, await store.SaveBookmarkAsync(reference!));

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
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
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
            var before = await File.ReadAllBytesAsync(path);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("Schema 42", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(path));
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
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("authoritative", "keep");
            await store.SetIndexEntryAsync("derived", "rebuildable");
            var directory = Path.Combine(root, id.Value);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            var workspaceBytes = await File.ReadAllBytesAsync(workspacePath);
            var indexBytes = await File.ReadAllBytesAsync(indexPath);
            var temporaryPath = Path.Combine(directory, "swap.tmp");
            File.Move(workspacePath, temporaryPath);
            File.Move(indexPath, workspacePath);
            File.Move(temporaryPath, indexPath);

            var openError = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));
            Assert.Contains("Rolle", openError.Message);
            var accessError = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => store.GetAsync("authoritative"));
            Assert.Contains("Rolle", accessError.Message);
            Assert.Equal(indexBytes, await File.ReadAllBytesAsync(workspacePath));
            Assert.Equal(workspaceBytes, await File.ReadAllBytesAsync(indexPath));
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
            var before = await File.ReadAllBytesAsync(workspacePath);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("eigene Tabellen", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(workspacePath));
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
            await File.WriteAllBytesAsync(workspacePath, bytes);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("SQLite", error.Message);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(workspacePath));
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
            var before = await File.ReadAllBytesAsync(workspacePath);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("unknown-role", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(workspacePath));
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

            var store = await WorkspaceStore.OpenAsync(root, id);

            Assert.Equal("existing-value", await store.GetAsync("kept"));
            using var migrated = SqliteTestConnectionFactory.Open(workspacePath, SqliteOpenMode.ReadOnly);
            using var version = migrated.CreateCommand();
            version.CommandText = "PRAGMA user_version;";
            Assert.Equal(9L, (long)version.ExecuteScalar()!);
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
            var store = await WorkspaceStore.OpenAsync(root, WorkspaceId.Create());
            await store.SetAsync("stable", "before");

            await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteAsync(session =>
            {
                session.Set("stable", "after");
                session.Set("partial", "must rollback");
                throw new InvalidOperationException("synthetic failure");
            }));

            Assert.Equal("before", await store.GetAsync("stable"));
            Assert.Null(await store.GetAsync("partial"));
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
            var first = await WorkspaceStore.OpenAsync(root, id);
            var second = await WorkspaceStore.OpenAsync(root, id);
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
                Assert.Equal(expected, await first.GetAsync($"key-{outcome.Index}"));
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
            var store = await WorkspaceStore.OpenAsync(root, WorkspaceId.Create());
            await store.SetAsync("locked", "initial");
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
            var error = await Assert.ThrowsAsync<SqliteException>(() => store.SetAsync("blocked", "value"));
            timer.Stop();

            Assert.Equal(5, error.SqliteErrorCode);
            Assert.Equal(5, error.SqliteExtendedErrorCode);
            Assert.InRange(timer.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
            Assert.Equal("initial", await store.GetAsync("locked"));
            Assert.Null(await store.GetAsync("blocked"));
            transaction.Rollback();

            await store.SetAsync("blocked", "after-release");
            var reopened = await WorkspaceStore.OpenAsync(root, WorkspaceId.Parse(store.Id));
            Assert.Equal("initial", await reopened.GetAsync("locked"));
            Assert.Equal("after-release", await reopened.GetAsync("blocked"));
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
            var original = await WorkspaceStore.OpenAsync(root, originalId);
            var otherDirectory = Path.Combine(root, WorkspaceId.Create().Value);
            Directory.CreateDirectory(otherDirectory);
            File.Copy(original.WorkspaceFilePath, Path.Combine(otherDirectory, "workspace.sqlite"));

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                WorkspaceStore.OpenAsync(root, WorkspaceId.Parse(Path.GetFileName(otherDirectory))));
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

    private static ResearchExperiment CreateResearchExperiment()
    {
        Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement,
            "synthetic persisted question", "synthetic persisted setup", "software-v1", "dataset-v2",
            ["prepare synthetic state", "record the outcome"], ["synthetic://source/a", "synthetic://source/b"],
            [new ResearchExperimentMeasure("latency", "12.5", "ms"),
                new ResearchExperimentMeasure("count", "3")], out var experiment));
        return Assert.IsType<ResearchExperiment>(experiment);
    }

    private static string SerializeStoredResearchExperiment(ResearchExperiment experiment, bool includeKind,
        object? kindValue = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["Id"] = experiment.Id,
            ["Question"] = experiment.Question,
            ["Setup"] = experiment.Setup,
            ["SoftwareVersion"] = experiment.SoftwareVersion,
            ["DataVersion"] = experiment.DataVersion,
            ["ReproductionSteps"] = experiment.ReproductionSteps,
            ["SourceReferences"] = experiment.SourceReferences,
            ["Measures"] = experiment.Measures
        };
        if (includeKind) fields["Kind"] = kindValue;
        return System.Text.Json.JsonSerializer.Serialize(fields);
    }

    private static void SetStoredResearchExperimentJson(string databasePath, string id, string json)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$key", "research.experiment.v1:" + id);
        command.Parameters.AddWithValue("$value", json);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static void AssertResearchExperimentEqual(ResearchExperiment expected, ResearchExperiment actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.Question, actual.Question);
        Assert.Equal(expected.Setup, actual.Setup);
        Assert.Equal(expected.SoftwareVersion, actual.SoftwareVersion);
        Assert.Equal(expected.DataVersion, actual.DataVersion);
        Assert.Equal(expected.ReproductionSteps, actual.ReproductionSteps);
        Assert.Equal(expected.SourceReferences, actual.SourceReferences);
        Assert.Equal(expected.Measures, actual.Measures);
    }

    private static int ReadSchemaVersion(string path)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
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
