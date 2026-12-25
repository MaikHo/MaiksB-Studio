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
    IReadOnlyList<IdenticalSourceTextCandidate> Candidates)
{
    /// <summary>Final verified identities of all unique selections, including different texts.
    /// Empty for every incomplete outcome; not an authority for a later open.</summary>
    public IReadOnlyList<OpenedSourceDocumentIdentity> VerifiedDocuments { get; init; } =
        Array.Empty<OpenedSourceDocumentIdentity>();
}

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
    /// Reads each unique selection in two phases through <see cref="BrowseSourceDocuments.OpenBatchAsync"/>,
    /// each with a fresh per-source inventory, and returns same-revision groups plus verified identities. The caller must cancel
    /// when its active workspace session is retired; results are not authorization for later display or open.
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
        if (unique.GroupBy(selection => selection.Source.SourceId, StringComparer.Ordinal)
            .Any(group => group.Any(selection => !SameGrant(selection.Source, group.First().Source))))
            return Empty(FindIdenticalSourceTextCandidatesDisposition.InvalidSelection);

        // Keep these as separate phases so phase two uses a fresh bounded inventory per source.
        var first = await ReadPhaseAsync(session, workspaceId, currentScope, unique, cancellationToken)
            .ConfigureAwait(false);
        if (first.Disposition != FindIdenticalSourceTextCandidatesDisposition.Complete)
            return Empty(first.Disposition);
        var second = await ReadPhaseAsync(session, workspaceId, currentScope, unique, cancellationToken)
            .ConfigureAwait(false);
        if (second.Disposition != FindIdenticalSourceTextCandidatesDisposition.Complete)
            return Empty(second.Disposition);
        if (first.Identities.Count != second.Identities.Count)
            return Empty(FindIdenticalSourceTextCandidatesDisposition.Unavailable);
        for (var index = 0; index < first.Identities.Count; index++)
        {
            if (!string.Equals(first.Identities[index].Revision, second.Identities[index].Revision,
                    StringComparison.Ordinal))
                return Empty(FindIdenticalSourceTextCandidatesDisposition.RevisionChanged);
        }

        if (!string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal))
            return Empty(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized);
        if (cancellationToken.IsCancellationRequested)
            return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
        IReadOnlyList<SourceGrant> finalGrants;
        try
        {
            finalGrants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled); }
        catch (Exception error) when (IsExpected(error))
        { return Empty(FindIdenticalSourceTextCandidatesDisposition.Unavailable); }
        if (cancellationToken.IsCancellationRequested)
            return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
        if (!string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
            unique.Any(selection => !HasUniqueCurrentGrant(finalGrants, selection.Source)))
            return Empty(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized);
        if (cancellationToken.IsCancellationRequested)
            return Empty(FindIdenticalSourceTextCandidatesDisposition.Cancelled);

        var groups = second.Identities
            .GroupBy(identity => identity.Revision, StringComparer.Ordinal)
            .Where(group => group.Select(identity => (identity.SourceId, identity.RelativePath)).Distinct().Count() > 1)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new IdenticalSourceTextCandidate(group.Key,
                group.OrderBy(identity => identity.SourceId, StringComparer.Ordinal)
                    .ThenBy(identity => identity.RelativePath, StringComparer.Ordinal)
                    .Select(identity => new IdenticalSourceTextEvidence(
                        identity.SourceId, identity.RelativePath, identity.Revision)).ToArray()))
            .ToArray();
        return new(FindIdenticalSourceTextCandidatesDisposition.Complete, groups)
        { VerifiedDocuments = Array.AsReadOnly(second.Identities.ToArray()) };
    }

    private async Task<PhaseResult> ReadPhaseAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        IReadOnlyList<SourceGrant> currentScope, IReadOnlyList<SelectedSourceDocument> selections,
        CancellationToken cancellationToken)
    {
        var identities = new List<OpenedSourceDocumentIdentity>(selections.Count);
        foreach (var sourceGroup in selections.GroupBy(item => item.Source.SourceId, StringComparer.Ordinal))
        {
            if (cancellationToken.IsCancellationRequested)
                return Phase(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
            if (!string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal))
                return Phase(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized);
            var sourceSelections = sourceGroup.ToArray();
            var batch = await browser.OpenBatchAsync(session, workspaceId, sourceSelections[0].Source,
                currentScope, sourceSelections.Select(item => item.Candidate).ToArray(), cancellationToken)
                .ConfigureAwait(false);
            if (batch.Disposition == BrowseSourceDisposition.Cancelled || cancellationToken.IsCancellationRequested)
                return Phase(FindIdenticalSourceTextCandidatesDisposition.Cancelled);
            if (batch.Disposition == BrowseSourceDisposition.NotAuthorized)
                return Phase(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized);
            if (batch.Disposition != BrowseSourceDisposition.Complete ||
                batch.OpenedDocuments.Count != sourceSelections.Length)
                return Phase(FindIdenticalSourceTextCandidatesDisposition.Unavailable);
            for (var index = 0; index < sourceSelections.Length; index++)
            {
                if (!MatchesSelection(batch.OpenedDocuments[index], workspaceId, sourceSelections[index]))
                    return Phase(FindIdenticalSourceTextCandidatesDisposition.Unavailable);
                identities.Add(batch.OpenedDocuments[index]);
            }
        }
        return new(FindIdenticalSourceTextCandidatesDisposition.Complete, identities);
    }

    private static bool SameDocument(SelectedSourceDocument left, SelectedSourceDocument right) =>
        string.Equals(left.Source.SourceId, right.Source.SourceId, StringComparison.Ordinal) &&
        string.Equals(left.Candidate.RelativePath, right.Candidate.RelativePath, StringComparison.Ordinal);

    private static bool HasUniqueCurrentGrant(IReadOnlyList<SourceGrant> grants, SourceGrant expected)
    {
        var matches = grants.Where(grant => string.Equals(grant.SourceId, expected.SourceId,
            StringComparison.Ordinal)).Take(2).ToArray();
        return matches.Length == 1 && matches[0].IsEnabled && SameGrant(matches[0], expected);
    }

    private static bool SameGrant(SourceGrant left, SourceGrant right)
    {
        if (left.IsEnabled != right.IsEnabled || string.IsNullOrWhiteSpace(left.Root) ||
            string.IsNullOrWhiteSpace(right.Root)) return false;
        try { return left.SameVersion(right) && SourcePathRules.SamePath(left.Root, right.Root); }
        catch (Exception error) when (error is ArgumentException or IOException) { return false; }
    }

    private static bool MatchesSelection(OpenedSourceDocumentIdentity identity, string workspaceId,
        SelectedSourceDocument selection) =>
        string.Equals(identity.WorkspaceId, workspaceId, StringComparison.Ordinal) &&
        string.Equals(identity.SourceId, selection.Source.SourceId, StringComparison.Ordinal) &&
        string.Equals(identity.RelativePath, selection.Candidate.RelativePath, StringComparison.Ordinal);

    private static bool IsExpected(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException;

    private static PhaseResult Phase(FindIdenticalSourceTextCandidatesDisposition disposition) =>
        new(disposition, Array.Empty<OpenedSourceDocumentIdentity>());

    private sealed record PhaseResult(FindIdenticalSourceTextCandidatesDisposition Disposition,
        IReadOnlyList<OpenedSourceDocumentIdentity> Identities);

    private static FindIdenticalSourceTextCandidatesResult Empty(FindIdenticalSourceTextCandidatesDisposition disposition) =>
        new(disposition, Array.Empty<IdenticalSourceTextCandidate>());
}
