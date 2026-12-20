using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>A document explicitly selected by the user from a currently granted source.</summary>
public sealed record SelectedSourceDocument(SourceGrant Source, MarkdownDocumentCandidate Candidate);

/// <summary>Minimal evidence for one document whose current read matched another selected document.</summary>
public sealed record IdenticalSourceTextEvidence(string SourceId, string RelativePath, string Revision);

/// <summary>A group of distinct selected documents with the same revision of their currently read text.</summary>
public sealed record IdenticalSourceTextCandidate(string Revision,
    IReadOnlyList<IdenticalSourceTextEvidence> Documents);

/// <summary>Safe outcome of checking explicitly selected documents for exactly equal read text.</summary>
public sealed record FindIdenticalSourceTextCandidatesResult(
    FindIdenticalSourceTextCandidatesDisposition Disposition,
    IReadOnlyList<IdenticalSourceTextCandidate> Candidates);

/// <summary>Whether an explicit identical-text check completed or was refused.</summary>
public enum FindIdenticalSourceTextCandidatesDisposition
{
    /// <summary>All selected reads and their final revalidation completed; an empty candidate list is valid.</summary>
    Complete,
    /// <summary>The selection exceeded the fixed input bound or contained conflicting identities.</summary>
    InvalidSelection,
    /// <summary>A current workspace grant or host scope did not authorize a selected document.</summary>
    NotAuthorized,
    /// <summary>A selected document could not be read and revalidated through the authorized browser.</summary>
    Unavailable,
    /// <summary>A selected document changed between the first and final authorized read.</summary>
    RevisionChanged,
    /// <summary>The operation was cancelled; no partial candidates are returned.</summary>
    Cancelled
}

/// <summary>
/// Checks only an explicit, bounded selection for identical current text through the authorized source browser.
/// A matching revision is evidence of equal read text, not a decision to merge, replace, or prefer either document.
/// </summary>
public sealed class FindIdenticalSourceTextCandidates(BrowseSourceDocuments browser)
{
    /// <summary>The maximum number of explicit document selections in one operation.</summary>
    public const int MaximumSelectedDocuments = 128;

    /// <summary>
    /// Reopens each unique selection through <see cref="BrowseSourceDocuments.OpenAsync"/> and returns only
    /// same-revision groups. The caller must cancel when its active workspace session is retired; the results
    /// are scoped to this call and are not authorization for a later display or open.
    /// </summary>
    public async Task<FindIdenticalSourceTextCandidatesResult> ExecuteAsync(
        IWorkspaceSourceGrantReader session, string workspaceId, IReadOnlyList<SourceGrant> currentScope,
        IReadOnlyList<SelectedSourceDocument> selectedDocuments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(currentScope);
        ArgumentNullException.ThrowIfNull(selectedDocuments);
        if (selectedDocuments.Count > MaximumSelectedDocuments ||
            selectedDocuments.Any(item => item is null || item.Source is null || item.Candidate is null))
            return Empty(FindIdenticalSourceTextCandidatesDisposition.InvalidSelection);
        if (!string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal))
            return Empty(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized);

        var selections = selectedDocuments
            .OrderBy(item => item.Source.SourceId, StringComparer.Ordinal)
            .ThenBy(item => item.Candidate.RelativePath, StringComparer.Ordinal)
            .ThenBy(item => item.Candidate.Length)
            .ToArray();
        var unique = new List<SelectedSourceDocument>(selections.Length);
        foreach (var selection in selections)
        {
            if (unique.Count > 0 && SameDocument(unique[^1], selection))
            {
                if (!SameGrant(unique[^1].Source, selection.Source) ||
                    unique[^1].Candidate.Length != selection.Candidate.Length)
                    return Empty(FindIdenticalSourceTextCandidatesDisposition.InvalidSelection);
                continue;
            }
            unique.Add(selection);
        }

        var identities = new List<OpenedSourceDocumentIdentity>(unique.Count);
        foreach (var selection in unique)
        {
            if (cancellationToken.IsCancellationRequested)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
            var opened = await browser.OpenAsync(session, workspaceId, selection.Source, currentScope,
                selection.Candidate, cancellationToken).ConfigureAwait(false);
            if (opened.Disposition == BrowseSourceDisposition.Cancelled || cancellationToken.IsCancellationRequested)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
            if (opened.Disposition == BrowseSourceDisposition.NotAuthorized)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized);
            if (opened.Disposition != BrowseSourceDisposition.Complete || opened.OpenedDocumentIdentity is null)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Unavailable);

            var identity = opened.OpenedDocumentIdentity;
            if (!MatchesSelection(identity, workspaceId, selection))
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Unavailable);
            identities.Add(identity);
        }

        // Reopen every item through the same current grant/list/read checks before exposing a result. This
        // discards a mixed snapshot if an earlier source was revoked or its text changed during the operation.
        for (var index = 0; index < unique.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
            var selected = unique[index];
            var confirmed = await browser.OpenAsync(session, workspaceId, selected.Source, currentScope,
                selected.Candidate, cancellationToken).ConfigureAwait(false);
            if (confirmed.Disposition == BrowseSourceDisposition.Cancelled || cancellationToken.IsCancellationRequested)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
            if (confirmed.Disposition == BrowseSourceDisposition.NotAuthorized)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized);
            if (confirmed.Disposition != BrowseSourceDisposition.Complete || confirmed.OpenedDocumentIdentity is null)
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Unavailable);
            if (!MatchesSelection(confirmed.OpenedDocumentIdentity, workspaceId, selected))
                return Empty(FindIdenticalSourceTextCandidatesDisposition.Unavailable);
            if (!string.Equals(identities[index].Revision, confirmed.OpenedDocumentIdentity.Revision,
                    StringComparison.Ordinal))
                return Empty(FindIdenticalSourceTextCandidatesDisposition.RevisionChanged);
        }
        if (cancellationToken.IsCancellationRequested)
            return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);

        var groups = identities
            .GroupBy(identity => identity.Revision, StringComparer.Ordinal)
            .Where(group => group.Select(identity => (identity.SourceId, identity.RelativePath)).Distinct().Count() > 1)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new IdenticalSourceTextCandidate(group.Key,
                group.OrderBy(identity => identity.SourceId, StringComparer.Ordinal)
                    .ThenBy(identity => identity.RelativePath, StringComparer.Ordinal)
                    .Select(identity => new IdenticalSourceTextEvidence(
                        identity.SourceId, identity.RelativePath, identity.Revision)).ToArray()))
            .ToArray();
        return new(FindIdenticalSourceTextCandidatesDisposition.Complete, groups);
    }

    private static bool SameDocument(SelectedSourceDocument left, SelectedSourceDocument right) =>
        string.Equals(left.Source.SourceId, right.Source.SourceId, StringComparison.Ordinal) &&
        string.Equals(left.Candidate.RelativePath, right.Candidate.RelativePath, StringComparison.Ordinal);

    private static bool SameGrant(SourceGrant left, SourceGrant right)
    {
        if (left.IsEnabled != right.IsEnabled || string.IsNullOrWhiteSpace(left.Root) ||
            string.IsNullOrWhiteSpace(right.Root)) return false;
        try { return SourcePathRules.SamePath(left.Root, right.Root); }
        catch (Exception error) when (error is ArgumentException or IOException) { return false; }
    }

    private static bool MatchesSelection(OpenedSourceDocumentIdentity identity, string workspaceId,
        SelectedSourceDocument selection) =>
        string.Equals(identity.WorkspaceId, workspaceId, StringComparison.Ordinal) &&
        string.Equals(identity.SourceId, selection.Source.SourceId, StringComparison.Ordinal) &&
        string.Equals(identity.RelativePath, selection.Candidate.RelativePath, StringComparison.Ordinal);

    private static FindIdenticalSourceTextCandidatesResult Empty(FindIdenticalSourceTextCandidatesDisposition disposition) =>
        new(disposition, Array.Empty<IdenticalSourceTextCandidate>());
}
