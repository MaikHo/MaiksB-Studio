using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Sources;

/// <summary>Creates one disposable owner for a workspace session's watcher adapters.</summary>
public sealed class WorkspaceResourcesFactory(IMarkdownSourceScanner scanner) : IWorkspaceResourcesFactory
{
    /// <inheritdoc />
    public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(grants);
        var resources = new WorkspaceResources(session, scanner);
        try
        {
            foreach (var grant in grants)
            {
                cancellationToken.ThrowIfCancellationRequested();
                resources.TryAddReconciler(grant);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return resources;
        }
        catch
        {
            resources.Dispose();
            throw;
        }
    }
}

/// <summary>Owns all watcher/reconciliation objects prepared for one explicitly opened workspace.</summary>
internal sealed class WorkspaceResources(IWorkspaceSession session, IMarkdownSourceScanner scanner) : IWorkspaceResources
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ISourceReconciler> _reconcilers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SourceGrant> _grants = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unavailable = new(StringComparer.Ordinal);
    private bool _activated;
    private bool _disposed;
    private Task _drainTask = Task.CompletedTask;
    private Task? _disposeTask;

    public IWorkspaceSession Session { get; } = session;
    public bool IsDisposed { get { lock (_gate) return _disposed; } }
    public IReadOnlyCollection<string> UnavailableSourceIds { get { lock (_gate) return _unavailable.ToArray(); } }

    public ISourceReconciler? GetReconciler(string sourceId)
    {
        lock (_gate) return _reconcilers.GetValueOrDefault(sourceId);
    }

    public bool TryAddReconciler(SourceGrant grant)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _grants[grant.SourceId] = grant;
            if (_reconcilers.ContainsKey(grant.SourceId)) return true;
            if (!TryCreateReconcilerLocked(grant, out var reconciler)) return false;
            if (!_activated) return true;
            return TryActivateLocked(grant.SourceId, reconciler);
        }
    }

    public ValueTask StopAndDrainSourceAsync(string sourceId)
    {
        lock (_gate)
        {
            _grants.Remove(sourceId);
            _unavailable.Remove(sourceId);
            if (_disposed) return new(_disposeTask ?? _drainTask);
            if (_reconcilers.Remove(sourceId, out var reconciler))
            {
                TrackDrainLocked([reconciler]);
            }
            return new(_drainTask);
        }
    }

    public void Activate()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_activated) return;
            _activated = true;
            foreach (var grant in _grants.Values.ToArray())
            {
                if (!_reconcilers.TryGetValue(grant.SourceId, out var reconciler) &&
                    !TryCreateReconcilerLocked(grant, out reconciler)) continue;
                TryActivateLocked(grant.SourceId, reconciler);
            }
        }
    }

    public void Dispose() => Stop(disposeOwner: true);

    public void StopWatchers() => Stop(disposeOwner: false);

    public ValueTask StopWatchersAsync() => new(Stop(disposeOwner: false));

    public ValueTask DisposeAsync() => new(Stop(disposeOwner: true));

    private Task Stop(bool disposeOwner)
    {
        lock (_gate)
        {
            if (_disposed) return _disposeTask ?? _drainTask;
            _activated = false;
            var values = _reconcilers.Values.ToArray();
            _reconcilers.Clear();
            if (disposeOwner)
            {
                _disposed = true;
                _grants.Clear();
                _unavailable.Clear();
            }
            TrackDrainLocked(values);
            if (disposeOwner) _disposeTask = _drainTask;
            return _disposeTask ?? _drainTask;
        }
    }

    private bool TryCreateReconcilerLocked(SourceGrant grant, out ISourceReconciler reconciler)
    {
        reconciler = null!;
        if (!Directory.Exists(grant.Root))
        {
            _unavailable.Add(grant.SourceId);
            return false;
        }
        try
        {
            reconciler = new MarkdownSourceReconciler(Session, Session.Id, grant, scanner);
            _reconcilers.Add(grant.SourceId, reconciler);
            _unavailable.Remove(grant.SourceId);
            return true;
        }
        catch (Exception error) when (IsSourceUnavailable(error))
        {
            _unavailable.Add(grant.SourceId);
            return false;
        }
    }

    private bool TryActivateLocked(string sourceId, ISourceReconciler reconciler)
    {
        if (!_grants.TryGetValue(sourceId, out var grant) || !Directory.Exists(grant.Root))
        {
            _reconcilers.Remove(sourceId);
            _unavailable.Add(sourceId);
            TrackDrainLocked([reconciler]);
            return false;
        }
        try
        {
            reconciler.Activate();
            return true;
        }
        catch (Exception error) when (IsSourceUnavailable(error))
        {
            _reconcilers.Remove(sourceId);
            _unavailable.Add(sourceId);
            TrackDrainLocked([reconciler]);
            return false;
        }
    }

    private void TrackDrainLocked(IEnumerable<ISourceReconciler> reconcilers)
    {
        var values = reconcilers.ToArray();
        if (values.Length == 0) return;
        var newDrain = DisposeAllAsync(values);
        _drainTask = Task.WhenAll(_drainTask, newDrain);
    }

    private static async Task DisposeAllAsync(IEnumerable<ISourceReconciler> reconcilers)
    {
        var values = reconcilers.ToArray();
        foreach (var value in values) value.Dispose();
        foreach (var value in values)
        {
            try { await value.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { /* Cleanup failures do not restore a revoked watcher. */ }
        }
    }

    private static bool IsSourceUnavailable(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or PlatformNotSupportedException;
}
