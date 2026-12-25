using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Infrastructure.Sources;

/// <summary>Treats watcher notifications as hints and converges through the bounded scanner.</summary>
public sealed class MarkdownSourceReconciler : ISourceReconciler, ISourceReconciliationNotifications
{
    private readonly IWorkspaceReconciliationSession _session;
    private readonly ReconcileSource _reconcileSource;
    private readonly SourceGrant _grant;
    private readonly string _workspaceId;
    private readonly string _root;
    private readonly FileSystemWatcher _watcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;
    private readonly object _disposeGate = new();
    private Task? _disposeTask;
    private int _dirty;
    private long _hintGeneration;
    private int _signalWorker;
    private readonly CancellationTokenSource _lifetime = new();
    private Task _periodicTask = Task.CompletedTask;
    private Task _signalWorkerTask = Task.CompletedTask;
    private int _activated;

    /// <summary>Prepares a passive watcher for one already-granted source.</summary>
    public MarkdownSourceReconciler(IWorkspaceReconciliationSession session, SourceGrant grant, ReconcileSource reconcileSource)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _reconcileSource = reconcileSource ?? throw new ArgumentNullException(nameof(reconcileSource));
        _grant = grant ?? throw new ArgumentNullException(nameof(grant));
        _workspaceId = session.WorkspaceId; _root = grant.Root;
        _watcher = new FileSystemWatcher(_root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = false };
        _watcher.Changed += Signal; _watcher.Created += Signal; _watcher.Deleted += Signal; _watcher.Renamed += Signal;
        _watcher.Error += (_, _) => SignalForReconciliation();
    }

    /// <summary>Enables event and periodic reconciliation after the host publishes its resource owner.</summary>
    public void Activate()
    {
        lock (_disposeGate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (Interlocked.Exchange(ref _activated, 1) != 0) return;
            try
            {
                _watcher.EnableRaisingEvents = true;
                _periodicTask = RunPeriodicCatchUpAsync();
            }
            catch
            {
                Volatile.Write(ref _activated, 0);
                _watcher.EnableRaisingEvents = false;
                throw;
            }
        }
    }

    /// <summary>For a file event, overflow recovery, startup catch-up or explicit manual reindex.</summary>
    public async Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedGrant);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try { await _gate.WaitAsync(operation.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        { return new(SourceReconciliationDisposition.Cancelled); }
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (!string.Equals(expectedGrant.SourceId, _grant.SourceId, StringComparison.Ordinal) ||
                !expectedGrant.SameVersion(_grant) || !SourcePathRules.SamePath(expectedGrant.Root, _grant.Root))
                return new(SourceReconciliationDisposition.InvalidBinding);
            return await _reconcileSource.ExecuteAsync(_session, _workspaceId, expectedGrant, operation.Token)
                .ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <inheritdoc />
    public event Action<BackgroundReconciliationNotice>? BackgroundReconciled;

    /// <inheritdoc />
    public long? RequestCatchUp()
    {
        lock (_disposeGate)
        {
            if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _activated) == 0) return null;
            var generation = Interlocked.Increment(ref _hintGeneration);
            Volatile.Write(ref _dirty, 1);
            if (Interlocked.CompareExchange(ref _signalWorker, 1, 0) == 0)
                _signalWorkerTask = Task.Run(ReconcileFromSignalAsync);
            return generation;
        }
    }

    /// <summary>Simulates a duplicate, lost-event recovery, or overflow notification with no trusted path payload.</summary>
    public void SignalForReconciliation() => RequestCatchUp();

    private async Task ReconcileFromSignalAsync()
    {
        try
        {
            while (Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _activated) != 0)
            {
                Interlocked.Exchange(ref _dirty, 0);
                var generation = Interlocked.Read(ref _hintGeneration);
                SourceReconciliationResult result;
                try { result = await ReconcileAsync(_grant).ConfigureAwait(false); }
                catch (OperationCanceledException) { result = new(SourceReconciliationDisposition.Cancelled); }
                catch (Exception) { result = new(SourceReconciliationDisposition.IndexFailed); }
                // A failed consumer must not prevent a later watcher signal or periodic retry.
                // No local file paths or exception details are logged.
                if (Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _activated) != 0 &&
                    BackgroundReconciled is { } handlers)
                    foreach (Action<BackgroundReconciliationNotice> handler in handlers.GetInvocationList())
                        try { handler(new(generation, result)); } catch (Exception) { }
                if (Volatile.Read(ref _dirty) == 0) break;
            }
        }
        finally
        {
            lock (_disposeGate)
            {
                Volatile.Write(ref _signalWorker, 0);
                if (Volatile.Read(ref _dirty) != 0 && Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _activated) != 0 &&
                    Interlocked.CompareExchange(ref _signalWorker, 1, 0) == 0)
                    _signalWorkerTask = Task.Run(ReconcileFromSignalAsync);
            }
        }
    }

    private async Task RunPeriodicCatchUpAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        try
        {
            while (await timer.WaitForNextTickAsync(_lifetime.Token).ConfigureAwait(false)) SignalForReconciliation();
        }
        catch (OperationCanceledException) { }
    }

    private void Signal(object sender, FileSystemEventArgs args) => SignalForReconciliation();

    /// <inheritdoc />
    public void Dispose()
    {
        _ = DisposeAsync();
    }

    private void Stop()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Volatile.Write(ref _activated, 0);
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose(); _lifetime.Cancel();
    }

    /// <summary>Stops reconciliation without blocking the UI thread on an in-flight scan.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_disposeGate) return new ValueTask(_disposeTask ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        Stop();
        await _periodicTask.ConfigureAwait(false);
        await _signalWorkerTask.ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        _gate.Release();
        _gate.Dispose();
        _lifetime.Dispose();
    }
}
