using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Tests;

/// <summary>Exercises source import using isolated synthetic filesystem fixtures.</summary>
public sealed class MarkdownSourceScannerTests
{
    [Fact, Trait("Suite", "Unit")]
    public async Task EmptyAndUnavailableRootsAreDifferent()
    {
        using var temp = new TemporaryDirectory();
        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path);
        var missing = await new MarkdownSourceScanner().ScanAsync(Path.Combine(temp.Path, "missing"));
        Assert.Equal(ScanStatus.Complete, result.Status);
        Assert.Empty(result.Documents);
        Assert.Equal(ScanStatus.Unreachable, missing.Status);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task ImportsOnlyAllowlistedMarkdownAndExcludesSensitiveTrees()
    {
        using var temp = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
        Directory.CreateDirectory(Path.Combine(temp.Path, ".ssh"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "readme.md"), "# Hello");
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "other.txt"), "ignored");
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".env.md"), "secret");
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".git", "history.md"), "ignored");
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".ssh", "keys.md"), "ignored");

        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path);

        Assert.Equal(ScanStatus.Complete, result.Status);
        Assert.Equal(new[] { "readme.md" }, result.Documents.Select(item => item.RelativePath));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task LinkDirectoriesAndLinkedRootsAreRejectedOrSkipped()
    {
        using var temp = new TemporaryDirectory();
        var outside = Path.Combine(temp.Path, "outside");
        var root = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(outside);
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(outside, "outside.md"), "outside");
        await File.WriteAllTextAsync(Path.Combine(root, "inside.md"), "inside");
        Directory.CreateSymbolicLink(Path.Combine(root, "linked"), outside);
        Directory.CreateSymbolicLink(Path.Combine(temp.Path, "root-link"), root);

        var scan = await new MarkdownSourceScanner().ScanAsync(root);
        var linkedRoot = await new MarkdownSourceScanner().ScanAsync(Path.Combine(temp.Path, "root-link"));

        Assert.Equal(ScanStatus.Complete, scan.Status);
        Assert.Equal(new[] { "inside.md" }, scan.Documents.Select(item => item.RelativePath));
        Assert.Equal(ScanStatus.Failed, linkedRoot.Status);
        Assert.Empty(linkedRoot.Documents);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task SizeLimitProducesIncompleteResultAndNeverAssumesDeletion()
    {
        using var temp = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "too-large.md"), "123456");
        var scan = await new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 5)).ScanAsync(temp.Path);

        Assert.Equal(ScanStatus.Incomplete, scan.Status);
        Assert.Empty(MarkdownReconciliation.RemovalsFor(scan, new[] { "old.md" }));
        Assert.Equal(new[] { "old.md" }, MarkdownReconciliation.RemovalsFor(
            new MarkdownScanResult(ScanStatus.Complete, Array.Empty<MarkdownDocument>()), new[] { "old.md" }));
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task PreCancelledScanIsDistinctAndCannotInferRemovals()
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path, cancellation.Token);
        Assert.Equal(ScanStatus.Cancelled, result.Status);
        Assert.Empty(MarkdownReconciliation.RemovalsFor(result, new[] { "old.md" }));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
