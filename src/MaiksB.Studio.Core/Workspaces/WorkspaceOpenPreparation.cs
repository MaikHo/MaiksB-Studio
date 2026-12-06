using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Owns a successfully prepared workspace until the host explicitly transfers it at UI commit.</summary>
public sealed class WorkspaceOpenPreparation : IAsyncDisposable
{
    private IWorkspaceResources? _resources;

    internal WorkspaceOpenPreparation(string root, WorkspaceId id, IReadOnlyList<SourceGrant> visibleSources,
        IReadOnlyList<SourceGrant> cleanupCandidates, bool cleanupStateUnknown,
        IReadOnlyCollection<string> excludedSourceIds, IWorkspaceResources resources)
    {
        Root = root;
        Id = id;
        VisibleSources = visibleSources;
        RevocationCleanupCandidates = cleanupCandidates;
        RevocationCleanupStateUnknown = cleanupStateUnknown;
        ExcludedSourceIds = excludedSourceIds;
        _resources = resources;
    }

    /// <summary>Canonical root selected by the host.</summary>
    public string Root { get; }

    /// <summary>Explicit opaque identity resolved from the selected root's marker.</summary>
    public WorkspaceId Id { get; }

    /// <summary>Enabled grants that do not overlap the workspace root.</summary>
    public IReadOnlyList<SourceGrant> VisibleSources { get; }

    /// <summary>Disabled grants with residual derived rows, or all disabled grants when the index state could not be read.</summary>
    public IReadOnlyList<SourceGrant> RevocationCleanupCandidates { get; }

    /// <summary>Whether an index-read failure prevented confirming which disabled grants have residual rows.</summary>
    public bool RevocationCleanupStateUnknown { get; }

    /// <summary>Grants excluded by the authoritative workspace overlap policy.</summary>
    public IReadOnlyCollection<string> ExcludedSourceIds { get; }

    /// <summary>Host resources owned by this preparation until ownership is transferred or disposed.</summary>
    public IWorkspaceResources Resources => _resources ?? throw new ObjectDisposedException(nameof(WorkspaceOpenPreparation));

    /// <summary>Transfers the prepared resource owner exactly once to the current host.</summary>
    public IWorkspaceResources TransferResources() => Interlocked.Exchange(ref _resources, null)
        ?? throw new InvalidOperationException("Workspace preparation resources were already transferred or disposed.");

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var resources = Interlocked.Exchange(ref _resources, null);
        if (resources is not null) await resources.DisposeAsync().ConfigureAwait(false);
    }
}
