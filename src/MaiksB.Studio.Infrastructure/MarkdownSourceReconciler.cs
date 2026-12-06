using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Sources;

/// <summary>Treats watcher notifications as hints and converges through the bounded scanner.</summary>
public sealed class MarkdownSourceReconciler : ISourceReconciler
{
    private readonly ISourceIndexer _indexer;
    private readonly IMarkdownSourceScanner _scanner;
    private readonly string _workspaceId;
    private readonly string _sourceId;
    private readonly string _root;
    private readonly FileSystemWatcher _watcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;
    private readonly object _disposeGate = new();
    private Task? _disposeTask;
    private int _dirty;
    private int _signalWorker;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _periodicTask;

    /// <summary>Starts watching one already-granted source; watcher errors trigger the same full reconciliation.</summary>
    public MarkdownSourceReconciler(ISourceIndexer indexer, string workspaceId, SourceGrant grant,
        IMarkdownSourceScanner scanner)
    {
        _indexer = indexer; _workspaceId = workspaceId; _scanner = scanner; _sourceId = grant.SourceId; _root = grant.Root;
        _watcher = new FileSystemWatcher(_root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = true };
        _watcher.Changed += Signal; _watcher.Created += Signal; _watcher.Deleted += Signal; _watcher.Renamed += Signal;
        _watcher.Error += (_, _) => SignalForReconciliation();
        _periodicTask = RunPeriodicCatchUpAsync();
    }

    /// <summary>For a file event, overflow recovery, startup catch-up or explicit manual reindex.</summary>
    public async Task<MarkdownScanResult> ReconcileAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _gate.WaitAsync(operation.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var scan = await _scanner.ScanAsync(_root, operation.Token).ConfigureAwait(false);
            if (scan.Status == ScanStatus.Complete)
                await _indexer.IndexCompleteSourceAsync(_workspaceId, _sourceId, scan, operation.Token).ConfigureAwait(false);
            return scan;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Simulates a duplicate, lost-event recovery, or overflow notification with no trusted path payload.</summary>
    public void SignalForReconciliation()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        Volatile.Write(ref _dirty, 1);
        if (Interlocked.CompareExchange(ref _signalWorker, 1, 0) == 0) _ = ReconcileFromSignalAsync();
    }

    private async Task ReconcileFromSignalAsync()
    {
        do
        {
            Interlocked.Exchange(ref _dirty, 0);
            try { await ReconcileAsync().ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception) { /* A later watcher signal or manual reconciliation retries without logging local paths. */ }
        } while (Volatile.Read(ref _dirty) != 0 && Volatile.Read(ref _disposed) == 0);
        Volatile.Write(ref _signalWorker, 0);
        if (Volatile.Read(ref _dirty) != 0 && Volatile.Read(ref _disposed) == 0 && Interlocked.CompareExchange(ref _signalWorker, 1, 0) == 0)
            await ReconcileFromSignalAsync().ConfigureAwait(false);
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
        await _gate.WaitAsync().ConfigureAwait(false);
        _gate.Release();
        _gate.Dispose();
        _lifetime.Dispose();
    }
}
