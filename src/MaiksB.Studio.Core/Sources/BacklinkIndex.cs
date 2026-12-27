namespace MaiksB.Studio.Core.Sources;

/// <summary>Host parser for explicit, uniquely resolved links within one inventory.</summary>
public interface IExplicitLinkResolver
{
    /// <summary>Enumerates canonical targets of this origin.</summary>
    IEnumerable<string> Resolve(string text, string origin, IReadOnlyList<MarkdownDocumentCandidate> inventory,
        CancellationToken token);
}

/// <summary>Optional derived evidence. Null requests live computation. Results confer no navigation rights.</summary>
public interface IBacklinkIndex
{
    /// <summary>Reads origins only for the exact live inventory and opened revision.</summary>
    Task<IReadOnlyList<IndexedOrigin>?> ReadOriginsAsync(SourceGrant grant, MarkdownScanResult scan,
        OpenedSourceDocumentIdentity target, CancellationToken token);
}

/// <summary>Derived origin in the validated live inventory.</summary>
public sealed record IndexedOrigin(string RelativePath, string Revision);
