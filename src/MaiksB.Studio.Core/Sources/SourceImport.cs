namespace MaiksB.Studio.Sources;

/// <summary>Filesystem scan contract consumed by the source-import use case.</summary>
public interface IMarkdownSourceScanner
{
    /// <summary>Scans the explicitly selected root without modifying it.</summary>
    Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
        IProgress<string>? inspectedEntries = null);
}

/// <summary>Workspace grant boundary; implementations must validate the explicit workspace identity.</summary>
public interface ISourceGrantStore
{
    /// <summary>Reads enabled and disabled grants so retries can reuse a prior source identity.</summary>
    Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken);
    /// <summary>Commits explicit authorization after the selected source has been fully scanned.</summary>
    Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken);
}

/// <summary>Derived-index boundary, separate from authoritative source grants.</summary>
public interface ISourceIndexer
{
    /// <summary>Indexes one full scan for a committed grant; safe to retry after failure.</summary>
    Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
        CancellationToken cancellationToken);
}

/// <summary>Safe, typed result of an explicit source import attempt.</summary>
public sealed record SourceImportResult(ScanStatus ScanStatus, SourceImportDisposition Disposition,
    IReadOnlyList<MarkdownDocument> Documents, string? SourceId = null);

/// <summary>Describes which persistence boundaries an import attempt reached.</summary>
public enum SourceImportDisposition
{
    /// <summary>A complete scan was returned as a read-only preview without a workspace.</summary>
    Preview,
    /// <summary>The selected workspace or another enabled source overlaps this root.</summary>
    OverlapRejected,
    /// <summary>The scan did not complete and no grant or index was changed.</summary>
    ScanRejected,
    /// <summary>An existing grant remains authoritative and its index was refreshed.</summary>
    AlreadyGrantedIndexed,
    /// <summary>A grant was committed and the derived index was refreshed.</summary>
    GrantCommittedIndexed,
    /// <summary>A grant was committed but its derived index needs a retry.</summary>
    GrantCommittedIndexPending,
    /// <summary>The operation was cancelled before authorization was committed.</summary>
    CancelledBeforeGrant
}

/// <summary>Coordinates bounded source scans, explicit grants, and separately committed indexing.</summary>
public sealed class ImportMarkdownSource
{
    private readonly IMarkdownSourceScanner _scanner;

    /// <summary>Creates the UI-independent import workflow from a bounded scanner.</summary>
    public ImportMarkdownSource(IMarkdownSourceScanner scanner)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
    }

    /// <summary>Previews without persistence when workspaceId is null; otherwise commits only a full, non-overlapping scan.</summary>
    public async Task<SourceImportResult> ExecuteAsync(string? workspaceId, string? workspaceRoot, string selectedRoot,
        ISourceGrantStore? grants, ISourceIndexer? indexer,
        CancellationToken cancellationToken = default, IProgress<string>? inspectedEntries = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selectedRoot);
        if ((workspaceId is null) != (workspaceRoot is null))
            throw new ArgumentException("Workspace identity and root must either both be explicit or both be absent.");
        if ((workspaceId is null) != (grants is null) || (workspaceId is null) != (indexer is null))
            throw new ArgumentException("Persistence adapters are required only for an explicit workspace.");
        if (workspaceId is not null) ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        if (cancellationToken.IsCancellationRequested)
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        var root = Path.GetFullPath(selectedRoot);
        MarkdownScanResult scan;
        try { scan = await _scanner.ScanAsync(root, cancellationToken, inspectedEntries).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        }
        if (scan.Status != ScanStatus.Complete)
            return new(scan.Status, cancellationToken.IsCancellationRequested ? SourceImportDisposition.CancelledBeforeGrant : SourceImportDisposition.ScanRejected,
                Array.Empty<MarkdownDocument>());

        if (workspaceId is null)
            return new(ScanStatus.Complete, SourceImportDisposition.Preview, scan.Documents.ToArray());

        var fullWorkspaceRoot = Path.GetFullPath(workspaceRoot!);
        IReadOnlyList<SourceGrant> existingGrants;
        try { existingGrants = await grants!.GetSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        }
        var same = existingGrants.FirstOrDefault(grant => grant.IsEnabled && SourcePathRules.SamePath(grant.Root, root));
        if (SourcePathRules.Overlaps(fullWorkspaceRoot, root) || existingGrants.Any(grant => grant.IsEnabled && !SourcePathRules.SamePath(grant.Root, root) && SourcePathRules.Overlaps(grant.Root, root)))
            return new(ScanStatus.Excluded, SourceImportDisposition.OverlapRejected, Array.Empty<MarkdownDocument>());

        cancellationToken.ThrowIfCancellationRequested();
        var wasGranted = same is not null;
        var grant = same ?? existingGrants.FirstOrDefault(item => !item.IsEnabled && SourcePathRules.SamePath(item.Root, root));
        grant ??= new SourceGrant(Guid.NewGuid().ToString("N"), root, IsEnabled: false);
        if (!wasGranted)
        {
            // Once the adapter returns, authorization is authoritative. Cancellation after that point must not
            // turn the outcome into a pre-commit cancellation or imply that the grant was rolled back.
            try { await grants.GrantSourceAsync(workspaceId, grant.SourceId, root, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
            }
        }
        try
        {
            await indexer!.IndexCompleteSourceAsync(workspaceId, grant.SourceId, scan, cancellationToken).ConfigureAwait(false);
            return new(ScanStatus.Complete, wasGranted ? SourceImportDisposition.AlreadyGrantedIndexed :
                SourceImportDisposition.GrantCommittedIndexed, scan.Documents.ToArray(), grant.SourceId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexPending,
                scan.Documents.ToArray(), grant.SourceId);
        }
        catch
        {
            return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexPending,
                scan.Documents.ToArray(), grant.SourceId);
        }
    }

    /// <summary>Repeats indexing for an already committed grant using a fresh complete bounded scan.</summary>
    public async Task<SourceImportResult> RetryIndexAsync(string workspaceId, string sourceId, string sourceRoot,
        ISourceGrantStore grants, ISourceIndexer indexer,
        CancellationToken cancellationToken = default, IProgress<string>? inspectedEntries = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        var root = Path.GetFullPath(sourceRoot);
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(indexer);
        var allGrants = await grants.GetSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!allGrants.Any(grant => grant.IsEnabled && grant.SourceId == sourceId && SourcePathRules.SamePath(grant.Root, root)))
            return new(ScanStatus.Excluded, SourceImportDisposition.ScanRejected, Array.Empty<MarkdownDocument>());
        var scan = await _scanner.ScanAsync(root, cancellationToken, inspectedEntries).ConfigureAwait(false);
        if (scan.Status != ScanStatus.Complete)
            return new(scan.Status, SourceImportDisposition.ScanRejected, Array.Empty<MarkdownDocument>());
        try
        {
            await indexer.IndexCompleteSourceAsync(workspaceId, sourceId, scan, cancellationToken).ConfigureAwait(false);
            return new(ScanStatus.Complete, SourceImportDisposition.AlreadyGrantedIndexed, scan.Documents.ToArray(), sourceId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexPending, Array.Empty<MarkdownDocument>(), sourceId);
        }
        catch
        {
            return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexPending, Array.Empty<MarkdownDocument>(), sourceId);
        }
    }

}

/// <summary>Pure path comparison rules shared by import policy and workspace presentation transitions.</summary>
public static class SourcePathRules
{
    /// <summary>Checks canonical path equality using the platform's usual case comparison.</summary>
    public static bool SamePath(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), PathComparison);
    /// <summary>Checks whether either explicit source root contains the other.</summary>
    public static bool Overlaps(string left, string right) => Within(left, right) || Within(right, left);

    private static bool Within(string parent, string candidate)
    {
        parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        if (string.Equals(parent, candidate, PathComparison)) return true;
        var prefix = Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, PathComparison);
    }
    private static StringComparison PathComparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
