using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Tests;

public sealed class ExplicitLinkGapTests
{
    private static readonly string Root = Path.GetFullPath("synthetic-link-gap-root");

    private static async Task<MarkdownExplicitLinkGraph> Find(string content, MarkdownDocument[] others,
        SourceFormats formats = SourceFormats.Markdown, ScanStatus status = ScanStatus.Complete,
        string workspace = "workspace", string origin = "notes/origin.md", string? revisionText = null)
    {
        var grant = new SourceGrant("source", Root, true, formats);
        var original = revisionText ?? content;
        var openingScan = new MarkdownScanResult(ScanStatus.Complete, [new MarkdownDocument(origin, original)], SourcePath: Root);
        var opened = await new OpenSearchHit(new FixedScanner(openingScan)).ExecuteAsync(new GrantReader(grant),
            "workspace", new SearchHit("workspace", "source", origin, DocumentRevision.Compute(original), ""), [grant]);
        Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
        var scan = new MarkdownScanResult(status, [new MarkdownDocument(origin, content), .. others], SourcePath: Root);
        return MarkdownExplicitLinkGraphFinder.Find(scan, workspace, grant, identity);
    }

    [Fact]
    public async Task SeparatesMissingAndAmbiguousWithoutInventingEdges()
    {
        const string content = """
            [missing](../guide/missing.md) [again](../guide/missing.md)
            [ambiguous](../guide/ambiguous.md) [known](../guide/known.md)
            [external](https://example.invalid/a.md) [outside](../../outside.md)
            [query](../guide/missing.md?x) [fragment](../guide/missing.md#x)
            [other format](../guide/file.pdf) [TXT](../guide/file.txt)
            ![image](../guide/image.md)

            `[inline](../guide/inline.md)`

            ```markdown
            [code](../guide/code.md)
            ```
            """;
        var graph = await Find(content,
            [new("guide/ambiguous.md", "one"), new("guide/ambiguous.md", "two"), new("guide/known.md", "known")]);
        Assert.False(graph.IsComplete);
        Assert.False(graph.GapCandidatesLimited);
        Assert.Equal("guide/known.md", Assert.Single(graph.Edges).ToPath);
        Assert.Collection(graph.GapCandidates,
            c => { Assert.Equal("guide/ambiguous.md", c.TargetPath); Assert.Equal(2, c.MatchCount); Assert.Equal(1, c.LinkCount); },
            c => { Assert.Equal("guide/missing.md", c.TargetPath); Assert.Equal(0, c.MatchCount); Assert.Equal(2, c.LinkCount); });
        Assert.All(graph.GapCandidates, c =>
        {
            Assert.Equal("notes/origin.md", c.OriginPath);
            Assert.Equal(DocumentRevision.Compute(content), c.OriginRevision);
        });
    }

    [Fact]
    public async Task OnlySelectedOriginAndAllowedFormatsAreCandidates()
    {
        const string content = "[txt](other.txt) [mdown](other.mdown)";
        var others = new MarkdownDocument[] { new("notes/unselected.md", "[also missing](unselected.md)") };
        Assert.Equal("notes/other.mdown", Assert.Single((await Find(content, others)).GapCandidates).TargetPath);
        Assert.Equal(new[] { "notes/other.mdown", "notes/other.txt" },
            (await Find(content, others, SourceFormats.MarkdownAndText)).GapCandidates.Select(c => c.TargetPath));
        Assert.Empty((await Find(content, others, SourceFormats.MarkdownAndText, origin: "notes/origin.txt")).GapCandidates);
    }

    [Fact]
    public async Task NoNegativeEvidenceForIncompleteWrongWorkspaceOrChangedRevision()
    {
        const string content = "[missing](missing.md)";
        foreach (var graph in new[]
        {
            await Find(content, [], status: ScanStatus.Incomplete),
            await Find(content, [], workspace: "different"),
            await Find(content, [], revisionText: "previous"),
            await Find(content, [new("../invalid.md", "x")])
        })
        {
            Assert.Empty(graph.GapCandidates);
            Assert.True(graph.GapCandidatesLimited);
        }
    }

    [Fact]
    public async Task BoundedDeterministicCandidates()
    {
        var content = string.Join(" ", Enumerable.Range(0, 100).Reverse().Select(i => $"[link](missing{i:D3}.md)"));
        var graph = await Find(content, []);
        Assert.True(graph.IsComplete); // edge projection is complete; candidate projection is bounded
        Assert.True(graph.GapCandidatesLimited);
        Assert.Equal(MarkdownExplicitLinkGraphFinder.MaxGapCandidates, graph.GapCandidates.Count);
        Assert.Equal("notes/missing000.md", graph.GapCandidates[0].TargetPath);
        Assert.Equal("notes/missing063.md", graph.GapCandidates[^1].TargetPath);
    }

    private sealed class FixedScanner(MarkdownScanResult scan) : IMarkdownSourceScanner
    {
        public IMarkdownSourceScanner ForFormats(SourceFormats formats) => this;
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null) => Task.FromResult(scan);
    }

    private sealed class GrantReader(SourceGrant grant) : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId => "workspace";
        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<SourceGrant>>([grant]);
    }
}
