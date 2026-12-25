using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Sources;

/// <summary>One canonical Markdown node and the revision present in the supplied scan.</summary>
public sealed record MarkdownGraphNode(string RelativePath, string Revision);

/// <summary>A unique directed explicit-link pair; LinkCount preserves duplicate occurrences.</summary>
public sealed record MarkdownGraphEdge(string FromPath, string ToPath, int LinkCount);

/// <summary>An explicit document link that was not uniquely resolved within the captured source scan.</summary>
public sealed record MarkdownLinkGapCandidate(string OriginPath, string OriginRevision, string TargetPath,
    int MatchCount, int LinkCount);

/// <summary>A bounded one-hop graph projection. Completeness describes this projection, not future authority.</summary>
public sealed record MarkdownExplicitLinkGraph(IReadOnlyList<MarkdownGraphNode> Nodes,
    IReadOnlyList<MarkdownGraphEdge> Edges, bool IsComplete)
{
    /// <summary>Separate evidence candidates from the selected origin, not semantic facts.</summary>
    public IReadOnlyList<MarkdownLinkGapCandidate> GapCandidates { get; init; } = Array.Empty<MarkdownLinkGapCandidate>();
    /// <summary>Whether this candidate list is bounded or the scan contains invalid identities.</summary>
    public bool GapCandidatesLimited { get; init; }
}

/// <summary>Projects explicit links touching one selected document from one complete authorized scan.</summary>
/// <remarks>
/// The caller must supply the current scan and currently selected grant. The result carries no authorization and
/// never opens files. It uses the scan snapshot only; this API cannot recheck a session's live grant registry.
/// </remarks>
public static class MarkdownExplicitLinkGraphFinder
{
    /// <summary>Maximum nodes in the returned one-hop projection.</summary>
    public const int MaxNodes = 128;
    /// <summary>Maximum unique directed edges in the returned projection.</summary>
    public const int MaxEdges = 256;
    /// <summary>Maximum distinct unresolved targets shown for the selected document.</summary>
    public const int MaxGapCandidates = 64;

    /// <summary>Builds a deterministic, bounded projection for the exact selected content revision.</summary>
    public static MarkdownExplicitLinkGraph Find(MarkdownScanResult scan, string workspaceId,
        SourceGrant currentGrant, OpenedSourceDocumentIdentity selectedDocument,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(currentGrant);
        ArgumentNullException.ThrowIfNull(selectedDocument);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        if (scan.Status != ScanStatus.Complete || scan.SourcePath is null || !currentGrant.IsEnabled ||
            string.IsNullOrWhiteSpace(currentGrant.SourceId) || string.IsNullOrWhiteSpace(currentGrant.Root) ||
            selectedDocument.WorkspaceId != workspaceId || selectedDocument.SourceId != currentGrant.SourceId ||
            !SourceDocumentPathRules.IsCanonicalIdentityPath(selectedDocument.RelativePath) ||
            !ValidRevision(selectedDocument.Revision) || !SameRoot(scan.SourcePath, currentGrant.Root))
            return new(Array.Empty<MarkdownGraphNode>(), Array.Empty<MarkdownGraphEdge>(), false) { GapCandidatesLimited = true };

        var docs = new List<(MarkdownDocument Document, string Path)>();
        var containsInvalidPath = false;
        foreach (var document in scan.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var path))
                docs.Add((document, path));
            else containsInvalidPath = true;
        }
        var selected = docs.Where(item => item.Path == selectedDocument.RelativePath).ToArray();
        if (selected.Length != 1 || DocumentRevision.Compute(selected[0].Document.Content) != selectedDocument.Revision)
            return new(Array.Empty<MarkdownGraphNode>(), Array.Empty<MarkdownGraphEdge>(), false) { GapCandidatesLimited = true };

        var candidates = docs.Select(item => new MarkdownDocumentCandidate(item.Path,
            System.Text.Encoding.UTF8.GetByteCount(item.Document.Content))).ToArray();
        var pathCounts = docs.GroupBy(item => item.Path, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var edgeCounts = new Dictionary<(string From, string To), int>();
        foreach (var item in docs.OrderBy(item => item.Path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Keep ambiguous paths in the resolver inventory so targets to them fail closed, but never
            // attribute an outgoing edge to one of several contents with the same canonical identity.
            if (pathCounts[item.Path] != 1) continue;
            foreach (var target in MarkdownBacklinkFinder.EnumerateResolvedTargets(item.Document.Content,
                         item.Path, candidates, cancellationToken))
            {
                if (item.Path != selectedDocument.RelativePath && target != selectedDocument.RelativePath) continue;
                var key = (item.Path, target);
                edgeCounts[key] = edgeCounts.GetValueOrDefault(key) + 1;
            }
        }

        var orderedEdges = edgeCounts.OrderBy(pair => pair.Key.From, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.To, StringComparer.Ordinal).ToArray();
        var limitedEdges = orderedEdges.Take(MaxEdges).ToArray();
        var nodePaths = new HashSet<string>(StringComparer.Ordinal) { selectedDocument.RelativePath };
        foreach (var pair in limitedEdges)
        {
            nodePaths.Add(pair.Key.From);
            nodePaths.Add(pair.Key.To);
        }
        var orderedNodes = nodePaths.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var limitedNodes = orderedNodes.Where(path => path != selectedDocument.RelativePath)
            .Take(MaxNodes - 1).Append(selectedDocument.RelativePath).ToHashSet(StringComparer.Ordinal);
        var edges = limitedEdges.Where(pair => limitedNodes.Contains(pair.Key.From) && limitedNodes.Contains(pair.Key.To))
            .Select(pair => new MarkdownGraphEdge(pair.Key.From, pair.Key.To, pair.Value)).ToArray();
        var revisions = docs.GroupBy(item => item.Path, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key,
                group => DocumentRevision.Compute(group.Single().Document.Content), StringComparer.Ordinal);
        var nodes = limitedNodes.Where(revisions.ContainsKey).OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new MarkdownGraphNode(path, revisions[path])).ToArray();
        var complete = orderedEdges.Length <= MaxEdges && orderedNodes.Length <= MaxNodes &&
                       nodes.Length == limitedNodes.Count && !containsInvalidPath &&
                       docs.GroupBy(item => item.Path, StringComparer.Ordinal).All(g => g.Count() == 1);
        // An invalid scan identity makes a negative inventory inference unsafe. Keep graph and
        // gap completeness separate; a bounded graph itself is not a negative inventory result.
        var gaps = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (!containsInvalidPath)
        {
            foreach (var url in MarkdownBacklinkFinder.EnumerateExplicitUrls(selected[0].Document.Content,
                         selectedDocument.RelativePath, cancellationToken))
            {
                var target = BrowseSourceDocuments.ResolveSafeRelativePath(selectedDocument.RelativePath, url);
                if (target is null || !IsDocumentTarget(target, currentGrant.Formats) ||
                    pathCounts.GetValueOrDefault(target) == 1) continue;
                gaps[target] = gaps.GetValueOrDefault(target) + 1;
            }
        }
        var gapCandidates = gaps.Take(MaxGapCandidates).Select(pair =>
            new MarkdownLinkGapCandidate(selectedDocument.RelativePath, selectedDocument.Revision,
                pair.Key, pathCounts.GetValueOrDefault(pair.Key), pair.Value)).ToArray();
        return new(Array.AsReadOnly(nodes), Array.AsReadOnly(edges), complete)
        {
            GapCandidates = Array.AsReadOnly(gapCandidates),
            GapCandidatesLimited = containsInvalidPath || gaps.Count > MaxGapCandidates
        };
    }

    private static bool IsDocumentTarget(string path, SourceFormats formats)
    {
        if (!Enum.IsDefined(formats)) return false;
        return path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".mdown", StringComparison.OrdinalIgnoreCase) ||
               formats == SourceFormats.MarkdownAndText && path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ValidRevision(string value) => value is { Length: 64 } &&
        value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool SameRoot(string left, string right)
    {
        try { return SourcePathRules.SamePath(left, right); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return false; }
    }
}
