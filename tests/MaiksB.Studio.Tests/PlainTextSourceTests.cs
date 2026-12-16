using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Views;
using Xunit;

namespace MaiksB.Studio.Tests;

[Trait("Suite", "Unit")]
public sealed class PlainTextSourceTests
{
    [Fact]
    public async Task ExplicitImportReconcileAndBrowseKeepTextBoundToTheGrantedSource()
    {
        using var temp = new TestDirectory();
        var workspacePath = Path.Combine(temp.Path, "workspace");
        var sourcePath = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(sourcePath);
        var filePath = Path.Combine(sourcePath, "note.txt");
        await File.WriteAllTextAsync(filePath, "oldmarker", new System.Text.UTF8Encoding(false));
        var store = await WorkspaceStore.OpenAsync(workspacePath, WorkspaceId.Create());
        var scanner = new MarkdownSourceScanner();
        var import = await new ImportMarkdownSource(scanner).ExecuteAsync(store.Id, workspacePath, sourcePath,
            store, store, CancellationToken.None);
        Assert.Equal(SourceImportDisposition.GrantCommittedIndexed, import.Disposition);
        Assert.Equal("note.txt", Assert.Single(import.Documents).RelativePath);
        var sourceId = Assert.IsType<string>(import.SourceId);

        var before = Assert.Single(await store.SearchAsync(store.Id, "oldmarker", 10, [sourceId], CancellationToken.None));
        var staleList = await new MarkdownSourceScanner().ListAsync(sourcePath);
        var staleCandidate = Assert.Single(staleList.Candidates);
        await File.WriteAllTextAsync(filePath, "newmarker", new System.Text.UTF8Encoding(false));
        var reconciled = await new ReconcileSource(scanner).ExecuteAsync(store, store.Id,
            new SourceGrant(sourceId, sourcePath, true), CancellationToken.None);
        Assert.Equal(SourceReconciliationDisposition.Indexed, reconciled.Disposition);
        var after = Assert.Single(await store.SearchAsync(store.Id, "newmarker", 10, [sourceId], CancellationToken.None));
        Assert.NotEqual(before.Revision, after.Revision);
        Assert.Empty(await store.SearchAsync(store.Id, "oldmarker", 10, [sourceId], CancellationToken.None));

        var grants = await ((ISourceGrantStore)store).GetSourceGrantsAsync(store.Id, CancellationToken.None);
        var grant = Assert.Single(grants);
        var browse = new BrowseSourceDocuments(scanner);
        var currentList = await browse.ListAsync(store, store.Id, grant, grants);
        var currentCandidate = Assert.Single(currentList.Candidates);
        var opened = await browse.OpenAsync(store, store.Id, grant, grants, currentCandidate);
        Assert.Equal(BrowseSourceDisposition.Complete, opened.Disposition);
        Assert.Equal("newmarker", opened.Document?.Content);
        Assert.Equal(staleCandidate.Length, currentCandidate.Length);
        var openedFromPriorListing = await browse.OpenAsync(store, store.Id, grant, grants, staleCandidate);
        Assert.Equal(BrowseSourceDisposition.Complete, openedFromPriorListing.Disposition);
        Assert.Equal("newmarker", openedFromPriorListing.Document?.Content);
    }

    [Fact]
    public async Task ScannerListsAndOpensUtf8TextAndRejectsInvalidOversizedAndUnlistedTargets()
    {
        using var source = new TestDirectory();
        var textPath = Path.Combine(source.Path, "note.txt");
        await File.WriteAllTextAsync(textPath, "literal **text** <tag>\nsecond line", new System.Text.UTF8Encoding(false));
        await File.WriteAllBytesAsync(Path.Combine(source.Path, "invalid.txt"), [0xff, 0xfe]);
        await File.WriteAllBytesAsync(Path.Combine(source.Path, "oversized.txt"), [1, 2, 3, 4, 5, 6]);
        await File.WriteAllTextAsync(Path.Combine(source.Path, "credentials.txt"), "synthetic secret");
        await File.WriteAllTextAsync(Path.Combine(source.Path, "page.html"), "not a source document");

        var scanner = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 5, MaxTotalBytes: 100));
        var list = await scanner.ListAsync(source.Path);
        Assert.Equal(ScanStatus.Incomplete, list.Status);
        Assert.Equal("file-size-limit", list.ErrorCode);
        Assert.DoesNotContain(list.Candidates, candidate => candidate.RelativePath is "credentials.txt" or "page.html");

        var boundedScanner = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 64, MaxTotalBytes: 256));
        list = await boundedScanner.ListAsync(source.Path);
        Assert.Equal(ScanStatus.Complete, list.Status);
        Assert.Contains(list.Candidates, candidate => candidate.RelativePath == "note.txt");
        Assert.DoesNotContain(list.Candidates, candidate => candidate.RelativePath == "credentials.txt");

        var candidate = Assert.Single(list.Candidates, item => item.RelativePath == "note.txt");
        var opened = await boundedScanner.OpenAsync(source.Path, candidate);
        Assert.Equal("literal **text** <tag>\nsecond line", opened?.Content);
        Assert.Null(await boundedScanner.OpenAsync(source.Path, new MarkdownDocumentCandidate("../outside.txt", candidate.Length)));
        Assert.Null(await boundedScanner.OpenAsync(source.Path,
            Assert.Single(list.Candidates, item => item.RelativePath == "invalid.txt")));

        var oldText = opened!.Content;
        var oldRevision = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(oldText)));
        await File.WriteAllTextAsync(textPath, "updated", new System.Text.UTF8Encoding(false));
        var refreshed = await boundedScanner.ListAsync(source.Path);
        var nextCandidate = Assert.Single(refreshed.Candidates, item => item.RelativePath == "note.txt");
        var newText = (await boundedScanner.OpenAsync(source.Path, nextCandidate))!.Content;
        var newRevision = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(newText)));
        Assert.NotEqual(oldRevision, newRevision);
        Assert.Null(await boundedScanner.OpenAsync(source.Path, candidate));
    }

    [AvaloniaFact]
    public void TxtIsRenderedAsLiteralTextWhileMarkdownKeepsItsExistingRenderer()
    {
        const string literal = "**bold syntax** <script>\n[line](https://example.invalid)";
        var presenter = new MarkdownDocumentPresenter { Document = new MarkdownDocument("notes.TXT", literal) };
        var plain = Assert.IsType<TextBlock>(presenter.Content);
        Assert.Equal(literal, plain.Text);

        presenter.Document = new MarkdownDocument("notes.md", "**bold syntax**");
        Assert.IsType<StackPanel>(presenter.Content);
    }

    private sealed class TestDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TestDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch (IOException) { } }
    }
}
