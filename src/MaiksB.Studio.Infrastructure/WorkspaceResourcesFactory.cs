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
    private readonly HashSet<string> _unavailable = new(StringComparer.Ordinal);
    private bool _disposed;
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
            if (_reconcilers.ContainsKey(grant.SourceId)) return true;
            if (!Directory.Exists(grant.Root))
            {
                _unavailable.Add(grant.SourceId);
                return false;
            }
            try
            {
                _reconcilers.Add(grant.SourceId, new MarkdownSourceReconciler(
                    (ISourceIndexer)Session, Session.Id, grant, scanner));
                _unavailable.Remove(grant.SourceId);
                return true;
            }
            catch (Exception error) when (IsSourceUnavailable(error))
            {
                _unavailable.Add(grant.SourceId);
                return false;
            }
        }
    }

    public ISourceReconciler? RemoveReconciler(string sourceId)
    {
        lock (_gate)
        {
            _unavailable.Remove(sourceId);
            if (!_reconcilers.Remove(sourceId, out var reconciler)) return null;
            return reconciler;
        }
    }

    public void Dispose()
    {
        var values = Stop();
        foreach (var value in values) value.Dispose();
    }

    public void StopWatchers()
    {
        ISourceReconciler[] values;
        lock (_gate)
        {
            if (_disposed) return;
            values = _reconcilers.Values.ToArray();
            _reconcilers.Clear();
        }
        foreach (var value in values) value.Dispose();
    }

    public ValueTask StopWatchersAsync()
    {
        ISourceReconciler[] values;
        lock (_gate)
        {
            if (_disposed) return ValueTask.CompletedTask;
            values = _reconcilers.Values.ToArray();
            _reconcilers.Clear();
        }
        return new ValueTask(DisposeAllAsync(values));
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposeTask is not null) return new ValueTask(_disposeTask);
            _disposed = true;
            var values = _reconcilers.Values.ToArray();
            _reconcilers.Clear();
            _unavailable.Clear();
            _disposeTask = DisposeAllAsync(values);
            return new ValueTask(_disposeTask);
        }
    }

    private ISourceReconciler[] Stop()
    {
        lock (_gate)
        {
            if (_disposed) return Array.Empty<ISourceReconciler>();
            _disposed = true;
            var values = _reconcilers.Values.ToArray();
            _reconcilers.Clear();
            _unavailable.Clear();
            return values;
        }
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
