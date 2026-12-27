using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Sources;

internal sealed class ExplicitLinkResolver : IExplicitLinkResolver
{
    public IEnumerable<string> Resolve(string text, string origin, IReadOnlyList<MarkdownDocumentCandidate> inventory,
        CancellationToken token) => MarkdownBacklinkFinder.EnumerateResolvedTargets(text, origin, inventory, token);
}
