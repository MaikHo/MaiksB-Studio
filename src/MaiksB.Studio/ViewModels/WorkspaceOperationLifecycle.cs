using System.Reactive;
using System.Reactive.Linq;
using System.Runtime.ExceptionServices;
using ReactiveUI;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns the single window-bound activation and operation cancellation lifetime shared by its presentation modules.</summary>
public sealed class WorkspaceOperationLifecycle : ReactiveObject
{
    private readonly IUiDispatcher _dispatcher;
    private readonly object _drainingSessionsGate = new();
    private readonly List<WorkspaceOperationSession> _drainingSessions = [];
    private WorkspaceOperationSession? _session;
    private CancellationTokenSource? _activeOperation;
    private Task _nativePickerCompletion = Task.CompletedTask;
    private bool _shutdownRequested;
    private int _shutdownProtectedOperations;
    private bool _isDeactivating;
    private bool _isBusy;

    /// <summary>Creates the lifecycle owned by one composed workspace window.</summary>
    public WorkspaceOperationLifecycle(IUiDispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        CancelOperationCommand = ReactiveCommand.Create(CancelOperation, this.WhenAnyValue(owner => owner.IsBusy));
    }

    /// <summary>Whether one window operation currently owns the shared busy state.</summary>
    public bool IsBusy { get => _isBusy; private set => this.RaiseAndSetIfChanged(ref _isBusy, value); }

    /// <summary>Whether the owning window is currently active.</summary>
    public bool IsActive => _session?.IsActive == true;

    /// <summary>Cancels the one active window operation.</summary>
    public ReactiveCommand<Unit, Unit> CancelOperationCommand { get; }

    internal event Action? CancellationCallbackFailed;
    internal WorkspaceOperationSession? CurrentSession => _session;

    // Protected storage operations veto close until their outcome settles, so shutdown
    // cannot dispose the owner while a write may still be committing.
    internal IDisposable? TryBeginShutdownProtectedOperation()
    {
        lock (_drainingSessionsGate)
        {
            if (_shutdownRequested) return null;
            _shutdownProtectedOperations++;
        }
        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            lock (_drainingSessionsGate) _shutdownProtectedOperations--;
        });
    }

    internal bool TryBeginShutdown()
    {
        lock (_drainingSessionsGate)
        {
            if (_shutdownProtectedOperations != 0) return false;
            _shutdownRequested = true;
            return true;
        }
    }

    internal void ResumeAfterShutdownVeto()
    {
        lock (_drainingSessionsGate) _shutdownRequested = false;
    }

    internal void Activate()
    {
        VerifyUiThread();
        if (_isDeactivating)
            throw new InvalidOperationException("A window operation session cannot be activated during deactivation.");
        Deactivate();
        _session = new WorkspaceOperationSession();
        IsBusy = false;
    }

    internal void Deactivate()
    {
        VerifyUiThread();
        if (_isDeactivating)
            throw new InvalidOperationException("A window operation session cannot be deactivated reentrantly.");
        var session = _session;
        if (session is null) return;

        _isDeactivating = true;
        List<Exception>? failures = null;
        try
        {
            _session = null;
            session.IsActive = false;
            lock (_drainingSessionsGate)
            {
                if (!session.IsDisposed && !_drainingSessions.Contains(session)) _drainingSessions.Add(session);
            }
            _activeOperation = null;

            var busyChanged = _isBusy;
            if (busyChanged)
            {
                try { this.RaisePropertyChanging(nameof(IsBusy)); }
                catch (Exception error) { (failures ??= []).Add(error); }
                _isBusy = false;
            }

            try { CancelTokenSource(session, session.Lifetime); }
            catch (Exception error) { (failures ??= []).Add(error); }

            if (busyChanged)
            {
                try { this.RaisePropertyChanged(nameof(IsBusy)); }
                catch (Exception error) { (failures ??= []).Add(error); }
            }
        }
        finally
        {
            _isDeactivating = false;
        }

        if (failures is null) return;
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException("Window deactivation completed with observer or cancellation failures.", failures);
    }

    /// <summary>Invalidates the current window session and waits until its active operations have released their linked tokens.</summary>
    internal Task DeactivateAndDrainAsync()
    {
        VerifyUiThread();
        Exception? deactivationFailure = null;
        try { Deactivate(); }
        catch (Exception error) { deactivationFailure = error; }
        WorkspaceOperationSession[] sessions;
        lock (_drainingSessionsGate) sessions = _drainingSessions.ToArray();
        return AwaitSessionDrainAsync(sessions, deactivationFailure);
    }

    /// <summary>Captures the native picker slot that must finish before the desktop can close.</summary>
    internal Task WaitForNativePickerCompletionAsync()
    {
        VerifyUiThread();
        return _nativePickerCompletion;
    }

    private static async Task AwaitSessionDrainAsync(IReadOnlyList<WorkspaceOperationSession> sessions, Exception? deactivationFailure)
    {
        await Task.WhenAll(sessions.Select(session => session.DrainCompletion.Task)).ConfigureAwait(false);
        if (deactivationFailure is not null) ExceptionDispatchInfo.Capture(deactivationFailure).Throw();
    }

    internal async Task RunAsync(Func<CancellationToken, WorkspaceOperationSession, Task> operation,
        CancellationToken commandToken, Action<Exception, WorkspaceOperationSession, CancellationToken> onError,
        Action? onStarted = null)
    {
        var session = _session;
        try { VerifyUiThread(); }
        catch (Exception error)
        {
            if (session is not null && session.IsActive) onError(error, session, session.Token);
            return;
        }
        if (session is null || !session.IsActive || IsBusy) return;
        var linked = CancellationTokenSource.CreateLinkedTokenSource(session.Lifetime.Token, commandToken);
        session.UserRequestedCancellation = false;
        session.ActiveOperations++;
        _activeOperation = linked;
        try
        {
            IsBusy = true;
            onStarted?.Invoke();
            await operation(linked.Token, session);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        catch (Exception error) { onError(error, session, linked.Token); }
        finally
        {
            if (session.IsCancelling) session.DeferredOperationDisposals.Add(linked);
            else linked.Dispose();
            if (ReferenceEquals(_activeOperation, linked)) _activeOperation = null;
            session.ActiveOperations--;
            try
            {
                if (ReferenceEquals(_session, session) && session.IsActive) IsBusy = false;
            }
            finally
            {
                DisposeSessionWhenIdle(session);
            }
        }
    }

    /// <summary>Runs one window picker while retaining its native-dialog slot until the picker task really ends.</summary>
    internal async Task<string?> PickFolderAsync(Func<Task<FolderPickerOperation>> startPicker,
        CancellationToken operationToken, CancellationToken sessionToken)
    {
        ArgumentNullException.ThrowIfNull(startPicker);

        while (true)
        {
            var previousPicker = _nativePickerCompletion;
            await previousPicker.WaitAsync(operationToken);

            var slot = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reserved = await _dispatcher.InvokeAsync(() =>
            {
                VerifyUiThread();
                if (!ReferenceEquals(_nativePickerCompletion, previousPicker)) return false;
                _nativePickerCompletion = slot.Task;
                return true;
            });
            if (!reserved) continue;

            var slotTransferredToPicker = false;
            try
            {
                var pickerTask = await _dispatcher.InvokeAsync(() =>
                {
                    operationToken.ThrowIfCancellationRequested();
                    return startPicker();
                });
                var picker = await pickerTask;
                _ = picker.LateCompletionObserved.ContinueWith(_ => slot.TrySetResult(), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                slotTransferredToPicker = true;
                return await picker.AwaitSelectionAsync(operationToken, sessionToken);
            }
            finally
            {
                if (!slotTransferredToPicker) slot.TrySetResult();
            }
        }
    }

    internal bool CanApply(WorkspaceOperationSession? session, CancellationToken token) =>
        !token.IsCancellationRequested &&
        (session is null || (session.IsActive && ReferenceEquals(_session, session)));

    private void CancelOperation()
    {
        var session = _session;
        var activeOperation = _activeOperation;
        if (session is null || activeOperation is null) return;
        void CancelCapturedOperation()
        {
            if (session.IsActive && ReferenceEquals(_session, session) &&
                ReferenceEquals(_activeOperation, activeOperation))
            {
                session.UserRequestedCancellation = true;
                CancelTokenSource(session, activeOperation);
            }
        }
        if (_dispatcher.CheckAccess()) CancelCapturedOperation();
        else _dispatcher.Post(CancelCapturedOperation);
    }

    private void VerifyUiThread()
    {
        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("Operation lifecycle changes must be serialized on the UI thread.");
    }

    private void DisposeSessionWhenIdle(WorkspaceOperationSession session)
    {
        if (!session.IsActive && session.ActiveOperations == 0 && !session.IsCancelling && !session.IsDisposed)
        {
            session.IsDisposed = true;
            session.Lifetime.Dispose();
            session.DrainCompletion.TrySetResult();
            lock (_drainingSessionsGate) _drainingSessions.Remove(session);
        }
    }

    private void CancelTokenSource(WorkspaceOperationSession session, CancellationTokenSource source)
    {
        var wasCancelling = session.IsCancelling;
        var cancellationCallbackFailed = false;
        session.IsCancelling = true;
        try { source.Cancel(); }
        catch (Exception) { cancellationCallbackFailed = true; }
        finally
        {
            session.IsCancelling = wasCancelling;
            if (!wasCancelling)
            {
                foreach (var deferred in session.DeferredOperationDisposals)
                {
                    try { deferred.Dispose(); }
                    catch (Exception) { /* A broken cancellation callback must not skip remaining cleanup. */ }
                }
                session.DeferredOperationDisposals.Clear();
                DisposeSessionWhenIdle(session);
            }
        }
        if (cancellationCallbackFailed && session.IsActive && ReferenceEquals(_session, session))
            CancellationCallbackFailed?.Invoke();
    }
}

internal sealed class WorkspaceOperationSession
{
    public WorkspaceOperationSession() => Token = Lifetime.Token;
    public CancellationTokenSource Lifetime { get; } = new();
    public CancellationToken Token { get; }
    public bool IsActive { get; set; } = true;
    public int ActiveOperations { get; set; }
    public bool IsDisposed { get; set; }
    public bool IsCancelling { get; set; }
    public bool UserRequestedCancellation { get; set; }
    public List<CancellationTokenSource> DeferredOperationDisposals { get; } = new();
    public TaskCompletionSource DrainCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
