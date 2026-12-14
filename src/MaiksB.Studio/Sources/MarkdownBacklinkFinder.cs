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
        SourceGrant grant, OpenedSourceDocumentIdentity openedDocument)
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
        var backlinks = new List<MarkdownBacklink>();
        foreach (var item in documents)
        {
            if (string.Equals(item.RelativePath, openedDocument.RelativePath, StringComparison.Ordinal) ||
                !SourceDocumentPathRules.IsCanonicalIdentityPath(item.RelativePath)) continue;
            var parsed = Markdown.Parse(item.Document.Content, Pipeline);
            if (ContainsTarget(parsed, item.RelativePath, openedDocument.RelativePath, candidates))
                backlinks.Add(new MarkdownBacklink(item.RelativePath, DocumentRevision.Compute(item.Document.Content)));
        }
        return Array.AsReadOnly(backlinks.OrderBy(item => item.RelativePath, StringComparer.Ordinal).ToArray());
    }

    private static bool ContainsTarget(ContainerBlock blocks, string originPath, string targetPath,
        IReadOnlyList<MarkdownDocumentCandidate> candidates)
    {
        foreach (var block in blocks)
        {
            if (block is LeafBlock { Inline: { } inline } && ContainsTarget(inline, originPath, targetPath, candidates))
                return true;
            if (block is ContainerBlock nested && ContainsTarget(nested, originPath, targetPath, candidates))
                return true;
        }
        return false;
    }

    private static bool ContainsTarget(Inline inline, string originPath, string targetPath,
        IReadOnlyList<MarkdownDocumentCandidate> candidates)
    {
        for (Inline? current = inline; current is not null; current = current.NextSibling)
        {
            if (current is LinkInline { IsImage: false, Url: { } url } &&
                BrowseSourceDocuments.ResolveRelativeTarget(originPath, url, candidates) is { } resolved &&
                string.Equals(resolved.RelativePath, targetPath, StringComparison.Ordinal))
                return true;
            if (current is ContainerInline container && container.FirstChild is { } child &&
                ContainsTarget(child, originPath, targetPath, candidates)) return true;
        }
        return false;
    }
}
