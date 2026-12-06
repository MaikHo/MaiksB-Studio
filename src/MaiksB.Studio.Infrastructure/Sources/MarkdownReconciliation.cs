using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Infrastructure.Sources;

/// <summary>Controls whether reconciliation may infer removals from a scan.</summary>
public static class MarkdownReconciliation
{
    /// <summary>Returns existing paths eligible for removal only for a complete scan of this same explicit source.</summary>
    public static IReadOnlySet<string> RemovalsFor(MarkdownScanResult scan, string explicitSourceRoot, IEnumerable<string> existingPaths)
    {
        if (scan.Status != ScanStatus.Complete || scan.SourcePath is null || !SamePath(scan.SourcePath, explicitSourceRoot))
            return new HashSet<string>(StringComparer.Ordinal);
        var present = scan.Documents.Select(document => document.RelativePath).ToHashSet(StringComparer.Ordinal);
        return existingPaths.Where(path => !present.Contains(path)).ToHashSet(StringComparer.Ordinal);
    }

    private static bool SamePath(string left, string right)
    {
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.Ordinal);
        }
        catch (ArgumentException) { return false; }
        catch (IOException) { return false; }
    }
}
