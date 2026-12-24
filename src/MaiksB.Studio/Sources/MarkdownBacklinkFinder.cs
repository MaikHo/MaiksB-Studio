using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Sources;

/// <summary>Provenance for one explicit link into the currently opened document.</summary>
public sealed record MarkdownBacklink(string RelativePath, string Revision);

/// <summary>Finds incoming explicit Markdown links inside one authorized, complete scan.</summary>
public static class MarkdownBacklinkFinder
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UsePreciseSourceLocation()
        .Build();

    /// <summary>
    /// Returns links whose safe relative destination resolves uniquely to the exact opened revision.
    /// </summary>
    public static IReadOnlyList<MarkdownBacklink> Find(MarkdownScanResult scan, string workspaceId,
        SourceGrant grant, OpenedSourceDocumentIdentity openedDocument, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentNullException.ThrowIfNull(openedDocument);
        if (!grant.IsEnabled || string.IsNullOrWhiteSpace(grant.SourceId) || string.IsNullOrWhiteSpace(grant.Root) ||
            scan.Status != ScanStatus.Complete || scan.SourcePath is null ||
            !string.Equals(openedDocument.WorkspaceId, workspaceId, StringComparison.Ordinal) ||
            !string.Equals(openedDocument.SourceId, grant.SourceId, StringComparison.Ordinal) ||
            !SourceDocumentPathRules.IsCanonicalIdentityPath(openedDocument.RelativePath))
            return Array.Empty<MarkdownBacklink>();
        try
        {
            if (!SourcePathRules.SamePath(scan.SourcePath, grant.Root)) return Array.Empty<MarkdownBacklink>();
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Array.Empty<MarkdownBacklink>();
        }

        var documents = scan.Documents
            .Select(document => SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var canonicalPath)
                ? (Document: document, RelativePath: canonicalPath)
                : (Document: document, RelativePath: string.Empty))
            .Where(item => item.RelativePath.Length > 0)
            .ToArray();
        var targetMatches = documents.Where(item =>
            string.Equals(item.RelativePath, openedDocument.RelativePath, StringComparison.Ordinal)).ToArray();
        if (targetMatches.Length != 1 ||
            !string.Equals(DocumentRevision.Compute(targetMatches[0].Document.Content), openedDocument.Revision, StringComparison.Ordinal))
            return Array.Empty<MarkdownBacklink>();

        var candidates = documents.Select(item => new MarkdownDocumentCandidate(item.RelativePath,
            System.Text.Encoding.UTF8.GetByteCount(item.Document.Content))).ToArray();
        // Preserve duplicates in the target inventory so the resolver rejects ambiguous targets.
        // Never attribute provenance to one of several contents sharing an origin identity.
        var pathCounts = documents.GroupBy(item => item.RelativePath, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var backlinks = new List<MarkdownBacklink>();
        foreach (var item in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(item.RelativePath, openedDocument.RelativePath, StringComparison.Ordinal) ||
                pathCounts[item.RelativePath] != 1 ||
                !SourceDocumentPathRules.IsCanonicalIdentityPath(item.RelativePath)) continue;
            if (EnumerateResolvedTargets(item.Document.Content, item.RelativePath, candidates, cancellationToken)
                .Any(target => string.Equals(target, openedDocument.RelativePath, StringComparison.Ordinal)))
                backlinks.Add(new MarkdownBacklink(item.RelativePath, DocumentRevision.Compute(item.Document.Content)));
        }
        return Array.AsReadOnly(backlinks.OrderBy(item => item.RelativePath, StringComparer.Ordinal).ToArray());
    }

    /// <summary>Finds backlinks on a worker thread, with cancellation between bounded document parses.</summary>
    public static Task<IReadOnlyList<MarkdownBacklink>> FindAsync(MarkdownScanResult scan, string workspaceId,
        SourceGrant grant, OpenedSourceDocumentIdentity openedDocument, CancellationToken cancellationToken = default) =>
        Task.Run(() => Find(scan, workspaceId, grant, openedDocument, cancellationToken), CancellationToken.None);

    internal static IEnumerable<string> EnumerateResolvedTargets(string markdown, string originPath,
        IReadOnlyList<MarkdownDocumentCandidate> candidates, CancellationToken cancellationToken)
    {
        // TXT sources are literal text, including when a graph or backlink finder calls this shared parser.
        if (originPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) yield break;
        var parsed = Markdown.Parse(markdown, Pipeline);
        foreach (var target in EnumerateResolvedTargets(parsed, originPath, candidates, cancellationToken))
            yield return target;
    }

    private static IEnumerable<string> EnumerateResolvedTargets(ContainerBlock blocks, string originPath,
        IReadOnlyList<MarkdownDocumentCandidate> candidates, CancellationToken cancellationToken)
    {
        foreach (var block in blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (block is LeafBlock { Inline: { } inline })
                foreach (var target in EnumerateResolvedTargets(inline, originPath, candidates, cancellationToken))
                    yield return target;
            if (block is ContainerBlock nested)
                foreach (var target in EnumerateResolvedTargets(nested, originPath, candidates, cancellationToken))
                    yield return target;
        }
    }

    private static IEnumerable<string> EnumerateResolvedTargets(Inline inline, string originPath,
        IReadOnlyList<MarkdownDocumentCandidate> candidates, CancellationToken cancellationToken)
    {
        for (Inline? current = inline; current is not null; current = current.NextSibling)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (current is LinkInline { IsImage: false, Url: { } url } &&
                BrowseSourceDocuments.ResolveRelativeTarget(originPath, url, candidates) is { } resolved)
                yield return resolved.RelativePath;
            if (current is ContainerInline container && container.FirstChild is { } child &&
                EnumerateResolvedTargets(child, originPath, candidates, cancellationToken) is { } targets)
                foreach (var target in targets) yield return target;
        }
    }
}
