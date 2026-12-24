using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.ViewModels;

/// <summary>Identity and authorized candidate snapshot for one concrete presented source document.</summary>
public sealed class PresentedDocumentLinkContext(string workspaceId, string sourceId, int workspaceEpoch, int sourceEpoch,
    string originRelativePath, string originRevision, long generation, IReadOnlyList<MarkdownDocumentCandidate> candidates)
{
    /// <summary>Workspace identity at presentation time.</summary>
    public string WorkspaceId { get; } = workspaceId;
    /// <summary>Authorized source identifier.</summary>
    public string SourceId { get; } = sourceId;
    /// <summary>Workspace presentation epoch at creation.</summary>
    public int WorkspaceEpoch { get; } = workspaceEpoch;
    /// <summary>Source presentation epoch at creation.</summary>
    public int SourceEpoch { get; } = sourceEpoch;
    /// <summary>Origin path relative to the authorized source root.</summary>
    public string OriginRelativePath { get; } = originRelativePath;
    /// <summary>Exact revision of the source document whose links were displayed.</summary>
    public string OriginRevision { get; } = originRevision;
    /// <summary>Monotonic presentation generation.</summary>
    public long Generation { get; } = generation;
    /// <summary>Defensive snapshot of authorized candidates at presentation time.</summary>
    public IReadOnlyList<MarkdownDocumentCandidate> Candidates { get; } = Array.AsReadOnly(candidates.ToArray());
}

/// <summary>A target resolved from one particular displayed source document.</summary>
public sealed record MarkdownLinkProposal(PresentedDocumentLinkContext Presentation, MarkdownDocumentCandidate Candidate);

/// <summary>A displayed incoming link bound to its exact target revision and presentation context.</summary>
public sealed record MarkdownBacklinkProposal(PresentedDocumentLinkContext Presentation,
    MarkdownDocumentCandidate Candidate, string ExpectedRevision);
