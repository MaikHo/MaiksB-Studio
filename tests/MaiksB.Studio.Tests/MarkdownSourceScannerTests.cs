using System.Runtime.CompilerServices;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Core.Sources;
using System.Diagnostics;

namespace MaiksB.Studio.Tests;

/// <summary>Exercises source import using isolated synthetic filesystem fixtures.</summary>
public sealed class MarkdownSourceScannerTests
{
    [Fact, Trait("Suite", "Unit")]
    public async Task EmptyAndUnavailableRootsAreDifferent()
    {
        using var temp = new TemporaryDirectory();
        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken);
        var missing = await new MarkdownSourceScanner().ScanAsync(Path.Combine(temp.Path, "missing"), cancellationToken: TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "readme.md"), "# Hello", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "other.txt"), "ignored", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".env.md"), "secret", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".git", "history.md"), "ignored", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".ssh", "keys.md"), "ignored", cancellationToken: TestContext.Current.CancellationToken);

        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken);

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
        await File.WriteAllTextAsync(Path.Combine(outside, "outside.md"), "outside", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(root, "inside.md"), "inside", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(outside, "outside-file.md"), "outside", cancellationToken: TestContext.Current.CancellationToken);
        Directory.CreateSymbolicLink(Path.Combine(root, "linked"), outside);
        File.CreateSymbolicLink(Path.Combine(root, "linked-file.md"), Path.Combine(outside, "outside-file.md"));
        Directory.CreateSymbolicLink(Path.Combine(temp.Path, "root-link"), root);

        var scan = await new MarkdownSourceScanner().ScanAsync(root, cancellationToken: TestContext.Current.CancellationToken);
        var linkedRoot = await new MarkdownSourceScanner().ScanAsync(Path.Combine(temp.Path, "root-link"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ScanStatus.Complete, scan.Status);
        Assert.Equal(new[] { "inside.md" }, scan.Documents.Select(item => item.RelativePath));
        Assert.Equal(ScanStatus.Failed, linkedRoot.Status);
        Assert.Empty(linkedRoot.Documents);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task ExcludedDirectoryIsExcludedWhenSelectedAsTheRoot()
    {
        using var temp = new TemporaryDirectory();
        var excludedRoot = Path.Combine(temp.Path, ".git", "child");
        Directory.CreateDirectory(excludedRoot);
        await File.WriteAllTextAsync(Path.Combine(excludedRoot, "secret.md"), "ignored", cancellationToken: TestContext.Current.CancellationToken);
        var result = await new MarkdownSourceScanner().ScanAsync(excludedRoot, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ScanStatus.Excluded, result.Status);
        Assert.Empty(result.Documents);
        Assert.Empty(MarkdownReconciliation.RemovalsFor(result, excludedRoot, new[] { "secret.md" }));
    }

    [Fact, Trait("Suite", "Unit")]
    public void CaseVariantSourcePathsNeverAuthorizeReconciliation()
    {
        using var temp = new TemporaryDirectory();
        var recordedSource = Path.Combine(temp.Path, "SourceCase");
        var selectedSource = Path.Combine(temp.Path, "sourcecase");
        var complete = new MarkdownScanResult(ScanStatus.Complete, Array.Empty<MarkdownDocument>(), SourcePath: recordedSource);

        Assert.NotEqual(recordedSource, selectedSource);
        Assert.Empty(MarkdownReconciliation.RemovalsFor(complete, selectedSource, new[] { "old.md" }));
    }

    [Fact, Trait("Suite", "Unit")]
    public void NativeLStatLayoutsAreLimitedToExplicit64BitTargets()
    {
        Assert.True(NativeUnixFileType.TryGetModeLayout(NativeUnixPlatform.Linux, System.Runtime.InteropServices.Architecture.X64, out var linuxX64Offset, out var linuxX64Width));
        Assert.Equal(24, linuxX64Offset);
        Assert.False(linuxX64Width);
        Assert.False(NativeUnixFileType.TryGetModeLayout(NativeUnixPlatform.Linux, System.Runtime.InteropServices.Architecture.Arm64, out _, out _));
        Assert.True(NativeUnixFileType.TryGetModeLayout(NativeUnixPlatform.MacOS, System.Runtime.InteropServices.Architecture.X64, out var macX64Offset, out var macX64Width));
        Assert.Equal(8, macX64Offset);
        Assert.True(macX64Width);
        Assert.True(NativeUnixFileType.TryGetModeLayout(NativeUnixPlatform.MacOS, System.Runtime.InteropServices.Architecture.Arm64, out var macArm64Offset, out var macArm64Width));
        Assert.Equal(4, macArm64Offset);
        Assert.True(macArm64Width);
        Assert.False(NativeUnixFileType.TryGetModeLayout(NativeUnixPlatform.Linux, System.Runtime.InteropServices.Architecture.X86, out _, out _));
        Assert.False(NativeUnixFileType.TryGetModeLayout(NativeUnixPlatform.Other, System.Runtime.InteropServices.Architecture.X64, out _, out _));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task NativePathMarshallingSupportsUtf8Names()
    {
        using var temp = new TemporaryDirectory();
        var folder = Path.Combine(temp.Path, "über");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "schön.md"), "Grüße", cancellationToken: TestContext.Current.CancellationToken);

        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ScanStatus.Complete, result.Status);
        Assert.Equal(new[] { Path.Combine("über", "schön.md") }, result.Documents.Select(document => document.RelativePath));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task InspectedEntryLimitIncludesIgnoredFiles()
    {
        using var temp = new TemporaryDirectory();
        for (var i = 0; i < 5; i++) await File.WriteAllTextAsync(Path.Combine(temp.Path, $"ignored-{i}.txt"), "ignored", cancellationToken: TestContext.Current.CancellationToken);
        var result = await new MarkdownSourceScanner(new MarkdownScanLimits(MaxInspectedEntries: 3)).ScanAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ScanStatus.Incomplete, result.Status);
        Assert.Equal("entry-count-limit", result.ErrorCode);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task CancellationDuringAnActiveScanIsDeterministic()
    {
        using var temp = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "ignored.txt"), "ignored", cancellationToken: TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        var progress = new InlineProgress(_ => cancellation.Cancel());

        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path, cancellation.Token, progress);

        Assert.Equal(ScanStatus.Cancelled, result.Status);
        Assert.Empty(result.Documents);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Suite", "Integration")]
    public async Task PathThatDisappearsOrBecomesLinkAfterInspectionCannotComplete(bool replaceWithLink)
    {
        using var temp = new TemporaryDirectory();
        var child = Path.Combine(temp.Path, "child");
        Directory.CreateDirectory(child);
        var external = Path.Combine(temp.Path, "external");
        Directory.CreateDirectory(external);
        var changed = false;
        var progress = new InlineProgress(path =>
        {
            if (!string.Equals(path, child, StringComparison.Ordinal) || changed) return;
            changed = true;
            Directory.Delete(child);
            if (replaceWithLink) Directory.CreateSymbolicLink(child, external);
        });

        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path, inspectedEntries: progress, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(changed);
        Assert.Equal(ScanStatus.Failed, result.Status);
        Assert.Empty(result.Documents);
    }

    [LinuxOnlyFact, Trait("Suite", "Integration")]
    public async Task UnixFifoIsNotReadAsMarkdown()
    {
        using var temp = new TemporaryDirectory();
        var fifo = Path.Combine(temp.Path, "pipe.md");
        using var process = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { fifo }, UseShellExecute = false })!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Complete, result.Status);
        Assert.Empty(result.Documents);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task SizeLimitProducesIncompleteResultAndNeverAssumesDeletion()
    {
        using var temp = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "too-large.md"), "123456", cancellationToken: TestContext.Current.CancellationToken);
        var scan = await new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 5)).ScanAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ScanStatus.Incomplete, scan.Status);
        Assert.Empty(MarkdownReconciliation.RemovalsFor(scan, temp.Path, new[] { "old.md" }));
        Assert.Equal(new[] { "old.md" }, MarkdownReconciliation.RemovalsFor(
            new MarkdownScanResult(ScanStatus.Complete, Array.Empty<MarkdownDocument>(), SourcePath: temp.Path), temp.Path, new[] { "old.md" }));
        Assert.Empty(MarkdownReconciliation.RemovalsFor(scan, Path.Combine(temp.Path, "different-source"), new[] { "old.md" }));
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task PreCancelledScanIsDistinctAndCannotInferRemovals()
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var result = await new MarkdownSourceScanner().ScanAsync(temp.Path, cancellation.Token);
        Assert.Equal(ScanStatus.Cancelled, result.Status);
        Assert.Empty(MarkdownReconciliation.RemovalsFor(result, temp.Path, new[] { "old.md" }));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; }
        public TemporaryDirectory()
        {
            var raw = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(raw);
            Path = ResolveAliases(raw);
        }
        public void Dispose() => Directory.Delete(Path, recursive: true);

        private static string ResolveAliases(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var current = System.IO.Path.GetPathRoot(full)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, full).Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target) current = target.FullName;
            }
            return current;
        }
    }

    private sealed class InlineProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

/// <summary>Runs Linux-specific native file type coverage only on Linux and reports a real xUnit skip elsewhere.</summary>
public sealed class LinuxOnlyFactAttribute : FactAttribute
{
    /// <summary>Creates a fact skipped by discovery on non-Linux platforms.</summary>
    public LinuxOnlyFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1) : base(sourceFilePath, sourceLineNumber)
    {
        if (!OperatingSystem.IsLinux()) Skip = "Linux FIFO native file type test.";
    }
}
