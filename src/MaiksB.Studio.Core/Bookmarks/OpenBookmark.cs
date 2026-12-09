using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Bookmarks;

/// <summary>Safe outcome when reopening a stored bookmark against current source authority.</summary>
public enum OpenBookmarkStatus
{
    /// <summary>The current document matched the saved revision and is available to the caller.</summary>
    Opened,
    /// <summary>The current document exists but its content revision differs from the saved reference.</summary>
    Changed,
    /// <summary>A complete current listing did not contain the saved relative path.</summary>
    Missing,
    /// <summary>The source grant still exists but has been disabled in the authoritative workspace.</summary>
    Revoked,
    /// <summary>The active workspace or source grant does not authorize this reference.</summary>
    NotAuthorized,
    /// <summary>The supplied session belongs to a different workspace.</summary>
    WorkspaceMismatch,
    /// <summary>Current source information was incomplete, ambiguous, or unavailable.</summary>
    Unavailable,
    /// <summary>The source listing contained more than one matching path.</summary>
    Ambiguous,
    /// <summary>The caller cancelled the operation.</summary>
    Cancelled
}

/// <summary>Outcome of reopening a bookmark; document text is present only for an exact revision match.</summary>
public sealed record OpenBookmarkResult(OpenBookmarkStatus Status, MarkdownDocument? Document = null);

/// <summary>Reopens a bookmark using the current workspace grant and the existing safe source-browser path.</summary>
public sealed class OpenBookmark
{
    private readonly BrowseSourceDocuments _browser;

    /// <summary>Creates a bookmark opener over the established safe browser workflow.</summary>
    public OpenBookmark(BrowseSourceDocuments browser) =>
        _browser = browser ?? throw new ArgumentNullException(nameof(browser));

    /// <summary>Opens only the exact saved path and revision from a currently authorized source.</summary>
    public async Task<OpenBookmarkResult> ExecuteAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        BookmarkReference reference, IReadOnlyList<SourceGrant> authorizedSourceScope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(authorizedSourceScope);

        if (!BookmarkReference.TryCreate(reference.WorkspaceId, reference.SourceId, reference.RelativePath,
                reference.Revision, out _))
            return new(OpenBookmarkStatus.Unavailable);
        if (!string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
            !string.Equals(reference.WorkspaceId.Value, workspaceId, StringComparison.Ordinal))
            return new(OpenBookmarkStatus.WorkspaceMismatch);
        if (cancellationToken.IsCancellationRequested)
            return new(OpenBookmarkStatus.Cancelled);

        IReadOnlyList<SourceGrant> currentGrants;
        try
        {
            currentGrants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(OpenBookmarkStatus.Cancelled);
        }
        catch (WorkspacePersistenceException)
        {
            return new(OpenBookmarkStatus.Unavailable);
        }
        if (cancellationToken.IsCancellationRequested)
            return new(OpenBookmarkStatus.Cancelled);

        var storedGrants = currentGrants.Where(grant =>
            string.Equals(grant.SourceId, reference.SourceId, StringComparison.Ordinal)).ToArray();
        if (storedGrants.Length > 1)
            return new(OpenBookmarkStatus.Ambiguous);
        if (storedGrants.Length == 1 && !storedGrants[0].IsEnabled)
            return new(OpenBookmarkStatus.Revoked);

        var scope = authorizedSourceScope.ToArray();
        var grants = scope.Where(grant => grant.IsEnabled &&
            string.Equals(grant.SourceId, reference.SourceId, StringComparison.Ordinal)).ToArray();
        if (grants.Length == 0)
            return new(OpenBookmarkStatus.NotAuthorized);
        if (grants.Length != 1)
            return new(OpenBookmarkStatus.Ambiguous);

        var listing = await _browser.ListAsync(session, workspaceId, grants[0], scope, cancellationToken)
            .ConfigureAwait(false);
        if (listing.Disposition == BrowseSourceDisposition.Cancelled || cancellationToken.IsCancellationRequested)
            return new(OpenBookmarkStatus.Cancelled);
        if (listing.Disposition == BrowseSourceDisposition.NotAuthorized)
            return new(OpenBookmarkStatus.NotAuthorized);
        if (listing.Disposition is not (BrowseSourceDisposition.Complete or BrowseSourceDisposition.Incomplete))
            return new(OpenBookmarkStatus.Unavailable);

        var matches = listing.Candidates.Where(candidate =>
            string.Equals(candidate.RelativePath, reference.RelativePath, StringComparison.Ordinal)).ToArray();
        if (matches.Length > 1)
            return new(OpenBookmarkStatus.Ambiguous);
        if (matches.Length == 0)
            return listing.Disposition == BrowseSourceDisposition.Complete
                ? new(OpenBookmarkStatus.Missing)
                : new(OpenBookmarkStatus.Unavailable);

        var opened = await _browser.OpenAsync(session, workspaceId, grants[0], scope, matches[0], cancellationToken)
            .ConfigureAwait(false);
        if (opened.Disposition == BrowseSourceDisposition.Cancelled || cancellationToken.IsCancellationRequested)
            return new(OpenBookmarkStatus.Cancelled);
        if (opened.Disposition == BrowseSourceDisposition.NotAuthorized)
            return new(OpenBookmarkStatus.NotAuthorized);
        if (opened.Disposition != BrowseSourceDisposition.Complete || opened.Document is null ||
            opened.OpenedDocumentIdentity is null)
            return new(OpenBookmarkStatus.Unavailable);

        var identity = opened.OpenedDocumentIdentity;
        if (!string.Equals(identity.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
            !string.Equals(identity.SourceId, reference.SourceId, StringComparison.Ordinal) ||
            !string.Equals(identity.RelativePath, reference.RelativePath, StringComparison.Ordinal) ||
            !string.Equals(opened.Document.RelativePath, reference.RelativePath, StringComparison.Ordinal))
            return new(OpenBookmarkStatus.Unavailable);
        if (!string.Equals(identity.Revision, reference.Revision, StringComparison.Ordinal))
            return new(OpenBookmarkStatus.Changed);

        return new(OpenBookmarkStatus.Opened, opened.Document);
    }
}
