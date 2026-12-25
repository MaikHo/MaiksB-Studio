using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Outcome of a source listing or opening attempt.</summary>
public enum BrowseSourceDisposition
{
    /// <summary>Operation completed successfully.</summary>
    Complete,
    /// <summary>Some bounded candidates are available, but traversal stopped at a configured limit.</summary>
    Incomplete,
    /// <summary>Source is currently unreadable or outside the allowed local path policy.</summary>
    Unavailable,
    /// <summary>Operation was cancelled.</summary>
    Cancelled,
    /// <summary>Current source grant or host scope no longer authorizes the operation.</summary>
    NotAuthorized,
    /// <summary>An unexpected or unclassified failure occurred.</summary>
    Failed
}

/// <summary>Bounded metadata returned for one authorized source.</summary>
public sealed record BrowseSourceListResult(BrowseSourceDisposition Disposition,
    IReadOnlyList<MarkdownDocumentCandidate> Candidates, string? ErrorCode = null);

/// <summary>Result of opening one candidate from the current bounded source listing.</summary>
public sealed record BrowseSourceDocumentResult(BrowseSourceDisposition Disposition, MarkdownDocument? Document,
    string? ErrorCode = null, OpenedSourceDocumentIdentity? OpenedDocumentIdentity = null);

/// <summary>Outcome of opening explicit candidates from one source against one bounded inventory.</summary>
public sealed record BrowseSourceBatchResult(BrowseSourceDisposition Disposition,
    IReadOnlyList<OpenedSourceDocumentIdentity> OpenedDocuments);

/// <summary>Classification of a relative link against one candidate snapshot, not the live filesystem.</summary>
public enum RelativeLinkDisposition
{
    /// <summary>The target is unsafe or unsupported.</summary>
    Invalid,
    /// <summary>No matching target appears in the supplied candidate list.</summary>
    NotListed,
    /// <summary>More than one entry has the same canonical target path.</summary>
    Ambiguous,
    /// <summary>Exactly one candidate was found.</summary>
    Resolved
}

/// <summary>A relative link classification; only a resolved result contains a candidate.</summary>
public readonly record struct RelativeLinkResolution(RelativeLinkDisposition Disposition, MarkdownDocumentCandidate? Candidate = null);

/// <summary>Lists and opens a document only while its workspace-bound source grant remains current.</summary>
public sealed class BrowseSourceDocuments(IMarkdownSourceBrowser browser)
{
    /// <summary>Resolves one explicit relative Markdown target from the origin directory to one listed candidate.</summary>
    public static MarkdownDocumentCandidate? ResolveRelativeTarget(string originRelativePath, string target,
        IReadOnlyList<MarkdownDocumentCandidate> candidates) =>
        ClassifyRelativeTarget(originRelativePath, target, candidates).Candidate;

    /// <summary>Distinguishes an unsafe, unlisted, ambiguous or unique target without granting access or opening anything.</summary>
    public static RelativeLinkResolution ClassifyRelativeTarget(string originRelativePath, string target,
        IReadOnlyList<MarkdownDocumentCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(originRelativePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(candidates);
        if (!IsSafeRelativePath(originRelativePath) || !IsSafeTarget(target)) return new(RelativeLinkDisposition.Invalid);
        var parts = originRelativePath.Split('/').SkipLast(1).ToList();
        foreach (var segment in target.Split('/'))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (parts.Count == 0) return new(RelativeLinkDisposition.Invalid);
                parts.RemoveAt(parts.Count - 1);
            }
            else parts.Add(segment);
        }
        var resolved = string.Join('/', parts);
        if (resolved.Length == 0) return new(RelativeLinkDisposition.Invalid);
        MarkdownDocumentCandidate? match = null;
        foreach (var candidate in candidates)
        {
            if (!string.Equals(candidate.RelativePath, resolved, StringComparison.Ordinal)) continue;
            if (match is not null) return new(RelativeLinkDisposition.Ambiguous);
            match = candidate;
        }
        return match is null ? new(RelativeLinkDisposition.NotListed) : new(RelativeLinkDisposition.Resolved, match);
    }

    private static bool IsSafeRelativePath(string path) => IsSafeTarget(path) && !path.Split('/').Any(s => s is "." or "..");
    private static bool IsSafeTarget(string path) => !string.IsNullOrWhiteSpace(path) && !path.StartsWith('/') &&
        !path.StartsWith('\\') && !path.Contains('\\') && !path.Contains('%') && !path.Contains(':') &&
        !path.Contains('?') && !path.Contains('#') && !path.Any(char.IsControl) &&
        path.Split('/').All(IsSafeSegment);
    private static bool IsSafeSegment(string segment) => segment.Length > 0 &&
        (segment is "." or ".." || !segment.EndsWith('.') && !segment.EndsWith(' ') && !segment.Any(char.IsWhiteSpace));

    /// <summary>Lists bounded relative candidates for a source in the current host scope.</summary>
    public async Task<BrowseSourceListResult> ListAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        SourceGrant selected, IReadOnlyList<SourceGrant> currentScope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(currentScope);
        if (!IsCurrentScope(session, workspaceId, selected, currentScope))
            return new(BrowseSourceDisposition.NotAuthorized, Array.Empty<MarkdownDocumentCandidate>());
        try
        {
            var before = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken).ConfigureAwait(false);
            if (before is null || !SameGrant(before, selected))
                return new(BrowseSourceDisposition.NotAuthorized, Array.Empty<MarkdownDocumentCandidate>());
            var listing = await browser.ForFormats(before.Formats).ListAsync(before.Root, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var after = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken).ConfigureAwait(false);
            if (after is null || !SameGrant(after, before) || listing.SourcePath is null || !SourcePathRules.SamePath(listing.SourcePath, before.Root))
                return new(BrowseSourceDisposition.NotAuthorized, Array.Empty<MarkdownDocumentCandidate>());
            return Map(listing);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(BrowseSourceDisposition.Cancelled, Array.Empty<MarkdownDocumentCandidate>()); }
        catch (Exception error) when (IsExpected(error))
        { return new(BrowseSourceDisposition.Unavailable, Array.Empty<MarkdownDocumentCandidate>(), SafeCode(error)); }
    }

    /// <summary>Re-lists and revalidates a candidate before reading only its selected text.</summary>
    public async Task<BrowseSourceDocumentResult> OpenAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        SourceGrant selected, IReadOnlyList<SourceGrant> currentScope, MarkdownDocumentCandidate candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(currentScope);
        ArgumentNullException.ThrowIfNull(candidate);
        if (!IsCurrentScope(session, workspaceId, selected, currentScope))
            return new(BrowseSourceDisposition.NotAuthorized, null);
        try
        {
            var before = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken).ConfigureAwait(false);
            if (before is null || !SameGrant(before, selected)) return new(BrowseSourceDisposition.NotAuthorized, null);
            var listing = await browser.ForFormats(before.Formats).ListAsync(before.Root, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (listing.Status is not (ScanStatus.Complete or ScanStatus.Incomplete))
                return new(MapStatus(listing.Status), null, listing.ErrorCode);
            if (listing.SourcePath is null || !SourcePathRules.SamePath(listing.SourcePath, before.Root))
                return new(BrowseSourceDisposition.NotAuthorized, null);
            if (!SourceDocumentPathRules.IsCanonicalIdentityPath(candidate.RelativePath))
                return new(BrowseSourceDisposition.Unavailable, null, "invalid-path");
            var matchingPathCandidates = listing.Candidates.Where(item =>
                string.Equals(item.RelativePath, candidate.RelativePath, StringComparison.Ordinal)).ToArray();
            if (matchingPathCandidates.Length > 1)
                return new(BrowseSourceDisposition.Unavailable, null, "candidate-ambiguous");
            var current = matchingPathCandidates.SingleOrDefault(item => item.Length == candidate.Length);
            var immediatelyBeforeOpen = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken).ConfigureAwait(false);
            if (immediatelyBeforeOpen is null || !SameGrant(immediatelyBeforeOpen, before))
                return new(BrowseSourceDisposition.NotAuthorized, null);
            cancellationToken.ThrowIfCancellationRequested();
            if (current is null)
                return new(BrowseSourceDisposition.Unavailable, null, "candidate-unavailable");
            var document = await browser.ForFormats(before.Formats).OpenAsync(before.Root, current, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var after = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken).ConfigureAwait(false);
            if (after is null || !SameGrant(after, before)) return new(BrowseSourceDisposition.NotAuthorized, null);
            if (document is null || !string.Equals(document.RelativePath, current.RelativePath, StringComparison.Ordinal))
                return new(BrowseSourceDisposition.Unavailable, null, "document-unavailable");
            if (!OpenedSourceDocumentIdentity.TryCreateFromContent(workspaceId, selected.SourceId,
                    document.RelativePath, document.Content, out var openedDocumentIdentity))
                return new(BrowseSourceDisposition.Unavailable, null, "invalid-document-identity");
            return new(BrowseSourceDisposition.Complete, document, OpenedDocumentIdentity: openedDocumentIdentity);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(BrowseSourceDisposition.Cancelled, null); }
        catch (Exception error) when (IsExpected(error))
        { return new(BrowseSourceDisposition.Unavailable, null, SafeCode(error)); }
    }

    /// <summary>
    /// Opens only the supplied candidates from one bounded inventory of the current source. The active grant and
    /// workspace scope are checked before and after each content read. The inventory is metadata only and is not
    /// reused by a later batch call or phase.
    /// </summary>
    public async Task<BrowseSourceBatchResult> OpenBatchAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        SourceGrant selected, IReadOnlyList<SourceGrant> currentScope,
        IReadOnlyList<MarkdownDocumentCandidate> candidates, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(currentScope);
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Any(candidate => candidate is null) ||
            candidates.Select(candidate => candidate.RelativePath).Distinct(StringComparer.Ordinal).Count() != candidates.Count)
            return Batch(BrowseSourceDisposition.Unavailable);
        if (!IsCurrentScope(session, workspaceId, selected, currentScope))
            return Batch(BrowseSourceDisposition.NotAuthorized);
        try
        {
            var before = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken)
                .ConfigureAwait(false);
            if (before is null || !SameGrant(before, selected)) return Batch(BrowseSourceDisposition.NotAuthorized);
            var listing = await browser.ForFormats(before.Formats).ListAsync(before.Root, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentScope(session, workspaceId, selected, currentScope))
                return Batch(BrowseSourceDisposition.NotAuthorized);
            var afterListing = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken)
                .ConfigureAwait(false);
            if (afterListing is null || !SameGrant(afterListing, before) || listing.SourcePath is null ||
                !SourcePathRules.SamePath(listing.SourcePath, before.Root))
                return Batch(BrowseSourceDisposition.NotAuthorized);
            if (listing.Status is not (ScanStatus.Complete or ScanStatus.Incomplete))
                return Batch(MapStatus(listing.Status));

            var approved = new MarkdownDocumentCandidate[candidates.Count];
            for (var index = 0; index < candidates.Count; index++)
            {
                var candidate = candidates[index];
                if (!SourceDocumentPathRules.IsCanonicalIdentityPath(candidate.RelativePath))
                    return Batch(BrowseSourceDisposition.Unavailable);
                var matches = listing.Candidates.Where(item =>
                    string.Equals(item.RelativePath, candidate.RelativePath, StringComparison.Ordinal)).ToArray();
                if (matches.Length != 1 || matches[0].Length != candidate.Length)
                    return Batch(BrowseSourceDisposition.Unavailable);
                approved[index] = matches[0];
            }

            var openedDocuments = new List<OpenedSourceDocumentIdentity>(approved.Length);
            for (var index = 0; index < approved.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCurrentScope(session, workspaceId, selected, currentScope))
                    return Batch(BrowseSourceDisposition.NotAuthorized);
                var immediatelyBeforeRead = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId,
                    cancellationToken).ConfigureAwait(false);
                if (immediatelyBeforeRead is null || !SameGrant(immediatelyBeforeRead, before))
                    return Batch(BrowseSourceDisposition.NotAuthorized);
                var document = await browser.ForFormats(before.Formats).OpenAsync(before.Root, approved[index], cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCurrentScope(session, workspaceId, selected, currentScope))
                    return Batch(BrowseSourceDisposition.NotAuthorized);
                var afterRead = await ReadEnabledGrantAsync(session, workspaceId, selected.SourceId, cancellationToken)
                    .ConfigureAwait(false);
                if (afterRead is null || !SameGrant(afterRead, before))
                    return Batch(BrowseSourceDisposition.NotAuthorized);
                if (document is null || !string.Equals(document.RelativePath, approved[index].RelativePath,
                        StringComparison.Ordinal) ||
                    !OpenedSourceDocumentIdentity.TryCreateFromContent(workspaceId, selected.SourceId,
                        document.RelativePath, document.Content, out var identity) || identity is null)
                    return Batch(BrowseSourceDisposition.Unavailable);
                openedDocuments.Add(identity);
            }
            return new(BrowseSourceDisposition.Complete, openedDocuments);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Batch(BrowseSourceDisposition.Cancelled); }
        catch (Exception error) when (IsExpected(error))
        { return Batch(BrowseSourceDisposition.Unavailable); }
    }

    private static bool IsCurrentScope(IWorkspaceSourceGrantReader session, string workspaceId, SourceGrant selected,
        IReadOnlyList<SourceGrant> scope)
    {
        if (string.IsNullOrWhiteSpace(selected.SourceId) || string.IsNullOrWhiteSpace(selected.Root) ||
            !Path.IsPathFullyQualified(selected.Root) ||
            !string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal) || !selected.IsEnabled) return false;
        try
        {
            return scope.Any(grant => grant.IsEnabled && grant.SourceId == selected.SourceId &&
                !string.IsNullOrWhiteSpace(grant.Root) && Path.IsPathFullyQualified(grant.Root) &&
                grant.SameVersion(selected) && SourcePathRules.SamePath(grant.Root, selected.Root));
        }
        catch (Exception error) when (error is ArgumentException or IOException)
        { return false; }
    }

    private static async Task<SourceGrant?> ReadEnabledGrantAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        string sourceId, CancellationToken token)
    {
        var grants = await session.ReadSourceGrantsAsync(workspaceId, token).ConfigureAwait(false);
        return grants.FirstOrDefault(grant => grant.IsEnabled && grant.SourceId == sourceId);
    }

    private static bool SameGrant(SourceGrant left, SourceGrant right) => left.IsEnabled && right.IsEnabled &&
        left.SameVersion(right) && left.SourceId == right.SourceId && SourcePathRules.SamePath(left.Root, right.Root);

    private static BrowseSourceBatchResult Batch(BrowseSourceDisposition disposition) =>
        new(disposition, Array.Empty<OpenedSourceDocumentIdentity>());

    private static BrowseSourceListResult Map(MarkdownDocumentListResult result) =>
        new(MapStatus(result.Status), result.Candidates, result.ErrorCode);

    private static BrowseSourceDisposition MapStatus(ScanStatus status) => status switch
    {
        ScanStatus.Complete => BrowseSourceDisposition.Complete,
        ScanStatus.Incomplete => BrowseSourceDisposition.Incomplete,
        ScanStatus.Cancelled => BrowseSourceDisposition.Cancelled,
        ScanStatus.Unreachable or ScanStatus.Excluded => BrowseSourceDisposition.Unavailable,
        _ => BrowseSourceDisposition.Failed
    };

    private static bool IsExpected(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;
    private static string SafeCode(Exception error) => error switch
    {
        UnauthorizedAccessException => "access-denied",
        DirectoryNotFoundException or FileNotFoundException => "source-unavailable",
        ArgumentException => "invalid-path",
        _ => "source-read-failed"
    };
}
