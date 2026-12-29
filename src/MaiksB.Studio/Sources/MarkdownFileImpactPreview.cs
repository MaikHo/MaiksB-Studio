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
    bool DirtyDocumentAffected, bool Limited)
{
    /// <summary>Current affected note bindings, or null when coverage is unknown.</summary>
    public IReadOnlyList<BookmarkReference>? NoteReferences { get; init; }

    /// <summary>Shown affected bookmarks whose stored path or revision is not confirmed by the captured scan.</summary>
    public IReadOnlyList<BookmarkReference> UnverifiedBookmarks { get; init; } = [];

    /// <summary>Affected bindings without a matching scanned document revision.</summary>
    public int UnverifiedNoteReferences { get; init; }

    /// <summary>Explicit Markdown link occurrences whose before or after path syntax cannot be evaluated.
    /// This includes external links and does not assert that any such link is affected.</summary>
    public int UnexaminedLinkOccurrences { get; init; }

    /// <summary>Observed authorized document paths and hypothetical successors, bounded independently of links.</summary>
    public IReadOnlyList<(string Before, string? After)> Documents { get; init; } = [];
}

/// <summary>
/// Projects a hypothetical Markdown file or folder relocation or deletion from a previously opened,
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
        IReadOnlyList<BookmarkReference> bookmarks, bool draftIsDirty, CancellationToken token = default,
        string? directory = null, IReadOnlyList<BookmarkReference>? noteReferences = null)
    {
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentNullException.ThrowIfNull(currentGrant);
        ArgumentNullException.ThrowIfNull(bookmarks);
        token.ThrowIfCancellationRequested();
        if (opened.Disposition != OpenSearchHitDisposition.Opened ||
            opened.OpenedWorkspaceId != workspaceId || opened.Grant != currentGrant ||
            !currentGrant.PermitsExplicitWrite || !MarkdownEditPathPolicy.IsAllowedRoot(currentGrant.Root) ||
            opened.OpenedDocumentIdentity is not { } identity || identity.WorkspaceId != workspaceId ||
            identity.SourceId != currentGrant.SourceId || opened.Scan is not { Status: ScanStatus.Complete } scan ||
            scan.SourcePath is null || !SameRoot(scan.SourcePath, currentGrant.Root) ||
            scan.WorkspaceId is not null && scan.WorkspaceId != workspaceId ||
            scan.Grant is not null && scan.Grant != currentGrant)
            return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);
        var source = directory ?? identity.RelativePath;
        bool Affected(string path) => directory is null ? path == source : path.StartsWith(source + "/", StringComparison.Ordinal);
        // TXT is a literal format, never an editor target. It can nonetheless be affected by
        // a hypothetical whole-folder operation when explicitly included in the source grant.
        bool IncludedPath(string path) => directory is null ? MarkdownEditPathPolicy.IsAllowed(path) :
            AllowedDescendant(path, currentGrant.Formats);
        bool InvalidDestination(string path) => directory is null
            ? !MarkdownEditPathPolicy.IsAllowed(path)
            : !MarkdownEditPathPolicy.IsAllowedDirectory(path) || path.StartsWith(source + "/", StringComparison.OrdinalIgnoreCase);
        if (directory is not null && (!MarkdownEditPathPolicy.IsAllowedDirectory(directory) || !Affected(identity.RelativePath)) ||
            !MarkdownEditPathPolicy.IsAllowed(identity.RelativePath) || !Enum.IsDefined(kind) ||
            (kind == MarkdownFileImpactKind.Delete && destination is not null) ||
            (kind == MarkdownFileImpactKind.Relocate && (destination is null ||
                InvalidDestination(destination) ||
                string.Equals(destination, source, StringComparison.OrdinalIgnoreCase))))
            return Empty(MarkdownFileImpactStatus.InvalidProposal);

        string? Project(string path) => !Affected(path) ? path :
            destination is null ? null : destination + path[source.Length..];

        var docs = new SortedDictionary<string, MarkdownDocument>(StringComparer.Ordinal);
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var folded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in scan.Documents)
        {
            token.ThrowIfCancellationRequested();
            if (!SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var path) ||
                !docs.TryAdd(path, document) || !folded.Add(path) || folders.ContainsKey(path))
                return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);
            foreach (var parent in Parents(path))
            {
                if (folded.Contains(parent) || folders.TryGetValue(parent, out var known) && known != parent)
                    return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);
                folders[parent] = parent;
            }
            if (directory is not null && Affected(path) &&
                (!IncludedPath(path) || Project(path) is { } projected && !IncludedPath(projected)))
                return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);
        }
        if (!docs.TryGetValue(identity.RelativePath, out var selected) ||
            DocumentRevision.Compute(selected.Content) != identity.Revision)
            return Empty(MarkdownFileImpactStatus.IncompleteSnapshot);

        // A case-folded collision or a known document above/below the proposed path is enough to deny
        // this preview. A missing match does not establish that a directory, symlink or non-document is absent.
        if (destination is not null && (docs.Keys.Any(path => NativeCollision(path, destination)) ||
            Parents(destination).Any(parent => folders.TryGetValue(parent, out var known) && known != parent)))
            return Empty(MarkdownFileImpactStatus.KnownCollision);

        var after = docs.Keys.Select(Project).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var changes = docs.Keys.Where(path => Affected(path) && IncludedPath(path))
            .Take(MaxEntries + 1).Select(path => (path, Project(path))).ToArray();
        var links = new List<MarkdownLinkImpact>();
        var limited = false;
        var unexamined = 0;
        foreach (var (origin, document) in docs)
        {
            token.ThrowIfCancellationRequested();
            var originAfter = Project(origin);
            string? originRevision = null;
            foreach (var url in MarkdownBacklinkFinder.EnumerateExplicitUrls(document.Content, origin, token))
            {
                var beforePath = BrowseSourceDocuments.ResolveSafeRelativePath(origin, url);
                var afterPath = originAfter is null ? null : BrowseSourceDocuments.ResolveSafeRelativePath(originAfter, url);
                // A missing file and unsupported path syntax are different observations. If either
                // applicable side cannot even be classified, do not imply that zero changed links is complete.
                if (beforePath is null || originAfter is not null && afterPath is null) unexamined++;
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

        var revisions = new Dictionary<string, string>(StringComparer.Ordinal);
        bool IsConfirmed(BookmarkReference reference)
        {
            token.ThrowIfCancellationRequested();
            var path = reference.RelativePath;
            if (!IncludedPath(path) || !docs.TryGetValue(path, out var document)) return false;
            if (!revisions.TryGetValue(path, out var revision))
                revisions[path] = revision = DocumentRevision.Compute(document.Content);
            return revision == reference.Revision;
        }

        List<BookmarkReference>? current = null;
        var unverified = 0;
        if (noteReferences is { Count: <= MaxEntries })
        {
            current = [];
            foreach (var reference in noteReferences)
            {
                token.ThrowIfCancellationRequested();
                if (reference.WorkspaceId.Value != workspaceId || reference.SourceId != currentGrant.SourceId ||
                    !Affected(reference.RelativePath)) continue;
                if (IsConfirmed(reference)) current.Add(reference);
                else unverified++;
            }
        }

        // Do not expose a foreign bookmark, even if its path and revision happen to be identical.
        var matching = bookmarks.Where(b => b.WorkspaceId.Value == workspaceId &&
            b.SourceId == currentGrant.SourceId &&
            Affected(b.RelativePath) && IncludedPath(b.RelativePath))
            .OrderBy(b => b.RelativePath, StringComparer.Ordinal).ThenBy(b => b.Revision, StringComparer.Ordinal).Take(MaxEntries + 1).ToArray();
        var shownBookmarks = matching.Take(MaxEntries).ToArray();
        var unverifiedBookmarks = shownBookmarks.Where(reference => !IsConfirmed(reference)).ToArray();
        token.ThrowIfCancellationRequested();
        return new(MarkdownFileImpactStatus.Observed, links.AsReadOnly(),
            Array.AsReadOnly(shownBookmarks), draftIsDirty,
            limited || matching.Length > MaxEntries || changes.Length > MaxEntries)
            {
                Documents = Array.AsReadOnly(changes.Take(MaxEntries).ToArray()),
                UnverifiedBookmarks = Array.AsReadOnly(unverifiedBookmarks),
                NoteReferences = current?.AsReadOnly(),
                UnverifiedNoteReferences = unverified,
                UnexaminedLinkOccurrences = unexamined
            };
    }

    // Apply the strict directory policy to every segment, including the final filename.
    // In particular, literal text must not bypass protected leaf names or device names.
    private static bool AllowedDescendant(string path, SourceFormats formats) =>
        MarkdownEditPathPolicy.IsAllowedDirectory(path) &&
        (MarkdownEditPathPolicy.IsAllowed(path) ||
         formats == SourceFormats.MarkdownAndText && path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Parents(string path)
    {
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
            yield return path[..slash];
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
