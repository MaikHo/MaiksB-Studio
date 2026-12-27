using System.Security.Cryptography;
using System.Text;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Search;

/// <summary>Safe outcome of opening one revision-bound search result.</summary>
public enum OpenSearchHitDisposition
{
    /// <summary>The hit still matches a document in a complete scan bound to its active grant.</summary>
    Opened,
    /// <summary>A complete bound scan no longer contains the relative path or its content revision changed.</summary>
    Stale,
    /// <summary>The bounded scan could not provide an eligible complete result.</summary>
    Unavailable,
    /// <summary>The explicit workspace, host scope, or active grant did not authorize this hit.</summary>
    NotAuthorized,
    /// <summary>The operation was cancelled by its caller.</summary>
    Cancelled,
    /// <summary>A known workspace persistence failure prevented validation.</summary>
    ExpectedFailure,
    /// <summary>An unexpected scanner or adapter failure prevented a safe result.</summary>
    UnexpectedFailure
}

/// <summary>Result of validating a hit; document data is present only for an opened result.</summary>
/// <param name="Disposition">The safe, typed opening outcome.</param>
/// <param name="Grant">The active grant rechecked before and after the scan.</param>
/// <param name="Scan">The complete root-bound scan for a matching opened document.</param>
/// <param name="Document">The exact relative-path document whose revision was checked.</param>
/// <param name="ScanStatus">A safe scan category for unavailable scans.</param>
/// <param name="OpenedWorkspaceId">The explicitly validated workspace on a successful open result.</param>
/// <param name="OpenedDocumentIdentity">Minimal identity and revision emitted by a successful open.</param>
public sealed record OpenSearchHitResult(OpenSearchHitDisposition Disposition, SourceGrant? Grant = null,
    MarkdownScanResult? Scan = null, MarkdownDocument? Document = null, ScanStatus? ScanStatus = null,
    string? OpenedWorkspaceId = null, OpenedSourceDocumentIdentity? OpenedDocumentIdentity = null);

/// <summary>Checks a search hit against explicit workspace/source authority and one complete bounded scan.</summary>
public sealed class OpenSearchHit
{
    private readonly IMarkdownSourceScanner _scanner;

    /// <summary>Creates the UI-independent hit-opening workflow.</summary>
    public OpenSearchHit(IMarkdownSourceScanner scanner) =>
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));

    /// <summary>Opens only a hit inside the explicit workspace and host scope after rechecking its active grant.</summary>
    public async Task<OpenSearchHitResult> ExecuteAsync(IWorkspaceSourceGrantReader session, string workspaceId, SearchHit hit,
        IReadOnlyCollection<SourceGrant> authorizedSourceScope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentNullException.ThrowIfNull(authorizedSourceScope);

        if (cancellationToken.IsCancellationRequested)
            return new(OpenSearchHitDisposition.Cancelled);
        if (string.IsNullOrWhiteSpace(workspaceId) ||
            !string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
            !string.Equals(hit.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(hit.SourceId) ||
            !SourceDocumentPathRules.TryCanonicalizeNativeScanPath(hit.RelativePath, out var canonicalHitPath) ||
            string.IsNullOrWhiteSpace(hit.Revision))
            return new(OpenSearchHitDisposition.NotAuthorized);

        var authorizedGrant = FindUniqueGrant(authorizedSourceScope, hit.SourceId);
        if (authorizedGrant is not { IsEnabled: true } || string.IsNullOrWhiteSpace(authorizedGrant.Root))
            return new(OpenSearchHitDisposition.NotAuthorized);

        try
        {
            var grants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return new(OpenSearchHitDisposition.Cancelled);
            var currentGrant = FindMatchingGrant(grants, authorizedGrant);
            if (currentGrant is null)
                return new(OpenSearchHitDisposition.NotAuthorized);

            var scan = await _scanner.ForFormats(currentGrant.Formats).ScanAsync(currentGrant.Root, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return new(OpenSearchHitDisposition.Cancelled);

            grants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return new(OpenSearchHitDisposition.Cancelled);
            currentGrant = FindMatchingGrant(grants, authorizedGrant);
            if (currentGrant is null)
                return new(OpenSearchHitDisposition.NotAuthorized);

            if (scan.Status != ScanStatus.Complete)
                return new(OpenSearchHitDisposition.Unavailable, currentGrant, ScanStatus: scan.Status);
            if (scan.SourcePath is null || !SameRoot(scan.SourcePath, currentGrant.Root))
                return new(OpenSearchHitDisposition.Unavailable, currentGrant, ScanStatus: ScanStatus.Failed);

            var documents = Array.AsReadOnly(scan.Documents.ToArray());
            var matchingDocuments = documents.Where(item =>
                string.Equals(item.RelativePath, hit.RelativePath, StringComparison.Ordinal)).ToArray();
            if (cancellationToken.IsCancellationRequested)
                return new(OpenSearchHitDisposition.Cancelled);
            if (matchingDocuments.Length != 1)
                return new(OpenSearchHitDisposition.Stale, currentGrant);

            var document = matchingDocuments[0];
            if (!SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var canonicalDocumentPath) ||
                !string.Equals(canonicalDocumentPath, canonicalHitPath, StringComparison.Ordinal))
                return new(OpenSearchHitDisposition.Stale, currentGrant);
            if (!string.Equals(DocumentRevision.Compute(document.Content), hit.Revision, StringComparison.Ordinal))
                return new(OpenSearchHitDisposition.Stale, currentGrant);
            if (!OpenedSourceDocumentIdentity.TryCreate(workspaceId, currentGrant.SourceId,
                    canonicalDocumentPath, hit.Revision, out var openedDocumentIdentity))
                return new(OpenSearchHitDisposition.Stale, currentGrant);

            var boundScan = scan with { Documents = documents, SourcePath = currentGrant.Root,
                WorkspaceId = workspaceId, Grant = currentGrant };
            return new(OpenSearchHitDisposition.Opened, currentGrant, boundScan, document,
                ScanStatus: ScanStatus.Complete, OpenedWorkspaceId: workspaceId,
                OpenedDocumentIdentity: openedDocumentIdentity);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(OpenSearchHitDisposition.Cancelled);
        }
        catch (WorkspacePersistenceException)
        {
            return new(OpenSearchHitDisposition.ExpectedFailure);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(OpenSearchHitDisposition.ExpectedFailure);
        }
        catch
        {
            return new(OpenSearchHitDisposition.UnexpectedFailure);
        }
    }

    private static SourceGrant? FindMatchingGrant(IReadOnlyList<SourceGrant> grants, SourceGrant expected)
    {
        var current = FindUniqueGrant(grants, expected.SourceId);
        return current is { IsEnabled: true } && current.SameVersion(expected) && SameRoot(current.Root, expected.Root) ? current : null;
    }

    private static SourceGrant? FindUniqueGrant(IEnumerable<SourceGrant> grants, string sourceId)
    {
        // Count all entries, including disabled ones; conflicting or duplicate authority must fail closed.
        var matches = grants.Where(grant => string.Equals(grant.SourceId, sourceId, StringComparison.Ordinal))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool SameRoot(string left, string right)
    {
        try { return SourcePathRules.SamePath(left, right); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return false; }
    }
}

/// <summary>Computes the content revision stored with and compared against SQLite search hits.</summary>
public static class DocumentRevision
{
    /// <summary>Returns the lowercase hexadecimal SHA-256 revision of UTF-8 document content.</summary>
    public static string Compute(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return OpenedSourceDocumentIdentity.ComputeRevision(content);
    }
}
