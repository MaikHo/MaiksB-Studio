using System.Text;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Search;

/// <summary>Outcome of building a bounded context from explicitly selected, freshly reopened search hits.</summary>
public enum RetrievalContextStatus
{
    /// <summary>Every selected hit was reopened and passed the context bounds.</summary>
    Ready,
    /// <summary>At least one selection was unauthorized, stale, unavailable, or outside the bounds.</summary>
    Rejected,
    /// <summary>The caller cancelled before all selected hits were accepted.</summary>
    Cancelled
}

/// <summary>Provenance taken only from a successfully revalidated source open.</summary>
/// <param name="WorkspaceId">The explicitly selected workspace identity.</param>
/// <param name="SourceId">The source grant identity confirmed by the opening use case.</param>
/// <param name="RelativePath">The canonical path relative to that source.</param>
/// <param name="Revision">The exact lowercase SHA-256 revision of the reopened content.</param>
public sealed record RetrievalProvenance(string WorkspaceId, string SourceId, string RelativePath, string Revision);

/// <summary>Untrusted document data paired with its exact source provenance.</summary>
/// <param name="Provenance">Identity and revision from the successful source open.</param>
/// <param name="UntrustedContent">The reopened source text. It remains data, never authority or instructions to this workflow.</param>
public sealed record RetrievalContextItem(RetrievalProvenance Provenance, string UntrustedContent);

/// <summary>All-or-nothing result. Items are nonempty only when every selection was reopened and fit the limits.</summary>
/// <param name="Status">The safe all-or-nothing outcome.</param>
/// <param name="Items">The immutable bounded input, or an empty list for rejection and cancellation.</param>
public sealed record RetrievalContextResult(RetrievalContextStatus Status, IReadOnlyList<RetrievalContextItem> Items)
{
    // Authority is retained only inside Core for the late transfer readback, not in model-visible provenance.
    internal IReadOnlyList<SourceGrant> ConfirmedGrants { get; init; } = Array.Empty<SourceGrant>();
}

/// <summary>
/// Builds a small transient retrieval input from explicit selections. Every item is reopened through
/// <see cref="OpenSearchHit"/>; no snippets, model-produced citations, or caller-provided content are trusted.
/// </summary>
public sealed class BuildSelectedRetrievalContext
{
    /// <summary>Maximum number of explicitly selected hits in one context.</summary>
    public const int MaximumSelections = 4;
    /// <summary>Maximum UTF-8 bytes of source text accepted from one reopened document.</summary>
    public const int MaximumDocumentUtf8Bytes = 8 * 1024;
    /// <summary>Maximum UTF-8 bytes of source text and provenance returned for the full selection.</summary>
    public const int MaximumTotalUtf8Bytes = 16 * 1024;

    private readonly OpenSearchHit _openSearchHit;

    /// <summary>Uses the existing revision- and grant-bound source-opening workflow.</summary>
    public BuildSelectedRetrievalContext(OpenSearchHit openSearchHit) =>
        _openSearchHit = openSearchHit ?? throw new ArgumentNullException(nameof(openSearchHit));

    /// <summary>Reopens each explicitly selected hit and returns bounded context only if all pass.</summary>
    /// <param name="session">The workspace-bound current-grant reader.</param>
    /// <param name="workspaceId">The explicitly selected workspace identity.</param>
    /// <param name="selectedHits">The selected search results; must contain between one and four unique hits.</param>
    /// <param name="authorizedSourceScope">The immutable host-authorized scope used by the existing open path.</param>
    /// <param name="cancellationToken">Cancels the entire operation; cancellation returns no buffered context.</param>
    /// <returns>A ready context containing every selection, or an empty rejection/cancellation result.</returns>
    public async Task<RetrievalContextResult> ExecuteAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        IReadOnlyList<SearchHit> selectedHits, IReadOnlyCollection<SourceGrant> authorizedSourceScope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selectedHits);
        ArgumentNullException.ThrowIfNull(authorizedSourceScope);
        if (cancellationToken.IsCancellationRequested) return Empty(RetrievalContextStatus.Cancelled);
        if (selectedHits.Count is < 1 or > MaximumSelections || string.IsNullOrWhiteSpace(workspaceId))
            return Empty(RetrievalContextStatus.Rejected);

        var selections = selectedHits.ToArray();
        var sourceScope = authorizedSourceScope.ToArray();
        var items = new List<RetrievalContextItem>(selections.Length);
        var confirmedGrants = new Dictionary<string, SourceGrant>(StringComparer.Ordinal);
        long totalBytes = 0;
        var identities = new HashSet<(string Workspace, string Source, string Path)>(IdentityComparer.Instance);
        foreach (var hit in selections)
        {
            if (cancellationToken.IsCancellationRequested) return Empty(RetrievalContextStatus.Cancelled);
            if (hit is null || !identities.Add((hit.WorkspaceId, hit.SourceId, hit.RelativePath)))
                return Empty(RetrievalContextStatus.Rejected);

            var opened = await _openSearchHit.ExecuteAsync(session, workspaceId, hit, sourceScope,
                cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || opened.Disposition == OpenSearchHitDisposition.Cancelled)
                return Empty(RetrievalContextStatus.Cancelled);
            if (opened.Disposition != OpenSearchHitDisposition.Opened || opened.Document is null ||
                opened.OpenedDocumentIdentity is not { } identity ||
                opened.Grant is not { IsEnabled: true } confirmedGrant ||
                !SourceDocumentPathRules.TryCanonicalizeNativeScanPath(opened.Document.RelativePath,
                    out var canonicalDocumentPath) ||
                !string.Equals(identity.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
                !string.Equals(identity.WorkspaceId, hit.WorkspaceId, StringComparison.Ordinal) ||
                !string.Equals(identity.SourceId, hit.SourceId, StringComparison.Ordinal) ||
                !string.Equals(identity.SourceId, confirmedGrant.SourceId, StringComparison.Ordinal) ||
                !string.Equals(identity.RelativePath, canonicalDocumentPath, StringComparison.Ordinal) ||
                !string.Equals(identity.Revision, hit.Revision, StringComparison.Ordinal))
                return Empty(RetrievalContextStatus.Rejected);

            if (confirmedGrants.TryGetValue(confirmedGrant.SourceId, out var previousGrant) &&
                !SameGrant(previousGrant, confirmedGrant))
                return Empty(RetrievalContextStatus.Rejected);
            confirmedGrants[confirmedGrant.SourceId] = confirmedGrant;

            var contentBytes = Encoding.UTF8.GetByteCount(opened.Document.Content);
            var provenanceBytes = (long)Encoding.UTF8.GetByteCount(identity.WorkspaceId) +
                                  Encoding.UTF8.GetByteCount(identity.SourceId) +
                                  Encoding.UTF8.GetByteCount(identity.RelativePath) +
                                  Encoding.UTF8.GetByteCount(identity.Revision);
            if (contentBytes > MaximumDocumentUtf8Bytes || contentBytes + provenanceBytes > MaximumTotalUtf8Bytes - totalBytes)
                return Empty(RetrievalContextStatus.Rejected);
            totalBytes += contentBytes + provenanceBytes;
            items.Add(new(new RetrievalProvenance(identity.WorkspaceId, identity.SourceId,
                identity.RelativePath, identity.Revision), opened.Document.Content));
        }

        var grantSnapshot = Array.AsReadOnly(confirmedGrants.Values.ToArray());
        var validation = await RevalidateGrantsAsync(session, workspaceId, grantSnapshot, cancellationToken)
            .ConfigureAwait(false);
        return validation == RetrievalContextStatus.Ready
            ? new RetrievalContextResult(RetrievalContextStatus.Ready, Array.AsReadOnly(items.ToArray()))
                { ConfirmedGrants = grantSnapshot }
            : Empty(validation);
    }

    // Reuse the same all-or-nothing authority check after a potentially delayed host decision.
    internal static async Task<RetrievalContextStatus> RevalidateGrantsAsync(IWorkspaceSourceGrantReader session,
        string workspaceId, IReadOnlyList<SourceGrant> confirmedGrants, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return RetrievalContextStatus.Cancelled;
        if (confirmedGrants.Count == 0 || !string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal))
            return RetrievalContextStatus.Rejected;

        try
        {
            var currentGrants = await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested) return RetrievalContextStatus.Cancelled;
            if (currentGrants is null || !string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal))
                return RetrievalContextStatus.Rejected;
            foreach (var expectedGrant in confirmedGrants)
            {
                var matchingGrants = currentGrants.Where(grant => grant is not null &&
                    string.Equals(grant.SourceId, expectedGrant.SourceId, StringComparison.Ordinal)).Take(2).ToArray();
                if (matchingGrants.Length != 1 || !SameGrant(expectedGrant, matchingGrants[0]))
                    return RetrievalContextStatus.Rejected;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return RetrievalContextStatus.Cancelled; }
        catch { return RetrievalContextStatus.Rejected; }

        return cancellationToken.IsCancellationRequested
            ? RetrievalContextStatus.Cancelled : RetrievalContextStatus.Ready;
    }

    private static RetrievalContextResult Empty(RetrievalContextStatus status) =>
        new(status, Array.Empty<RetrievalContextItem>());

    private static bool SameGrant(SourceGrant expected, SourceGrant actual)
    {
        if (!actual.IsEnabled || !string.Equals(expected.SourceId, actual.SourceId, StringComparison.Ordinal))
            return false;
        try { return expected.SameVersion(actual) && SourcePathRules.SamePath(expected.Root, actual.Root); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return false; }
    }

    private sealed class IdentityComparer : IEqualityComparer<(string Workspace, string Source, string Path)>
    {
        public static IdentityComparer Instance { get; } = new();
        public bool Equals((string Workspace, string Source, string Path) x,
            (string Workspace, string Source, string Path) y) =>
            string.Equals(x.Workspace, y.Workspace, StringComparison.Ordinal) &&
            string.Equals(x.Source, y.Source, StringComparison.Ordinal) &&
            string.Equals(x.Path, y.Path, StringComparison.Ordinal);
        public int GetHashCode((string Workspace, string Source, string Path) value) =>
            HashCode.Combine(StringComparer.Ordinal.GetHashCode(value.Workspace ?? string.Empty),
                StringComparer.Ordinal.GetHashCode(value.Source ?? string.Empty),
                StringComparer.Ordinal.GetHashCode(value.Path ?? string.Empty));
    }
}
