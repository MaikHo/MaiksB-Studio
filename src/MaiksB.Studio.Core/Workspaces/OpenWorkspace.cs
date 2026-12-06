using MaiksB.Studio.Core;
using MaiksB.Studio.Core.Search;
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

/// <summary>Workspace-bound persistence session, exposing only application contracts to its host.</summary>
public interface IWorkspaceSession : ISearchIndex, ISourceGrantStore, ISourceIndexer
{
    /// <summary>Opaque identity of this session's workspace.</summary>
    string Id { get; }

    /// <summary>Reads enabled authorizations from the explicitly bound workspace.</summary>
    Task<IReadOnlyList<SourceGrant>> GetEnabledSourcesAsync(CancellationToken cancellationToken = default);

    /// <summary>Disables one authoritative source grant.</summary>
    Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default);

    /// <summary>Removes derived records following a committed source disable.</summary>
    Task CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default);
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
    Task<MarkdownScanResult> ReconcileAsync(CancellationToken cancellationToken = default);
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
    /// <summary>Detaches one source watcher so the host can dispose it after a committed revocation.</summary>
    ISourceReconciler? RemoveReconciler(string sourceId);
    /// <summary>Stops current watchers while retaining this workspace owner for a later host reactivation.</summary>
    void StopWatchers();
    /// <summary>Asynchronously stops current watchers while retaining this workspace owner for later reactivation.</summary>
    ValueTask StopWatchersAsync();
    /// <summary>Activates passive watchers after the owning host has published this resource set.</summary>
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
        IReadOnlyCollection<string> excludedSourceIds, IWorkspaceResources resources)
    {
        Root = root;
        Id = id;
        VisibleSources = visibleSources;
        ExcludedSourceIds = excludedSourceIds;
        _resources = resources;
    }

    /// <summary>Canonical root selected by the host.</summary>
    public string Root { get; }

    /// <summary>Explicit opaque identity resolved from the selected root's marker.</summary>
    public WorkspaceId Id { get; }

    /// <summary>Enabled grants that do not overlap the workspace root.</summary>
    public IReadOnlyList<SourceGrant> VisibleSources { get; }

    /// <summary>Grants excluded by workspace overlap or unavailable source adapters.</summary>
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

        var grants = await session.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var visible = new List<SourceGrant>(grants.Count);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grant in grants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!SourcePathRules.Overlaps(identity.Root, grant.Root))
            {
                visible.Add(grant);
                continue;
            }

            excluded.Add(grant.SourceId);
            var disabled = false;
            try
            {
                await session.DisableSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false);
                disabled = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (WorkspacePersistenceException) { /* Keep the unsafe grant excluded; an unconfirmed revocation must not remove index rows. */ }
            cancellationToken.ThrowIfCancellationRequested();
            if (disabled)
            {
                try
                {
                    await session.CleanupRevokedSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (WorkspacePersistenceException) { /* Authoritative revocation stands; derived cleanup is best-effort. */ }
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        var resources = _resources.Create(session, Array.AsReadOnly(visible.ToArray()), cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(resources.Session, session)) throw new WorkspaceOpenRejectedException();
            excluded.UnionWith(resources.UnavailableSourceIds);
            return new WorkspaceOpenPreparation(identity.Root, identity.Id, Array.AsReadOnly(visible.ToArray()),
                Array.AsReadOnly(excluded.ToArray()), resources);
        }
        catch
        {
            await resources.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
