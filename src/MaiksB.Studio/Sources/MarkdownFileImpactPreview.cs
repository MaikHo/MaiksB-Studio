using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Sources;

/// <summary>A proposed document operation, not a filesystem command.</summary>
public enum MarkdownFileImpactKind
{
    /// <summary>Hypothetical rename or move inside the same source.</summary>
    Relocate,
    /// <summary>Hypothetical deletion of one selected Markdown file.</summary>
    Delete
}

/// <summary>Outcome of inspecting a document snapshot, never admission to a write operation.</summary>
public enum MarkdownFileImpactStatus
{
    /// <summary>A bounded observation, not permission to commit.</summary>
    Observed,
    /// <summary>The proposed operation or path is unsupported.</summary>
    InvalidProposal,
    /// <summary>The captured inventory or its authority is unavailable or ambiguous.</summary>
    IncompleteSnapshot,
    /// <summary>The captured inventory proves a possible target collision.</summary>
    KnownCollision
}

/// <summary>One changed explicit link occurrence within the observed inventory.</summary>
public sealed record MarkdownLinkImpact(string OriginPath, string OriginRevision, string? OriginAfter,
    string? ResolvedBefore, string? ResolvedAfter);

/// <summary>Read-only projection of potential reference changes; a missing collision is not proof of a free native path.</summary>
public sealed record MarkdownFileImpactResult(MarkdownFileImpactStatus Status,
    IReadOnlyList<MarkdownLinkImpact> Links, IReadOnlyList<BookmarkReference> Bookmarks,
    bool DirtyDocumentAffected, bool Limited);

/// <summary>
/// Projects a hypothetical single Markdown file relocation or deletion from a previously opened,
/// complete source snapshot. It never reads or mutates a file, grants access, or repairs references.
/// </summary>
public static class MarkdownFileImpactPreview
{
    /// <summary>Upper limit of detailed link and reference entries returned per category.</summary>
    public const int MaxEntries = 128;

    /// <summary>
    /// The caller must revalidate the session and grant before displaying the result.
    /// This describes only supported explicit Markdown links in the captured source, not a filesystem inventory.
    /// </summary>
    public static MarkdownFileImpactResult Analyze(OpenSearchHitResult opened, string workspaceId,
        SourceGrant currentGrant, MarkdownFileImpactKind kind, string? destination,
        IReadOnlyList<BookmarkReference> bookmarks, bool draftIsDirty, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentNullException.ThrowIfNull(currentGrant);
        ArgumentNullException.ThrowIfNull(bookmarks);
        token.ThrowIfCancellationRequested();
        if (opened.Disposition != OpenSearchHitDisposition.Opened ||
            opened.OpenedWorkspaceId != workspaceId || opened.Grant != currentGrant ||
            !currentGrant.PermitsExplicitWrite ||
            opened.OpenedDocumentIdentity is not { } identity || identity.WorkspaceId != workspaceId ||
            identity.SourceId != currentGrant.SourceId || opened.Scan is not { Status: ScanStatus.Complete } scan ||
            scan.SourcePath is null || !SameRoot(scan.SourcePath, currentGrant.Root) ||
            scan.WorkspaceId is not null && scan.WorkspaceId != workspaceId ||
            scan.Grant is not null && scan.Grant != currentGrant)
            return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);
        if (!MarkdownEditPathPolicy.IsAllowed(identity.RelativePath) || !Enum.IsDefined(kind) ||
            (kind == MarkdownFileImpactKind.Delete && destination is not null) ||
            (kind == MarkdownFileImpactKind.Relocate && (destination is null ||
                !MarkdownEditPathPolicy.IsAllowed(destination) ||
                string.Equals(destination, identity.RelativePath, StringComparison.OrdinalIgnoreCase))))
            return Empty(MarkdownFileImpactStatus.InvalidProposal);

        var docs = new SortedDictionary<string, MarkdownDocument>(StringComparer.Ordinal);
        var folded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in scan.Documents)
        {
            token.ThrowIfCancellationRequested();
            if (!SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var path) ||
                !docs.TryAdd(path, document) || !folded.Add(path))
                return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);
        }
        if (!docs.TryGetValue(identity.RelativePath, out var selected) ||
            DocumentRevision.Compute(selected.Content) != identity.Revision)
            return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);

        // A case-folded collision or a known document above/below the proposed path is enough to deny
        // this preview. A missing match does not establish that a directory, symlink or non-document is absent.
        if (destination is not null && docs.Keys.Any(path => NativeCollision(path, destination)))
            return Empty(MarkdownFileImpactStatus.KnownCollision);

        var after = docs.Keys.ToHashSet(StringComparer.Ordinal);
        after.Remove(identity.RelativePath);
        if (destination is not null) after.Add(destination);
        var links = new List<MarkdownLinkImpact>();
        var limited = false;
        foreach (var (origin, document) in docs)
        {
            token.ThrowIfCancellationRequested();
            var originAfter = origin == identity.RelativePath ? destination : origin;
            string? originRevision = null;
            foreach (var url in MarkdownBacklinkFinder.EnumerateExplicitUrls(document.Content, origin, token))
            {
                var beforePath = BrowseSourceDocuments.ResolveSafeRelativePath(origin, url);
                var afterPath = originAfter is null ? null : BrowseSourceDocuments.ResolveSafeRelativePath(originAfter, url);
                var resolvedBefore = beforePath is not null && docs.ContainsKey(beforePath) ? beforePath : null;
                var resolvedAfter = afterPath is not null && after.Contains(afterPath) ? afterPath : null;
                // Unresolved links are not declared invalidated. Include links that become resolved,
                // or an existing resolution whose target or origin changes in the hypothetical inventory.
                if (resolvedBefore is null && resolvedAfter is null ||
                    origin == originAfter && resolvedBefore == resolvedAfter) continue;
                if (links.Count == MaxEntries) { limited = true; continue; }
                links.Add(new(origin, originRevision ??= DocumentRevision.Compute(document.Content), originAfter,
                    resolvedBefore, resolvedAfter));
            }
        }

        // Do not expose a foreign bookmark, even if its path and revision happen to be identical.
        var matching = bookmarks.Where(b => b.WorkspaceId.Value == workspaceId &&
            b.SourceId == currentGrant.SourceId &&
            string.Equals(b.RelativePath, identity.RelativePath, StringComparison.Ordinal))
            .OrderBy(b => b.Revision, StringComparer.Ordinal).Take(MaxEntries + 1).ToArray();
        token.ThrowIfCancellationRequested();
        return new(MarkdownFileImpactStatus.Observed, links.AsReadOnly(),
            Array.AsReadOnly(matching.Take(MaxEntries).ToArray()), draftIsDirty,
            limited || matching.Length > MaxEntries);
    }

    private static bool NativeCollision(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase) ||
        left.StartsWith(right + "/", StringComparison.OrdinalIgnoreCase) ||
        right.StartsWith(left + "/", StringComparison.OrdinalIgnoreCase);

    private static bool SameRoot(string left, string right)
    {
        try { return SourcePathRules.SamePath(left, right); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return false; }
    }

    private static MarkdownFileImpactResult Empty(MarkdownFileImpactStatus status) =>
        new(status, Array.Empty<MarkdownLinkImpact>(), Array.Empty<BookmarkReference>(), false, true);
}
