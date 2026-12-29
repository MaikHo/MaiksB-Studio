using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Tests;

[Trait("Suite", "Unit")]
public sealed class MarkdownFileImpactPreviewTests
{
    private static readonly string Root = Path.GetFullPath("synthetic-impact-root");
    private static readonly WorkspaceId Workspace = WorkspaceId.Create();
    private static readonly SourceGrant Grant = new(Guid.NewGuid().ToString("N"), Root, true, Formats: SourceFormats.MarkdownAndText, Generation: 3)
        { AccessMode = SourceAccessMode.ReadWrite };
    private const string Selected = "notes/target.md";
    private const string Content = "[relative](neighbor.md)";
    private static readonly MarkdownDocument[] Documents =
    [
        new(Selected, Content), new("notes/neighbor.md", "old"), new("other/neighbor.md", "new"),
        new("incoming.md", "[before](notes/target.md) [after](other/target.md)"),
        new("literal.txt", "[not Markdown](notes/target.md)"),
        new("unrelated.md", "[unchanged](notes/neighbor.md)")
    ];

    [Fact]
    public async Task NotesRequireSameWorkspaceSourceAffectedPathAndExactScannedRevision()
    {
        var opened = await Open(Documents);
        BookmarkReference Binding(string path, string content, WorkspaceId? workspace = null, string? source = null)
        {
            Assert.True(BookmarkReference.TryCreate(workspace ?? Workspace, source ?? Grant.SourceId,
                path, DocumentRevision.Compute(content), out var binding));
            return binding!;
        }
        var current = Binding(Selected, Content);
        var neighbor = Binding("notes/neighbor.md", "old");
        BookmarkReference[] bindings = [current, neighbor, Binding(Selected, "stale"),
            Binding("notes/missing.md", "missing"), Binding("unrelated.md", "[unchanged](notes/neighbor.md)"),
            Binding(Selected, Content, WorkspaceId.Create()), Binding(Selected, Content, source: Guid.NewGuid().ToString("N"))];
        MarkdownFileImpactResult Preview(BookmarkReference[]? notes, string? directory = null, SourceGrant? grant = null) =>
            MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, grant ?? Grant,
                MarkdownFileImpactKind.Delete, null, [], false, directory: directory, noteReferences: notes);

        var file = Preview(bindings);
        Assert.Equal(current, Assert.Single(file.NoteReferences!));
        Assert.Equal(1, file.UnverifiedNoteReferences);
        var folder = Preview(bindings, "notes");
        Assert.Equal(new[] { current, neighbor }, folder.NoteReferences);
        Assert.Equal(2, folder.UnverifiedNoteReferences);
        Assert.Null(Preview(null).NoteReferences);
        Assert.Empty(Preview([]).NoteReferences!);
        Assert.Null(Preview(Enumerable.Repeat(current, 129).ToArray()).NoteReferences);
        Assert.Null(Preview(bindings, grant: Grant with { Generation = 4 }).NoteReferences);
    }

    [Fact]
    public async Task ShownBookmarksDistinguishExactRevisionFromStaleAndMissingPaths()
    {
        var opened = await Open(Documents);
        BookmarkReference Binding(string path, string content, WorkspaceId? workspace = null, string? source = null)
        {
            Assert.True(BookmarkReference.TryCreate(workspace ?? Workspace, source ?? Grant.SourceId,
                path, DocumentRevision.Compute(content), out var binding));
            return binding!;
        }
        var current = Binding(Selected, Content);
        var stale = Binding(Selected, "previous revision");
        var missing = Binding("notes/missing.md", "missing");
        var neighbor = Binding("notes/neighbor.md", "old");
        BookmarkReference[] bookmarks = [current, stale, missing, neighbor,
            Binding(Selected, "foreign", WorkspaceId.Create()),
            Binding(Selected, "foreign", source: Guid.NewGuid().ToString("N")),
            Binding("unrelated.md", "other")];
        var file = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Delete, null, bookmarks, false);
        Assert.Equal(2, file.Bookmarks.Count);
        Assert.Equal(stale, Assert.Single(file.UnverifiedBookmarks));
        Assert.Contains(current, file.Bookmarks);
        var folder = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Relocate, "archive", bookmarks, false, directory: "notes");
        Assert.Equal(4, folder.Bookmarks.Count);
        Assert.Equal(2, folder.UnverifiedBookmarks.Count);
        Assert.Contains(stale, folder.UnverifiedBookmarks);
        Assert.Contains(missing, folder.UnverifiedBookmarks);
        Assert.DoesNotContain(current, folder.UnverifiedBookmarks);
        Assert.DoesNotContain(neighbor, folder.UnverifiedBookmarks);
        Assert.Equal(Documents, opened.Scan!.Documents);
        var invalid = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant with { Generation = 4 },
            MarkdownFileImpactKind.Delete, null, bookmarks, false);
        Assert.Empty(invalid.UnverifiedBookmarks);
        Assert.Empty(invalid.Bookmarks);
    }

    [Fact]
    public async Task RelocationReportsIncomingBreakNewResolutionAndOutgoingRetarget()
    {
        var opened = await Open(Documents);
        var revision = DocumentRevision.Compute(Content);
        Assert.True(BookmarkReference.TryCreate(Workspace, Grant.SourceId, Selected, revision, out var bookmark));
        Assert.True(BookmarkReference.TryCreate(WorkspaceId.Create(), Grant.SourceId, Selected, revision, out var foreign));
        Assert.True(BookmarkReference.TryCreate(Workspace, Guid.NewGuid().ToString("N"), Selected, revision, out var otherSource));
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Relocate, "other/target.md", [bookmark!, foreign!, otherSource!], true);
        Assert.Equal(MarkdownFileImpactStatus.Observed, result.Status);
        Assert.True(result.DirtyDocumentAffected);
        Assert.False(result.Limited);
        Assert.Equal(0, result.UnexaminedLinkOccurrences);
        Assert.Equal(bookmark, Assert.Single(result.Bookmarks));
        Assert.Collection(result.Links,
            x => { Assert.Equal("incoming.md", x.OriginPath); Assert.Equal(Selected, x.ResolvedBefore); Assert.Null(x.ResolvedAfter); },
            x => { Assert.Equal("incoming.md", x.OriginPath); Assert.Null(x.ResolvedBefore); Assert.Equal("other/target.md", x.ResolvedAfter); },
            x => { Assert.Equal(Selected, x.OriginPath); Assert.Equal("other/target.md", x.OriginAfter);
                Assert.Equal(revision, x.OriginRevision); Assert.Equal("notes/neighbor.md", x.ResolvedBefore);
                Assert.Equal("other/neighbor.md", x.ResolvedAfter); });
        Assert.Equal(Documents, opened.Scan!.Documents);
    }

    [Fact]
    public async Task DeleteReportsLostLinksWithoutRewritingAnyReference()
    {
        var opened = await Open(Documents);
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Delete, null, [], false);
        Assert.Equal(MarkdownFileImpactStatus.Observed, result.Status);
        Assert.Collection(result.Links,
            x => { Assert.Equal("incoming.md", x.OriginPath); Assert.Equal(Selected, x.ResolvedBefore); Assert.Null(x.ResolvedAfter); },
            x => { Assert.Equal(Selected, x.OriginPath); Assert.Null(x.OriginAfter); Assert.Equal("notes/neighbor.md", x.ResolvedBefore); });
        Assert.Equal(Documents, opened.Scan!.Documents);
    }

    [Fact]
    public async Task UnsupportedLinkSyntaxCountsOccurrencesWithoutInventingTargets()
    {
        const string incoming = """
            [plain](notes/target.md) [section](notes/target.md#heading)
            [encoded](notes/target%2Emd) [external](https://example.invalid/path)
            [reference][destination] ![image](notes/target.md#heading)
            `[code](notes/target.md#heading)`

            [destination]: notes/target.md
            [unused]: notes/target.md#heading
            """;
        MarkdownDocument[] files =
        [
            new(Selected, Content), new("notes/neighbor.md", "old"), new("incoming.md", incoming),
            new("literal.txt", "[literal](notes/target.md#heading)")
        ];
        var opened = await Open(files);
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Delete, null, [], false);
        Assert.Equal(MarkdownFileImpactStatus.Observed, result.Status);
        Assert.False(result.Limited);
        Assert.Equal(3, result.UnexaminedLinkOccurrences);
        Assert.Equal(2, result.Links.Count(link => link.OriginPath == "incoming.md" &&
            link.ResolvedBefore == Selected && link.ResolvedAfter is null));
        Assert.Equal(3, result.Links.Count);
        Assert.Equal(files, opened.Scan!.Documents);
    }

    [Fact]
    public async Task MovingToUnclassifiedOriginCountsUnknownSideOnce()
    {
        var opened = await Open(Documents);
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Relocate, "other folder/target.md", [], false);
        Assert.Equal(MarkdownFileImpactStatus.Observed, result.Status);
        Assert.Equal(1, result.UnexaminedLinkOccurrences);
        Assert.Contains(result.Links, link => link.OriginPath == Selected &&
            link.OriginAfter == "other folder/target.md" && link.ResolvedBefore == "notes/neighbor.md" &&
            link.ResolvedAfter is null);
        Assert.Equal(Documents, opened.Scan!.Documents);
    }

    [Theory]
    [InlineData("OTHER/NEIGHBOR.MD", MarkdownFileImpactStatus.KnownCollision)]
    [InlineData("notes/neighbor.md/child.md", MarkdownFileImpactStatus.KnownCollision)]
    [InlineData("NOTES/TARGET.MD", MarkdownFileImpactStatus.InvalidProposal)]
    [InlineData(".git/config.md", MarkdownFileImpactStatus.InvalidProposal)]
    [InlineData("../outside.md", MarkdownFileImpactStatus.InvalidProposal)]
    [InlineData("other/secrets.md", MarkdownFileImpactStatus.InvalidProposal)]
    public async Task KnownOrUnsafeTargetsNeverReturnAnAdmissiblePlan(string destination, MarkdownFileImpactStatus expected)
    {
        var result = MarkdownFileImpactPreview.Analyze(await Open(Documents), Workspace.Value, Grant,
            MarkdownFileImpactKind.Relocate, destination, [], true);
        Assert.Equal(expected, result.Status);
        Assert.Empty(result.Links);
        Assert.Empty(result.Bookmarks);
        Assert.True(result.Limited);
    }

    [Fact]
    public async Task FolderProjectsNestedLinksAndOldBookmarksWithoutTouchingSiblingOrDraft()
    {
        const string nested = "notes/sub/page.md";
        MarkdownDocument[] files = [.. Documents, new(nested, "[outside](../../incoming.md)"),
            new("notes2/page.md", "[new](../archive/new/sub/page.md)"), new("archive/incoming.md", "")];
        var opened = await Open(files);
        var old = DocumentRevision.Compute("older");
        Assert.True(BookmarkReference.TryCreate(Workspace, Grant.SourceId, nested, old, out var bookmark));
        Assert.True(BookmarkReference.TryCreate(WorkspaceId.Create(), Grant.SourceId, nested, old, out var foreign));
        Assert.True(BookmarkReference.TryCreate(Workspace, Grant.SourceId, "notes2/page.md", old, out var sibling));
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Relocate, "archive/new", [bookmark!, foreign!, sibling!], true, directory: "notes");
        Assert.Equal(MarkdownFileImpactStatus.Observed, result.Status);
        Assert.True(result.DirtyDocumentAffected);
        Assert.Equal(bookmark, Assert.Single(result.Bookmarks));
        Assert.Equal(["notes/neighbor.md", nested, Selected], result.Documents.Select(d => d.Before));
        Assert.Contains(result.Links, link => link.OriginPath == nested && link.ResolvedBefore == "incoming.md" &&
            link.ResolvedAfter == "archive/incoming.md");
        Assert.Contains(result.Links, link => link.OriginPath == Selected && link.ResolvedAfter == "archive/new/neighbor.md");
        Assert.Contains(result.Links, link => link.OriginPath == "incoming.md" && link.ResolvedBefore == Selected &&
            link.ResolvedAfter is null);
        Assert.Contains(result.Links, link => link.OriginAfter == "notes2/page.md" && link.ResolvedBefore is null &&
            link.ResolvedAfter == "archive/new/sub/page.md");

        var deleted = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Delete, null, [], false, directory: "notes");
        Assert.Equal(3, deleted.Documents.Count);
        Assert.All(deleted.Documents, item => Assert.Null(item.After));
        Assert.Contains(deleted.Links, link => link.OriginPath == nested && link.OriginAfter is null);
        Assert.Equal(files, opened.Scan!.Documents);
    }

    [Theory]
    [InlineData("", "archive")]
    [InlineData("other", "archive")]
    [InlineData("notes", "Notes")]
    [InlineData("notes", "NOTES/sub")]
    [InlineData("notes", ".git/config")]
    [InlineData("notes", "a/.ssh")]
    [InlineData("notes", "../archive")]
    [InlineData("notes", "archive/credentials")]
    [InlineData("notes", "OTHER", MarkdownFileImpactStatus.KnownCollision)]
    [InlineData("notes", "literal.TXT/sub", MarkdownFileImpactStatus.KnownCollision)]
    public async Task FolderRejectsInvalidBoundariesAndMerges(string directory, string target,
        MarkdownFileImpactStatus expected = MarkdownFileImpactStatus.InvalidProposal)
    {
        var result = MarkdownFileImpactPreview.Analyze(await Open(Documents), Workspace.Value, Grant,
            MarkdownFileImpactKind.Relocate, target, [], false, directory: directory);
        Assert.Equal(expected, result.Status);
        Assert.Empty(result.Documents);
    }

    [Theory]
    [InlineData("notes/.env/child.md")]
    [InlineData("notes/credentials/child.md")]
    [InlineData("notes/sub/.ENV.local/deep/child.txt")]
    [InlineData("notes/Credentials/deep/child.txt")]
    [InlineData("notes/.git/child.txt")]
    [InlineData("notes/credentials.txt")]
    [InlineData("notes/secret.TXT")]
    [InlineData("notes/.env.local.txt")]
    [InlineData("notes/CON.txt")]
    public async Task FolderChecksProtectedParentsOfEveryKnownDescendant(string path)
    {
        var opened = await Open([.. Documents, new(path, "[old](../../incoming.md)")]);
        Assert.True(BookmarkReference.TryCreate(Workspace, Grant.SourceId, Selected,
            DocumentRevision.Compute(Content), out var bookmark));
        foreach (var kind in new[] { MarkdownFileImpactKind.Relocate, MarkdownFileImpactKind.Delete })
        {
            var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant, kind,
                kind == MarkdownFileImpactKind.Relocate ? "archive/new" : null, [bookmark!], true, directory: "notes");
            Assert.Equal(MarkdownFileImpactStatus.IncompleteSnapshot, result.Status);
            Assert.Empty(result.Documents);
            Assert.Empty(result.Links);
            Assert.Empty(result.Bookmarks);
            Assert.False(result.DirtyDocumentAffected);
        }
    }

    [Theory]
    [InlineData(MarkdownFileImpactKind.Relocate, "archive/new")]
    [InlineData(MarkdownFileImpactKind.Delete, null)]
    public async Task FolderChecksOnlySelectedTree(MarkdownFileImpactKind kind, string? target)
    {
        var opened = await Open([.. Documents, new("notes2/.env/child.txt", ""),
            new("notes2/page.md", "[link](../notes/target.md)"), new("notes/sub/plain.txt", "")]);
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant, kind,
            target, [], false, directory: "notes");
        Assert.Equal(MarkdownFileImpactStatus.Observed, result.Status);
        Assert.Equal(["notes/neighbor.md", "notes/sub/plain.txt", Selected], result.Documents.Select(d => d.Before));
        Assert.Contains(result.Links, link => link.OriginPath == "notes2/page.md" &&
            link.OriginAfter == link.OriginPath && link.ResolvedBefore == Selected && link.ResolvedAfter is null);
    }

    [Theory]
    [InlineData(MarkdownFileImpactKind.Relocate, "archive/new")]
    [InlineData(MarkdownFileImpactKind.Delete, null)]
    public async Task MixedFolderIncludesAuthorizedTextFilesAndTheirStoredReferences(
        MarkdownFileImpactKind kind, string? destination)
    {
        const string textPath = "notes/plain.TXT";
        const string literal = "[literal](neighbor.md)";
        var files = Documents.Concat([new(textPath, literal),
            new("outside.md", "[actual](notes/plain.TXT)"),
            new("notes2/plain.TXT", "outside")]).ToArray();
        var opened = await Open(files);
        BookmarkReference Reference(string path, string content, WorkspaceId? workspace = null, string? source = null)
        {
            Assert.True(BookmarkReference.TryCreate(workspace ?? Workspace, source ?? Grant.SourceId, path,
                DocumentRevision.Compute(content), out var reference));
            return reference!;
        }

        var current = Reference(textPath, literal);
        var stale = Reference(textPath, "old revision");
        var missing = Reference("notes/missing.txt", "missing");
        BookmarkReference[] references = [current, stale, missing, Reference(textPath, literal, WorkspaceId.Create()),
            Reference(textPath, literal, source: Guid.NewGuid().ToString("N")),
            Reference("notes2/plain.TXT", "outside")];
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant, kind, destination,
            references, true, directory: "notes", noteReferences: references);
        Assert.Equal(MarkdownFileImpactStatus.Observed, result.Status);
        Assert.True(result.DirtyDocumentAffected);
        Assert.Contains(result.Documents, item => item.Before == textPath &&
            item.After == (destination is null ? null : destination + "/plain.TXT"));
        Assert.DoesNotContain(result.Documents, item => item.Before == "notes2/plain.TXT");
        Assert.Equal(3, result.Bookmarks.Count);
        Assert.Contains(current, result.Bookmarks);
        Assert.Contains(stale, result.Bookmarks);
        Assert.Contains(missing, result.Bookmarks);
        Assert.Equal(current, Assert.Single(result.NoteReferences!));
        Assert.Equal(2, result.UnverifiedNoteReferences);
        Assert.Contains(result.Links, link => link.OriginPath == "outside.md" && link.ResolvedBefore == textPath && link.ResolvedAfter is null);
        Assert.DoesNotContain(result.Links, link => link.OriginPath == textPath); // TXT is literal, never a Markdown origin.
        Assert.Equal(files, opened.Scan!.Documents);

        var file = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Delete, null, references, true, noteReferences: references);
        Assert.Equal(Selected, Assert.Single(file.Documents).Before);
        Assert.Empty(file.Bookmarks);
        Assert.Empty(file.NoteReferences!);
    }

    [Fact]
    public async Task MarkdownOnlyGrantCannotClaimAnUnexpectedTextDescendant()
    {
        var markdownOnly = Grant with { Formats = SourceFormats.Markdown };
        var opened = await Open([new(Selected, Content), new("notes/plain.txt", "unexpected")], markdownOnly);
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, markdownOnly,
            MarkdownFileImpactKind.Delete, null, [], false, directory: "notes");
        Assert.Equal(MarkdownFileImpactStatus.IncompleteSnapshot, result.Status);
        Assert.Empty(result.Documents);
    }

    [Fact]
    public async Task StaleOrForeignAuthorityAndAmbiguousInventorySuppressAllEvidence()
    {
        var opened = await Open(Documents);
        foreach (var candidate in new[]
        {
            opened with { Scan = opened.Scan! with { WorkspaceId = WorkspaceId.Create().Value } },
            opened with { Scan = opened.Scan! with { Grant = Grant with { Generation = 2 } } },
            opened with { Scan = opened.Scan! with { Documents = [.. Documents, new("NOTES/alias.md", "")] } },
            opened with { Scan = opened.Scan! with { Documents = [.. Documents, new("notes", "")] } },
            opened with { Scan = opened.Scan! with { Status = ScanStatus.Incomplete } },
            opened with { Scan = opened.Scan! with { Documents = [.. Documents, new("NOTES/NEIGHBOR.md", "duplicate")] } },
            opened with { Scan = opened.Scan! with { Documents = Documents.Select(d => d.RelativePath == Selected
                ? d with { Content = "newer" } : d).ToArray() } },
            opened with { OpenedWorkspaceId = WorkspaceId.Create().Value }
        })
        {
            var result = MarkdownFileImpactPreview.Analyze(candidate, Workspace.Value, Grant,
                MarkdownFileImpactKind.Delete, null, [], true);
            Assert.Equal(MarkdownFileImpactStatus.IncompleteSnapshot, result.Status);
            Assert.Empty(result.Links);
            Assert.Equal(MarkdownFileImpactStatus.IncompleteSnapshot, MarkdownFileImpactPreview.Analyze(candidate,
                Workspace.Value, Grant, MarkdownFileImpactKind.Delete, null, [], true, directory: "notes").Status);
        }
        Assert.Equal(MarkdownFileImpactStatus.IncompleteSnapshot, MarkdownFileImpactPreview.Analyze(opened,
            Workspace.Value, Grant with { IsEnabled = false }, MarkdownFileImpactKind.Delete, null, [], true).Status);
        Assert.Equal(MarkdownFileImpactStatus.IncompleteSnapshot, MarkdownFileImpactPreview.Analyze(opened,
            Workspace.Value, Grant with { AccessMode = SourceAccessMode.ReadOnly }, MarkdownFileImpactKind.Delete, null, [], true).Status);
    }

    [Fact]
    public async Task BoundedProjectionIsDeterministicAndCancellationIsObserved()
    {
        var files = Documents.Concat(Enumerable.Range(0, 200).Reverse()
            .Select(i => new MarkdownDocument($"crowd/{i:D3}.md", "[old](../notes/target.md)"))).ToArray();
        var opened = await Open(files);
        var r = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant, MarkdownFileImpactKind.Delete, null, [], false);
        Assert.Equal(MarkdownFileImpactPreview.MaxEntries, r.Links.Count);
        Assert.True(r.Limited);
        Assert.Equal("crowd/000.md", r.Links[0].OriginPath);
        Assert.Equal("crowd/127.md", r.Links[^1].OriginPath);
        Assert.Equal(r.Links, MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Delete, null, [], false).Links);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, Grant,
            MarkdownFileImpactKind.Delete, null, [], false, cts.Token));
    }

    [Theory]
    [InlineData("credentials", false)]
    [InlineData(".ENV.local", false)]
    [InlineData("credentials-guide", true)]
    public async Task SelectedRootMustNotBypassProtectedPathPolicy(string segment, bool allowed)
    {
        var grant = Grant with { Root = Path.Combine(Root, segment, "source") };
        var opened = await Open(Documents, grant);
        var result = MarkdownFileImpactPreview.Analyze(opened, Workspace.Value, grant,
            MarkdownFileImpactKind.Delete, null, [], false, directory: "notes");
        Assert.Equal(allowed ? MarkdownFileImpactStatus.Observed : MarkdownFileImpactStatus.IncompleteSnapshot, result.Status);
        Assert.Equal(allowed, result.Documents.Count > 0);
    }

    private static async Task<OpenSearchHitResult> Open(MarkdownDocument[] documents, SourceGrant? grant = null)
    {
        var selectedGrant = grant ?? Grant;
        var scan = new MarkdownScanResult(ScanStatus.Complete, documents, SourcePath: selectedGrant.Root);
        var result = await new OpenSearchHit(new FixedScanner(scan)).ExecuteAsync(new GrantReader(selectedGrant),
            Workspace.Value, new SearchHit(Workspace.Value, selectedGrant.SourceId, Selected, DocumentRevision.Compute(Content), ""), [selectedGrant]);
        Assert.Equal(OpenSearchHitDisposition.Opened, result.Disposition);
        return result;
    }

    private sealed class FixedScanner(MarkdownScanResult scan) : IMarkdownSourceScanner
    {
        public IMarkdownSourceScanner ForFormats(SourceFormats formats) => this;
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null) => Task.FromResult(scan);
    }

    private sealed class GrantReader(SourceGrant grant) : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId => Workspace.Value;
        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<SourceGrant>>([grant]);
    }
}
