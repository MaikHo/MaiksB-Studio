using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Filesystem scan contract consumed by the source-import use case.</summary>
public interface IMarkdownSourceScanner
{
    /// <summary>Scans the explicitly selected root without modifying it.</summary>
    Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
        IProgress<string>? inspectedEntries = null);
}

/// <summary>Read-only boundary for listing and opening supported documents in an already granted local source.</summary>
public interface IMarkdownSourceBrowser
{
    /// <summary>Lists bounded relative Markdown and plain-text candidates without reading their contents.</summary>
    Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default);
    /// <summary>Reads one candidate under the root after repeating the scanner's path and file checks.</summary>
    Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
        CancellationToken cancellationToken = default);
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

/// <summary>Signals a known storage failure while updating the derived index, after authorization may already be committed.</summary>
public sealed class SourceIndexUnavailableException : Exception
{
    /// <summary>Creates the safe expected-failure category without exposing adapter details to presentation.</summary>
    public SourceIndexUnavailableException() : base("The derived source index is unavailable.") { }
    /// <summary>Creates the safe expected-failure category while retaining an internal diagnostic cause.</summary>
    public SourceIndexUnavailableException(Exception innerException) : base("The derived source index is unavailable.", innerException) { }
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
    /// <summary>A grant was committed but indexing failed unexpectedly.</summary>
    GrantCommittedIndexUnexpectedFailure,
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
        var fullWorkspaceRoot = workspaceRoot is null ? null : Path.GetFullPath(workspaceRoot);
        IReadOnlyList<SourceGrant> initialGrants = Array.Empty<SourceGrant>();
        if (workspaceId is not null)
        {
            if (SourcePathRules.Overlaps(fullWorkspaceRoot!, root))
                return new(ScanStatus.Excluded, SourceImportDisposition.OverlapRejected, Array.Empty<MarkdownDocument>());
            try { initialGrants = await grants!.GetSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>()); }
            if (cancellationToken.IsCancellationRequested)
                return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
            if (initialGrants.Any(grant => grant.IsEnabled && !SourcePathRules.SamePath(grant.Root, root) && SourcePathRules.Overlaps(grant.Root, root)))
                return new(ScanStatus.Excluded, SourceImportDisposition.OverlapRejected, Array.Empty<MarkdownDocument>());
        }
        MarkdownScanResult scan;
        try { scan = await _scanner.ScanAsync(root, cancellationToken, inspectedEntries).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        }
        if (cancellationToken.IsCancellationRequested)
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        if (scan.Status != ScanStatus.Complete)
            return new(scan.Status, cancellationToken.IsCancellationRequested ? SourceImportDisposition.CancelledBeforeGrant : SourceImportDisposition.ScanRejected,
                Array.Empty<MarkdownDocument>());

        if (scan.SourcePath is null || !SourcePathRules.SamePath(scan.SourcePath, root))
            return new(ScanStatus.Failed, SourceImportDisposition.ScanRejected, Array.Empty<MarkdownDocument>());
        if (workspaceId is null)
        {
            if (cancellationToken.IsCancellationRequested)
                return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
            return new(ScanStatus.Complete, SourceImportDisposition.Preview, scan.Documents.ToArray());
        }
        if (cancellationToken.IsCancellationRequested)
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        IReadOnlyList<SourceGrant> existingGrants;
        try { existingGrants = await grants!.GetSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        }
        if (cancellationToken.IsCancellationRequested)
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
        var same = existingGrants.FirstOrDefault(grant => grant.IsEnabled && SourcePathRules.SamePath(grant.Root, root));
        if (SourcePathRules.Overlaps(fullWorkspaceRoot!, root) || existingGrants.Any(grant => grant.IsEnabled && !SourcePathRules.SamePath(grant.Root, root) && SourcePathRules.Overlaps(grant.Root, root)))
            return new(ScanStatus.Excluded, SourceImportDisposition.OverlapRejected, Array.Empty<MarkdownDocument>());

        if (cancellationToken.IsCancellationRequested)
            return new(ScanStatus.Cancelled, SourceImportDisposition.CancelledBeforeGrant, Array.Empty<MarkdownDocument>());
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
            if (cancellationToken.IsCancellationRequested)
                return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexPending,
                    Array.Empty<MarkdownDocument>(), grant.SourceId);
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
                Array.Empty<MarkdownDocument>(), grant.SourceId);
        }
        catch (WorkspaceOwnerRetiredException)
        {
            return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexPending,
                Array.Empty<MarkdownDocument>(), grant.SourceId);
        }
        catch (Exception error) when (error is SourceIndexUnavailableException or IOException or UnauthorizedAccessException)
        {
            return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexPending,
                Array.Empty<MarkdownDocument>(), grant.SourceId);
        }
        catch
        {
            return new(ScanStatus.Complete, SourceImportDisposition.GrantCommittedIndexUnexpectedFailure,
                Array.Empty<MarkdownDocument>(), grant.SourceId);
        }
    }

}

/// <summary>Pure path comparison rules shared by import policy and workspace presentation transitions.</summary>
public static class SourcePathRules
{
    /// <summary>Checks canonical path equality conservatively without assuming case aliases identify one filesystem object.</summary>
    public static bool SamePath(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.Ordinal);
    /// <summary>
    /// Checks whether either path scope contains the other, using a conservative host policy for exclusion.
    /// Windows and macOS treat scope spelling case-insensitively here; Linux uses ordinal spelling. This is
    /// an exclusion policy only and does not establish physical filesystem identity.
    /// </summary>
    public static bool Overlaps(string left, string right) => Within(left, right) || Within(right, left);

    private static bool Within(string parent, string candidate)
    {
        parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        var comparison = ScopePathComparison;
        if (string.Equals(parent, candidate, comparison)) return true;
        var prefix = Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, comparison);
    }

    private static StringComparison ScopePathComparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
}
