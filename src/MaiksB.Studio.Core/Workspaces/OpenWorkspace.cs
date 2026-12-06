using MaiksB.Studio.Core;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Opaque identity resolved from the user's explicit workspace selection.</summary>
public sealed record WorkspaceIdentityResolution(string Root, WorkspaceId Id);

/// <summary>Resolves or atomically creates the identity marker for one explicitly selected root.</summary>
public interface IWorkspaceIdentityResolver
{
    /// <summary>Resolves the persisted identity or atomically creates its marker below the explicit root.</summary>
    Task<WorkspaceIdentityResolution> ResolveAsync(string selectedRoot, CancellationToken cancellationToken);
}

/// <summary>Workspace-bound reader for current source grants.</summary>
public interface IWorkspaceSourceGrantReader
{
    /// <summary>Opaque identity of this reader's workspace.</summary>
    string WorkspaceId { get; }

    /// <summary>Reads all enabled and disabled source grants for the explicitly named workspace.</summary>
    Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken);
}

/// <summary>Workspace-bound grant and derived-index boundary used by source reconciliation.</summary>
public interface IWorkspaceReconciliationSession : ISourceGrantStore, ISourceIndexer
{
    /// <summary>Opaque identity of the reconciliation session's workspace.</summary>
    string Id { get; }
}

/// <summary>Workspace-bound persistence session, exposing only application contracts to its host.</summary>
public interface IWorkspaceSession : ISearchIndex, IWorkspaceReconciliationSession, IWorkspaceSourceGrantReader
{
    /// <inheritdoc />
    string IWorkspaceSourceGrantReader.WorkspaceId => Id;

    /// <inheritdoc />
    Task<IReadOnlyList<SourceGrant>> IWorkspaceSourceGrantReader.ReadSourceGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) => ((ISourceGrantStore)this).GetSourceGrantsAsync(workspaceId, cancellationToken);

    /// <summary>Reads enabled authorizations from the explicitly bound workspace.</summary>
    Task<IReadOnlyList<SourceGrant>> GetEnabledSourcesAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads source IDs with rows in the derived index for this explicitly bound workspace.</summary>
    Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default);

    /// <summary>Disables one authoritative source grant.</summary>
    Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default);

    /// <summary>Removes derived records following a committed source disable.</summary>
    Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default);
}

/// <summary>Opens the separated SQLite files for the explicit identity resolved by the application workflow.</summary>
public interface IWorkspaceSessionFactory
{
    /// <summary>Opens the workspace and index stores bound to the supplied identity.</summary>
    Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken);
}

/// <summary>One host-owned, cancellable watcher/reconciliation resource.</summary>
public interface ISourceReconciler : IDisposable, IAsyncDisposable
{
    /// <summary>Enables notifications only after its owning host has been published.</summary>
    void Activate();
    /// <summary>Runs one bounded reconciliation for the already-authorized source.</summary>
    Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant,
        CancellationToken cancellationToken = default);
    /// <summary>Schedules reconciliation without trusting event path payloads.</summary>
    void SignalForReconciliation();
}

/// <summary>Owns the session's watcher resources and their disposal as one prepared runtime.</summary>
public interface IWorkspaceResources : IDisposable, IAsyncDisposable
{
    /// <summary>The exact workspace session supplied when this owner was created.</summary>
    IWorkspaceSession Session { get; }
    /// <summary>Sources that could not be watched or are otherwise unavailable on this host.</summary>
    IReadOnlyCollection<string> UnavailableSourceIds { get; }
    /// <summary>Whether this owner has stopped and released its resources.</summary>
    bool IsDisposed { get; }
    /// <summary>Looks up the resource for one already prepared source.</summary>
    ISourceReconciler? GetReconciler(string sourceId);
    /// <summary>Adds the watcher for a newly committed source grant when its root is reachable.</summary>
    bool TryAddReconciler(SourceGrant grant);
    /// <summary>Stops and drains the captured source resource before its derived index can be cleaned.</summary>
    ValueTask StopAndDrainSourceAsync(string sourceId);
    /// <summary>Stops current watchers while retaining this workspace owner for a later host reactivation.</summary>
    void StopWatchers();
    /// <summary>Asynchronously stops current watchers while retaining this workspace owner for later reactivation.</summary>
    ValueTask StopWatchersAsync();
    /// <summary>Activates passive watchers after publication and updates this owner's current unavailable scope.</summary>
    void Activate();
}

/// <summary>Creates a host-owned runtime after its workspace and source scope have been prepared.</summary>
public interface IWorkspaceResourcesFactory
{
    /// <summary>Creates the watcher owner for only the validated, non-overlapping grants.</summary>
    IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
        CancellationToken cancellationToken);
}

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

/// <summary>Safe expected rejection of a selected workspace identity or its bound stores.</summary>
public sealed class WorkspaceOpenRejectedException : Exception
{
    /// <summary>Creates the safe expected failure category without exposing paths or adapter details.</summary>
    public WorkspaceOpenRejectedException() : base("The selected workspace could not be safely opened.") { }
}

/// <summary>Prepares one explicitly selected workspace without publishing it to a presentation host.</summary>
public sealed class OpenWorkspace
{
    private readonly IWorkspaceIdentityResolver _identities;
    private readonly IWorkspaceSessionFactory _sessions;
    private readonly IWorkspaceResourcesFactory _resources;

    /// <summary>Creates the UI-independent workspace-opening workflow from explicit identity and adapter ports.</summary>
    public OpenWorkspace(IWorkspaceIdentityResolver identities, IWorkspaceSessionFactory sessions,
        IWorkspaceResourcesFactory resources)
    {
        _identities = identities ?? throw new ArgumentNullException(nameof(identities));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
    }

    /// <summary>Resolves identity, opens the bound session, applies scope exclusions, and prepares host resources.</summary>
    public async Task<WorkspaceOpenPreparation> PrepareAsync(string selectedRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selectedRoot);
        cancellationToken.ThrowIfCancellationRequested();
        var identity = await _identities.ResolveAsync(selectedRoot, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SourcePathRules.SamePath(identity.Root, selectedRoot)) throw new WorkspaceOpenRejectedException();
        var session = await _sessions.OpenAsync(identity.Root, identity.Id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(session.Id, identity.Id.Value, StringComparison.Ordinal))
            throw new WorkspaceOpenRejectedException();

        var grants = await session.GetSourceGrantsAsync(session.Id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var visible = new List<SourceGrant>(grants.Count);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grant in grants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!grant.IsEnabled) continue;
            if (!SourcePathRules.Overlaps(identity.Root, grant.Root))
            {
                visible.Add(grant);
                continue;
            }

            excluded.Add(grant.SourceId);
            try
            {
                await session.DisableSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (WorkspacePersistenceException) { /* Keep the unsafe grant excluded; retry cleanup only after its owner drains. */ }
            cancellationToken.ThrowIfCancellationRequested();
        }

        var persistedGrants = await session.GetSourceGrantsAsync(session.Id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var disabled = persistedGrants.Where(grant => !grant.IsEnabled).ToArray();
        var cleanupStateUnknown = false;
        IReadOnlyList<SourceGrant> cleanupCandidates = [];
        if (disabled.Length > 0)
        {
            try
            {
                var indexedSources = await session.GetIndexedSourceIdsAsync(session.Id, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var indexedIds = indexedSources.ToHashSet(StringComparer.Ordinal);
                cleanupCandidates = disabled.Where(grant => indexedIds.Contains(grant.SourceId)).ToArray();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (WorkspacePersistenceException)
            {
                cleanupStateUnknown = true;
                cleanupCandidates = disabled;
            }
        }
        var resources = _resources.Create(session, Array.AsReadOnly(visible.ToArray()), cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(resources.Session, session)) throw new WorkspaceOpenRejectedException();
            return new WorkspaceOpenPreparation(identity.Root, identity.Id, Array.AsReadOnly(visible.ToArray()),
                Array.AsReadOnly(cleanupCandidates.ToArray()), cleanupStateUnknown,
                Array.AsReadOnly(excluded.ToArray()), resources);
        }
        catch
        {
            await resources.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
