using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Core.Workspaces;

/// <summary>One host-owned, cancellable watcher/reconciliation resource.</summary>
public interface ISourceReconciler : IDisposable, IAsyncDisposable
{
    /// <summary>Enables notifications only after its owning host has been published.</summary>
    void Activate();
    /// <summary>Runs one bounded reconciliation for the already-authorized source.</summary>
    Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant,
        CancellationToken cancellationToken = default);
}

/// <summary>Result of a background attempt and the highest hint generation captured before its scan.</summary>
public sealed record BackgroundReconciliationNotice(long RequestedGeneration, SourceReconciliationResult Result);

/// <summary>Optional observation of completed background reconciliation; not a new scan or mutation authority.</summary>
public interface ISourceReconciliationNotifications
{
    /// <summary>Publishes the existing watcher result on its worker thread; consumers must revalidate their owner.</summary>
    event Action<BackgroundReconciliationNotice>? BackgroundReconciled;
    /// <summary>Requests a bounded catch-up through the same active watcher and returns its hint generation.
    /// Older notices may finish afterward and must not be used as evidence for a new observer.
    /// Null means the watcher is inactive or retired.</summary>
    long? RequestCatchUp();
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
    /// <summary>Closes admission of new owner-scoped derived-index writes without waiting or invoking callbacks.</summary>
    void Retire();
    /// <summary>Looks up the resource for one already prepared source.</summary>
    ISourceReconciler? GetReconciler(string sourceId);
    /// <summary>Adds the watcher for a newly committed source grant when its root is reachable.</summary>
    bool TryAddReconciler(SourceGrant grant);
    /// <summary>Stops and drains the captured source resource before its derived index can be cleaned.</summary>
    ValueTask StopAndDrainSourceAsync(string sourceId);
    /// <summary>Asynchronously stops current watchers while retaining this workspace owner for later reactivation.</summary>
    ValueTask StopWatchersAsync();
    /// <summary>Activates passive watchers after publication and updates this owner's current unavailable scope.</summary>
    void Activate();
}

/// <summary>Explicit evidence that a workspace owner has not crossed its synchronous retirement boundary.</summary>
public interface IWorkspaceRetirementState
{
    /// <summary>Whether this owner has closed its synchronous derived-index admission boundary.</summary>
    bool IsRetired { get; }
}

/// <summary>Creates a host-owned runtime after its workspace and source scope have been prepared.</summary>
public interface IWorkspaceResourcesFactory
{
    /// <summary>Creates the watcher owner for only the validated, non-overlapping grants.</summary>
    IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
        CancellationToken cancellationToken);
}
