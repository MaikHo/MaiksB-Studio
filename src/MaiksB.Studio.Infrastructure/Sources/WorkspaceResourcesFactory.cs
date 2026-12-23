using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using System.Diagnostics;

namespace MaiksB.Studio.Infrastructure.Sources;

/// <summary>Creates one disposable owner for a workspace session's watcher adapters.</summary>
public sealed class WorkspaceResourcesFactory : IWorkspaceResourcesFactory
{
    private readonly IMarkdownSourceScanner _scanner;
    private readonly Func<IWorkspaceReconciliationSession, SourceGrant, ISourceReconciler> _createReconciler;

    /// <summary>Creates production resources using the bounded Markdown reconciler.</summary>
    public WorkspaceResourcesFactory(IMarkdownSourceScanner scanner)
        : this(scanner, new ReconcileSource(scanner)) { }

    /// <summary>Creates production resources that route every reconciliation trigger through one Core use case.</summary>
    public WorkspaceResourcesFactory(IMarkdownSourceScanner scanner, ReconcileSource reconcileSource)
        : this(scanner, (session, grant, _) => new MarkdownSourceReconciler(session, grant, reconcileSource)) { }

    internal WorkspaceResourcesFactory(IMarkdownSourceScanner scanner,
        Func<IWorkspaceReconciliationSession, SourceGrant, IMarkdownSourceScanner, ISourceReconciler> createReconciler)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        ArgumentNullException.ThrowIfNull(createReconciler);
        _createReconciler = (session, grant) => createReconciler(session, grant, _scanner);
    }

    /// <inheritdoc />
    public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(grants);
        if (session is not IWorkspaceIndexWriteRetirement retirement)
            throw new InvalidOperationException("Workspace sessions must support index-write retirement.");
        var resources = new WorkspaceResources(session, retirement, _createReconciler);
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
internal sealed class WorkspaceResources(IWorkspaceSession session, IWorkspaceIndexWriteRetirement retirement,
    Func<IWorkspaceReconciliationSession, SourceGrant, ISourceReconciler> createReconciler) :
    IWorkspaceResources, IWorkspaceRetirementState
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ISourceReconciler> _reconcilers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ISourceReconciler> _pendingDrains = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SourceGrant> _grants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _sourceDrainTasks = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unavailable = new(StringComparer.Ordinal);
    private bool _activated;
    private int _retired;
    private bool _disposed;
    private Task? _disposeTask;

    public IWorkspaceSession Session { get; } = session;
    private IWorkspaceIndexWriteRetirement Retirement { get; } = retirement;
    public bool IsDisposed { get { lock (_gate) return _disposed; } }
    public bool IsRetired => Volatile.Read(ref _retired) != 0;
    public IReadOnlyCollection<string> UnavailableSourceIds { get { lock (_gate) return _unavailable.ToArray(); } }

    public ISourceReconciler? GetReconciler(string sourceId)
    {
        lock (_gate) return _reconcilers.GetValueOrDefault(sourceId);
    }

    public bool TryAddReconciler(SourceGrant grant)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed || Volatile.Read(ref _retired) != 0, this);
            _grants[grant.SourceId] = grant;
            if (_pendingDrains.ContainsKey(grant.SourceId) || _sourceDrainTasks.ContainsKey(grant.SourceId))
            {
                _unavailable.Add(grant.SourceId);
                return false;
            }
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
            return new(BeginSourceDrainLocked(sourceId));
        }
    }

    public void Activate()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed || Volatile.Read(ref _retired) != 0, this);
            if (_activated) return;
            _activated = true;
            foreach (var grant in _grants.Values.ToArray())
            {
                if (_pendingDrains.ContainsKey(grant.SourceId) || _sourceDrainTasks.ContainsKey(grant.SourceId))
                {
                    var sourceDrain = BeginSourceDrainLocked(grant.SourceId);
                    ObserveBestEffort(RecreateAfterDrainAsync(grant.SourceId, sourceDrain));
                    continue;
                }
                if (!_reconcilers.TryGetValue(grant.SourceId, out var reconciler) &&
                    !TryCreateReconcilerLocked(grant, out reconciler)) continue;
                TryActivateLocked(grant.SourceId, reconciler);
            }
        }
    }

    public void Dispose() => ObserveBestEffort(Stop(disposeOwner: true));

    /// <summary>Closes old-owner index admission synchronously without stopping or draining on the caller thread.</summary>
    public void Retire()
    {
        // Close adapter admission on every call before allowing any caller to observe local retirement.
        // The capability only flips an in-memory gate; it does not wait for SQL, callbacks or drains.
        Retirement.RetireIndexWrites();
        Interlocked.Exchange(ref _retired, 1);
    }

    public ValueTask StopWatchersAsync() => new(ObserveBestEffort(Stop(disposeOwner: false)));

    public ValueTask DisposeAsync() => new(ObserveBestEffort(Stop(disposeOwner: true)));

    private Task Stop(bool disposeOwner)
    {
        if (disposeOwner) Retire();
        lock (_gate)
        {
            if (_disposed && !disposeOwner) return _disposeTask ?? Task.CompletedTask;
            _activated = false;
            if (disposeOwner)
            {
                _disposed = true;
                _grants.Clear();
                _unavailable.Clear();
            }
            var sourceIds = _reconcilers.Keys.Concat(_pendingDrains.Keys).Concat(_sourceDrainTasks.Keys)
                .Distinct(StringComparer.Ordinal).ToArray();
            var drains = sourceIds.Select(BeginSourceDrainLocked).ToArray();
            var completion = Task.WhenAll(drains);
            if (disposeOwner) _disposeTask = completion;
            return completion;
        }
    }

    private bool TryCreateReconcilerLocked(SourceGrant grant, out ISourceReconciler reconciler)
    {
        reconciler = null!;
        if (Volatile.Read(ref _retired) != 0) return false;
        if (_pendingDrains.ContainsKey(grant.SourceId) || _sourceDrainTasks.ContainsKey(grant.SourceId))
        {
            _unavailable.Add(grant.SourceId);
            return false;
        }
        if (!Directory.Exists(grant.Root))
        {
            _unavailable.Add(grant.SourceId);
            return false;
        }
        try
        {
            reconciler = createReconciler(Session, grant);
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
        if (Volatile.Read(ref _retired) != 0) return false;
        if (!_grants.TryGetValue(sourceId, out var grant) || !Directory.Exists(grant.Root))
        {
            _reconcilers.Remove(sourceId);
            _unavailable.Add(sourceId);
            _pendingDrains[sourceId] = reconciler;
            ObserveBestEffort(BeginSourceDrainLocked(sourceId));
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
            _pendingDrains[sourceId] = reconciler;
            ObserveBestEffort(BeginSourceDrainLocked(sourceId));
            return false;
        }
    }

    private Task BeginSourceDrainLocked(string sourceId)
    {
        if (_sourceDrainTasks.TryGetValue(sourceId, out var existing)) return existing;
        if (!_pendingDrains.TryGetValue(sourceId, out var reconciler))
        {
            if (!_reconcilers.Remove(sourceId, out reconciler)) return Task.CompletedTask;
            _pendingDrains[sourceId] = reconciler;
        }

        try { reconciler.Dispose(); }
        catch (Exception error) { return Task.FromException(error); }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _sourceDrainTasks[sourceId] = completion.Task;
        _ = DrainSourceAsync(sourceId, reconciler, completion);
        return completion.Task;
    }

    private async Task DrainSourceAsync(string sourceId, ISourceReconciler reconciler,
        TaskCompletionSource completion)
    {
        await Task.Yield();
        Exception? failure = null;
        try { await reconciler.DisposeAsync().ConfigureAwait(false); }
        catch (Exception error) { failure = error; }

        lock (_gate)
        {
            if (failure is null) _pendingDrains.Remove(sourceId);
            _sourceDrainTasks.Remove(sourceId);
        }

        // Publish completion only after the failed task is no longer registered. Otherwise
        // an awaiting explicit retry can observe and re-await the same failed drain task.
        if (failure is null) completion.TrySetResult();
        else completion.TrySetException(failure);
    }

    private async Task RecreateAfterDrainAsync(string sourceId, Task drainTask)
    {
        await drainTask.ConfigureAwait(false);
        lock (_gate)
        {
            if (!_activated || Volatile.Read(ref _retired) != 0 || _disposed || !_grants.TryGetValue(sourceId, out var grant) ||
                _reconcilers.ContainsKey(sourceId) || _pendingDrains.ContainsKey(sourceId) || _sourceDrainTasks.ContainsKey(sourceId))
                return;
            if (TryCreateReconcilerLocked(grant, out var reconciler)) TryActivateLocked(sourceId, reconciler);
        }
    }

    private static Task ObserveBestEffort(Task task)
    {
        _ = task.ContinueWith(completed =>
            {
                _ = completed.Exception;
                Trace.TraceError("Workspace shutdown could not confirm every source drain.");
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return task;
    }

    private static bool IsSourceUnavailable(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or PlatformNotSupportedException;
}
