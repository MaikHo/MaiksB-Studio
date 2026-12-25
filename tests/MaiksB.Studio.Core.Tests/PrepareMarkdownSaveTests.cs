using System.Security.Cryptography;
using System.Text;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class PrepareMarkdownSaveTests
{
    private const string Original = "## Größe\r\n**Text**\n:::unknown\r\n[Link](../a.md)\n😀 e\u0301\t";
    private const string Edited = "# neu\n**Text**\r\n:::unknown\n[Link](../a.md)\r\n😀 e\u0301\t ";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreservesExactBytesAndNeverWrites(bool bom)
    {
        var fixture = new Fixture(bom);
        var original = await fixture.OpenAsync();
        var result = await fixture.PrepareAsync(original, Edited);
        Assert.Equal(MarkdownSavePreparationDisposition.Prepared, result.Disposition);
        var candidate = Assert.IsType<PreparedMarkdownSave>(result.Candidate);
        Assert.Same(original, candidate.Original);
        var expected = Fixture.Bytes(Edited, bom);
        Assert.Equal(expected, candidate.CopyBytes());
        Assert.Equal(Convert.ToHexString(SHA256.HashData(expected)).ToLowerInvariant(), candidate.NewByteRevision);
        var exposed = candidate.CopyBytes();
        exposed[0] = 0;
        Assert.Equal(expected, candidate.CopyBytes());
        Assert.Equal(Fixture.Bytes(Original, bom), fixture.File);
        Assert.Equal(0, fixture.BrowserOpenCalls);
    }

    [Fact]
    public async Task UnchangedIsNotAWriteCandidateAndExternalEditIsConflictEvenIfDraftUnchanged()
    {
        var fixture = new Fixture(false);
        var original = await fixture.OpenAsync();
        var unchanged = await fixture.PrepareAsync(original, Original);
        Assert.Equal(MarkdownSavePreparationDisposition.Unchanged, unchanged.Disposition);
        Assert.Null(unchanged.Candidate);
        fixture.File[0] = (byte)'!';
        var external = fixture.File.ToArray();
        var conflict = await fixture.PrepareAsync(original, Original);
        Assert.Equal(MarkdownSavePreparationDisposition.Conflict, conflict.Disposition);
        Assert.Null(conflict.Candidate);
        Assert.Equal(external, fixture.File);
    }

    [Theory]
    [InlineData("privilege")]
    [InlineData("owner")]
    [InlineData("duplicate")]
    [InlineData("workspace")]
    [InlineData("generation")]
    public async Task StaleOrUnauthorizedRequestCannotYieldCandidate(string condition)
    {
        var fixture = new Fixture(false);
        var original = await fixture.OpenAsync();
        var before = fixture.ReadCalls;
        if (condition == "generation") fixture.Grant = fixture.Grant with { Generation = fixture.Grant.Generation + 1 };
        var result = await fixture.PrepareAsync(original, Edited, condition != "privilege",
            () => condition != "owner", condition == "duplicate" ? [original.Grant, original.Grant] : [original.Grant],
            condition == "workspace" ? "foreign" : fixture.WorkspaceId);
        Assert.Equal(MarkdownSavePreparationDisposition.NotAuthorized, result.Disposition);
        Assert.Null(result.Candidate);
        Assert.Equal(before, fixture.ReadCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevocationOrCancellationDuringReadCannotYieldCandidate(bool cancel)
    {
        var fixture = new Fixture(false);
        var original = await fixture.OpenAsync();
        using var cts = new CancellationTokenSource();
        fixture.AfterByteRead = () =>
        {
            if (cancel) cts.Cancel();
            else fixture.Grant = fixture.Grant with { IsEnabled = false };
        };
        var result = await fixture.PrepareAsync(original, Edited, token: cts.Token);
        Assert.Equal(cancel ? MarkdownSavePreparationDisposition.Cancelled : MarkdownSavePreparationDisposition.NotAuthorized,
            result.Disposition);
        Assert.Null(result.Candidate);
        Assert.Equal(Fixture.Bytes(Original, false), fixture.File);
    }

    [Fact]
    public async Task UnsupportedDraftNeverNormalizesTextOrSilentlyChangesBomPolicy()
    {
        var fixture = new Fixture(false);
        var original = await fixture.OpenAsync();
        foreach (var draft in new[] { new string((char)0xD800, 1), "\uFEFFliteral", new string('ä', 500001) })
        {
            var result = await fixture.PrepareAsync(original, draft);
            Assert.Equal(MarkdownSavePreparationDisposition.Unsupported, result.Disposition);
            Assert.Null(result.Candidate);
        }
        Assert.Equal(Fixture.Bytes(Original, false), fixture.File);
    }

    [Fact]
    public async Task ExistingBomAndLeadingLiteralFeffRemainDistinct()
    {
        var fixture = new Fixture(true);
        var original = await fixture.OpenAsync();
        var result = await fixture.PrepareAsync(original, "\uFEFFliteral");
        Assert.Equal(Fixture.Bytes("\uFEFFliteral", true), Assert.IsType<PreparedMarkdownSave>(result.Candidate).CopyBytes());
    }

    private sealed class Fixture : IWorkspaceSourceGrantReader, IMarkdownSourceBrowser, IMarkdownEditSnapshotReader
    {
        public string WorkspaceId { get; } = "workspace";
        public SourceGrant Grant { get; set; }
        public byte[] File { get; }
        public int ReadCalls { get; private set; }
        public int BrowserOpenCalls { get; private set; }
        public Action? AfterByteRead { get; set; }
        private readonly OpenMarkdownEditSnapshot _open;
        private readonly PrepareMarkdownSave _prepare;

        public Fixture(bool bom)
        {
            Grant = new SourceGrant("source", Path.GetFullPath("synthetic"), true, Generation: 1)
            { AccessMode = SourceAccessMode.ReadWrite };
            File = Bytes(Original, bom);
            _open = new(this, this);
            _prepare = new(_open);
        }

        public static byte[] Bytes(string body, bool bom) =>
            (bom ? new byte[] { 0xEF, 0xBB, 0xBF } : []).Concat(Encoding.UTF8.GetBytes(body)).ToArray();

        public async Task<MarkdownEditSnapshot> OpenAsync()
        {
            var browse = new BrowseSourceDocuments(this);
            var candidate = Assert.Single((await browse.ListAsync(this, WorkspaceId, Grant, [Grant])).Candidates);
            var identity = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(this, WorkspaceId,
                Grant, [Grant], candidate)).OpenedDocumentIdentity);
            BrowserOpenCalls = 0;
            return Assert.IsType<MarkdownEditSnapshot>((await _open.ExecuteAsync(this, WorkspaceId, identity,
                Grant, [Grant], true, () => true)).Snapshot);
        }

        public Task<MarkdownSavePreparationResult> PrepareAsync(MarkdownEditSnapshot original, string draft,
            bool explicitlyRequested = true, Func<bool>? current = null, SourceGrant[]? scope = null,
            string? workspace = null, CancellationToken token = default) =>
            _prepare.ExecuteAsync(this, workspace ?? WorkspaceId, original, scope ?? [original.Grant], draft,
                explicitlyRequested, current ?? (() => true), token);

        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SourceGrant>>([Grant]);

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Complete, [new("note.md", File.LongLength)], SourcePath: Grant.Root));

        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken cancellationToken = default)
        {
            BrowserOpenCalls++;
            return Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath, Encoding.UTF8.GetString(File)));
        }

        public Task<byte[]?> ReadEditBytesAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken cancellationToken)
        {
            ReadCalls++;
            var bytes = File.ToArray();
            AfterByteRead?.Invoke();
            return Task.FromResult<byte[]?>(bytes);
        }
    }
}
