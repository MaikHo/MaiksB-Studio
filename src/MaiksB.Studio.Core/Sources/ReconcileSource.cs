using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Describes the bounded outcome of reconciling one explicitly authorized workspace source.</summary>
public enum SourceReconciliationDisposition
{
    /// <summary>A complete, correctly bound scan was committed to the derived index.</summary>
    Indexed,
    /// <summary>The supplied workspace/session or selected source binding was inconsistent.</summary>
    InvalidBinding,
    /// <summary>The source grant is missing, disabled, or no longer bound to the selected root.</summary>
    NotAuthorized,
    /// <summary>The workspace grant state could not be read; scanning and indexing did not proceed.</summary>
    GrantUnavailable,
    /// <summary>The bounded scan did not complete or was not bound to the selected root.</summary>
    ScanRejected,
    /// <summary>The operation was cancelled before indexing was requested.</summary>
    Cancelled,
    /// <summary>The derived index was unavailable after a complete authorized scan.</summary>
    IndexUnavailable,
    /// <summary>An unexpected index failure occurred after a complete authorized scan.</summary>
    IndexFailed,
    /// <summary>The workspace resource owner was retired before this result entered the index transaction.</summary>
    OwnerRetired
}

/// <summary>Safe result of a single-source reconciliation attempt.</summary>
public sealed record SourceReconciliationResult(SourceReconciliationDisposition Disposition,
    MarkdownScanResult? Scan = null)
{
    /// <summary>Scan status for presentation; a rejected binding has no document payload.</summary>
    public ScanStatus Status => Scan?.Status ?? (Disposition == SourceReconciliationDisposition.Cancelled
        ? ScanStatus.Cancelled : ScanStatus.Failed);

    /// <summary>Documents are available only after the complete result was indexed successfully.</summary>
    public IReadOnlyList<MarkdownDocument> Documents => Disposition == SourceReconciliationDisposition.Indexed
        ? Scan?.Documents ?? Array.Empty<MarkdownDocument>() : Array.Empty<MarkdownDocument>();
}

/// <summary>Validates source authority, performs a bounded scan, rechecks authority, then commits the derived index.</summary>
public sealed class ReconcileSource
{
    private readonly IMarkdownSourceScanner _scanner;

    /// <summary>Creates the UI-independent reconciliation workflow over the bounded scanner contract.</summary>
    public ReconcileSource(IMarkdownSourceScanner scanner) =>
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));

    /// <summary>Reconciles only when the explicit session, workspace, grant, and exact canonical root agree.</summary>
    public async Task<SourceReconciliationResult> ExecuteAsync(IWorkspaceReconciliationSession session, string workspaceId,
        SourceGrant selectedGrant, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selectedGrant);
        if (string.IsNullOrWhiteSpace(workspaceId) || !string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(selectedGrant.SourceId) || string.IsNullOrWhiteSpace(selectedGrant.Root) || !selectedGrant.IsEnabled)
            return new(SourceReconciliationDisposition.InvalidBinding);

        if (cancellationToken.IsCancellationRequested)
            return new(SourceReconciliationDisposition.Cancelled);

        IReadOnlyList<SourceGrant> currentGrants;
        try { currentGrants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(SourceReconciliationDisposition.Cancelled); }
        catch (WorkspacePersistenceException)
        { return new(SourceReconciliationDisposition.GrantUnavailable); }

        if (cancellationToken.IsCancellationRequested)
            return new(SourceReconciliationDisposition.Cancelled);
        if (!IsAuthorized(currentGrants, selectedGrant))
            return new(SourceReconciliationDisposition.NotAuthorized);

        var root = Path.GetFullPath(selectedGrant.Root);
        MarkdownScanResult scan;
        try { scan = await _scanner.ForFormats(selectedGrant.Formats).ScanAsync(root, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(SourceReconciliationDisposition.Cancelled); }

        if (cancellationToken.IsCancellationRequested)
            return new(SourceReconciliationDisposition.Cancelled);
        if (scan.Status != ScanStatus.Complete || scan.SourcePath is null || !SourcePathRules.SamePath(scan.SourcePath, root))
            return new(SourceReconciliationDisposition.ScanRejected,
                new MarkdownScanResult(scan.Status == ScanStatus.Complete ? ScanStatus.Failed : scan.Status,
                    Array.Empty<MarkdownDocument>(), scan.ErrorCode));
        var boundScan = scan with
        {
            Documents = Array.AsReadOnly(scan.Documents.ToArray()),
            SourcePath = root, Grant = selectedGrant, WorkspaceId = workspaceId
        };

        try { currentGrants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(SourceReconciliationDisposition.Cancelled); }
        catch (WorkspacePersistenceException)
        { return new(SourceReconciliationDisposition.GrantUnavailable); }

        if (cancellationToken.IsCancellationRequested)
            return new(SourceReconciliationDisposition.Cancelled);
        if (!IsAuthorized(currentGrants, selectedGrant))
            return new(SourceReconciliationDisposition.NotAuthorized);

        try
        {
            await session.IndexCompleteSourceAsync(workspaceId, selectedGrant.SourceId, boundScan, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(SourceReconciliationDisposition.Cancelled); }
        catch (Exception error) when (error is SourceIndexUnavailableException or IOException or UnauthorizedAccessException)
        { return new(SourceReconciliationDisposition.IndexUnavailable); }
        catch (WorkspaceOwnerRetiredException)
        { return new(SourceReconciliationDisposition.OwnerRetired); }
        catch
        { return new(SourceReconciliationDisposition.IndexFailed); }

        if (cancellationToken.IsCancellationRequested)
            return new(SourceReconciliationDisposition.Cancelled);
        try { currentGrants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(SourceReconciliationDisposition.Cancelled); }
        catch (WorkspacePersistenceException)
        { return new(SourceReconciliationDisposition.GrantUnavailable); }

        if (cancellationToken.IsCancellationRequested)
            return new(SourceReconciliationDisposition.Cancelled);
        if (!IsAuthorized(currentGrants, selectedGrant))
            return new(SourceReconciliationDisposition.NotAuthorized);

        return new(SourceReconciliationDisposition.Indexed, boundScan);
    }

    private static bool IsAuthorized(IReadOnlyList<SourceGrant> grants, SourceGrant selectedGrant)
    {
        var current = grants.FirstOrDefault(grant => string.Equals(grant.SourceId, selectedGrant.SourceId, StringComparison.Ordinal));
        return current is { IsEnabled: true } && current.SameVersion(selectedGrant) && SourcePathRules.SamePath(current.Root, selectedGrant.Root);
    }
}
