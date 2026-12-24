using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

/// <summary>Seeds the first Markdown grant in existing synthetic integration fixtures only.</summary>
internal static class FixtureIndexExtensions
{
    internal static Task IndexCompleteSourceAsync(this WorkspaceStore store, string sourceId, MarkdownScanResult scan,
        CancellationToken cancellationToken = default) =>
        ((ISourceIndexer)store).IndexCompleteSourceAsync(store.Id, sourceId, scan with
        {
            WorkspaceId = store.Id,
            Grant = new(sourceId, scan.SourcePath ?? "", true)
        }, cancellationToken);
}
