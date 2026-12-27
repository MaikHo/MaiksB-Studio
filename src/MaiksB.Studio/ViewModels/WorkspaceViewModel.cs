using MaiksB.Studio.Localization;
using MaiksB.Studio.Core.Sources;
using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;
using System.Collections.ObjectModel;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns the selected workspace presentation and transfers its prepared resources to the window owner.</summary>
public sealed class WorkspaceViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly OpenWorkspace _openWorkspace;
    private readonly CreateWorkspaceSnapshot _createWorkspaceSnapshot;
    private readonly RestoreWorkspaceSnapshot _restoreWorkspaceSnapshot;
    private readonly IWorkspaceSnapshotRestorer _snapshotRestorer;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Action<WorkspaceOpenPresentation> _applyWorkspaceAdoption;
    private Func<bool> _canSwitchWorkspace = () => true;
    private readonly object _openGate = new();
    private readonly ObservableCollection<RecentWorkspaceEntry> _recentWorkspaceItems = [];
    private readonly ReadOnlyObservableCollection<RecentWorkspaceEntry> _recentWorkspaces;
    private int _openAttempt;
    private WorkspaceOperationError? _operationError;
    private RecentWorkspaceEntry? _selectedRecentWorkspace;
    private SnapshotMessage? _snapshotMessage;
    private RestoreMessage? _restoreMessage;
    private string _restoreWorkspaceFolderName = string.Empty;
    private const int RecentWorkspaceLimit = 5;

    /// <summary>Safe presentation category for the most recent workspace-opening failure.</summary>
    public enum WorkspaceOperationError
    {
        /// <summary>An expected path, identity, or persistence rejection.</summary>
        Expected,
        /// <summary>An unexpected runtime or adapter failure.</summary>
        Unexpected
    }

    /// <summary>Creates the workspace presentation with the shared window owner and the existing transition collaborator.</summary>
    internal WorkspaceViewModel(OpenWorkspace openWorkspace, CreateWorkspaceSnapshot createWorkspaceSnapshot,
        RestoreWorkspaceSnapshot restoreWorkspaceSnapshot, IWorkspaceSnapshotRestorer snapshotRestorer,
        WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, IUiDispatcher uiDispatcher,
        Action<WorkspaceOpenPresentation> applyWorkspaceAdoption)
    {
        _openWorkspace = openWorkspace ?? throw new ArgumentNullException(nameof(openWorkspace));
        _createWorkspaceSnapshot = createWorkspaceSnapshot ?? throw new ArgumentNullException(nameof(createWorkspaceSnapshot));
        _restoreWorkspaceSnapshot = restoreWorkspaceSnapshot ?? throw new ArgumentNullException(nameof(restoreWorkspaceSnapshot));
        _snapshotRestorer = snapshotRestorer ?? throw new ArgumentNullException(nameof(snapshotRestorer));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _applyWorkspaceAdoption = applyWorkspaceAdoption ?? throw new ArgumentNullException(nameof(applyWorkspaceAdoption));
        _recentWorkspaces = new ReadOnlyObservableCollection<RecentWorkspaceEntry>(_recentWorkspaceItems);
        _recentWorkspaceItems.CollectionChanged += (_, _) =>
        {
            this.RaisePropertyChanged(nameof(HasRecentWorkspaces));
            this.RaisePropertyChanged(nameof(HasAlternativeRecentWorkspaces));
        };
        ToggleLanguage = ReactiveCommand.Create(() =>
        {
            _presentation.Language = _presentation.Language == UiLanguage.Deutsch ? UiLanguage.English : UiLanguage.Deutsch;
        });
        OpenWorkspaceCommand = ReactiveCommand.CreateFromTask(OpenWorkspaceFromPickerAsync,
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy));
        OpenRecentWorkspaceCommand = ReactiveCommand.CreateFromTask(OpenRecentWorkspaceAsync,
            _operations.WhenAnyValue(owner => owner.IsBusy)
                .CombineLatest(this.WhenAnyValue(owner => owner.SelectedRecentWorkspace),
                    (busy, selected) => !busy && selected is not null));
        SaveWorkspaceSnapshotCommand = ReactiveCommand.CreateFromTask(SaveWorkspaceSnapshotAsync,
            _operations.WhenAnyValue(owner => owner.IsBusy)
                .CombineLatest(this.WhenAnyValue(owner => owner.IsWorkspaceOpen), (busy, open) => !busy && open));
        RestoreWorkspaceSnapshotCommand = ReactiveCommand.CreateFromTask(RestoreWorkspaceSnapshotAsync,
            _operations.WhenAnyValue(owner => owner.IsBusy)
                .CombineLatest(this.WhenAnyValue(owner => owner.RestoreWorkspaceFolderName),
                    (busy, name) => !busy && IsValidRestoreFolderName(name)));

        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ =>
                {
                    this.RaisePropertyChanged(nameof(Copy));
                    this.RaisePropertyChanged(nameof(WorkspaceHeader));
                    this.RaisePropertyChanged(nameof(OpenWorkspaceLabel));
                    this.RaisePropertyChanged(nameof(RecentWorkspacesLabel));
                    this.RaisePropertyChanged(nameof(OpenRecentWorkspaceLabel));
                    this.RaisePropertyChanged(nameof(Status));
                    this.RaisePropertyChanged(nameof(SaveWorkspaceSnapshotLabel));
                    this.RaisePropertyChanged(nameof(SnapshotStatus));
                    this.RaisePropertyChanged(nameof(RestoreWorkspaceSnapshotLabel));
                    this.RaisePropertyChanged(nameof(WorkspaceBackupRestoreLabel));
                    this.RaisePropertyChanged(nameof(RestoreWorkspaceFolderNameLabel));
                    this.RaisePropertyChanged(nameof(RestoreWorkspaceFolderNameHint));
                    this.RaisePropertyChanged(nameof(RestoreWorkspaceStatus));
                })
                .DisposeWith(disposables);

            _operations.WhenAnyValue(owner => owner.IsBusy)
                .Where(isBusy => isBusy)
                .Subscribe(_ => OperationError = null)
                .DisposeWith(disposables);
        });
    }

    /// <summary>ReactiveUI activation owner for localized workspace bindings.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>The single window lifecycle instance shared with the other presentation modules.</summary>
    internal WorkspaceOperationLifecycle Operations => _operations;

    /// <summary>Installs the notes editor precondition without adding another workspace service.</summary>
    internal void SetWorkspaceSwitchGuard(Func<bool> canSwitchWorkspace) =>
        _canSwitchWorkspace = canSwitchWorkspace ?? throw new ArgumentNullException(nameof(canSwitchWorkspace));

    /// <summary>The window owner for the current session, resources, and local scope projections.</summary>
    internal WorkspacePresentationContext Presentation => _presentation;

    /// <summary>Interaction handled by the window's native folder-picker adapter.</summary>
    public Interaction<WorkspacePickerRequest, FolderPickerOperation> PickFolder { get; } = new();

    /// <summary>Native save-file dialog handled by the workspace view.</summary>
    public Interaction<WorkspaceSnapshotPickerRequest, FolderPickerOperation> PickWorkspaceSnapshotFile { get; } = new();

    /// <summary>Native open-file dialog used to choose one restore snapshot.</summary>
    public Interaction<WorkspaceRestorePickerRequest, FolderPickerOperation> PickWorkspaceRestoreSnapshotFile { get; } = new();

    /// <summary>Native folder dialog used to choose the parent of a new restore target.</summary>
    public Interaction<WorkspaceRestorePickerRequest, FolderPickerOperation> PickWorkspaceRestoreTargetParent { get; } = new();

    /// <summary>Opens a folder explicitly selected by the user.</summary>
    public ReactiveCommand<Unit, Unit> OpenWorkspaceCommand { get; }

    /// <summary>Explicitly opens the selected session-local recent workspace.</summary>
    public ReactiveCommand<Unit, Unit> OpenRecentWorkspaceCommand { get; }

    /// <summary>Explicitly saves a snapshot of the selected workspace.</summary>
    public ReactiveCommand<Unit, Unit> SaveWorkspaceSnapshotCommand { get; }

    /// <summary>Restores one explicitly selected snapshot into a new, not-yet-existing workspace folder.</summary>
    public ReactiveCommand<Unit, Unit> RestoreWorkspaceSnapshotCommand { get; }

    /// <summary>Switches the shared window language between German and English.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLanguage { get; }

    /// <summary>Current shared localized copy for shell-level bindings.</summary>
    public WorkspaceCopy Copy => _presentation.Copy;

    /// <summary>Selected interface language shared by all window modules.</summary>
    public UiLanguage Language
    {
        get => _presentation.Language;
        set => _presentation.Language = value;
    }

    /// <summary>Canonical root of the selected workspace, from the shared owner transition.</summary>
    public string? WorkspacePath => _presentation.WorkspaceRoot;

    /// <summary>Safe local workspace display name.</summary>
    public string WorkspaceHeader => WorkspacePath is null ? Copy.EmptyTitle : Path.GetFileName(WorkspacePath);

    /// <summary>Localized explicit workspace-open action.</summary>
    public string OpenWorkspaceLabel => Copy.OpenWorkspace;

    /// <summary>Session-local list of workspaces opened successfully by explicit user action.</summary>
    public ReadOnlyObservableCollection<RecentWorkspaceEntry> RecentWorkspaces => _recentWorkspaces;

    /// <summary>Whether a workspace has been opened successfully during this application session.</summary>
    public bool HasRecentWorkspaces => _recentWorkspaceItems.Count > 0;

    /// <summary>Whether the session offers a different recent workspace to switch to.</summary>
    public bool HasAlternativeRecentWorkspaces => _recentWorkspaceItems.Count > 1;

    /// <summary>Currently highlighted recent item; highlighting alone never opens or activates it.</summary>
    public RecentWorkspaceEntry? SelectedRecentWorkspace
    {
        get => _selectedRecentWorkspace;
        set => this.RaiseAndSetIfChanged(ref _selectedRecentWorkspace, value);
    }

    /// <summary>Localized heading for recent workspaces held only during the current application session.</summary>
    public string RecentWorkspacesLabel => Copy.RecentWorkspaces;

    /// <summary>Localized explicit action for opening the selected recent workspace.</summary>
    public string OpenRecentWorkspaceLabel => Copy.OpenRecentWorkspace;

    /// <summary>Localized label for the explicit workspace backup action.</summary>
    public string SaveWorkspaceSnapshotLabel => WorkspaceSnapshotCopy.For(Language).Save;

    /// <summary>Localized label for the detached restore command.</summary>
    public string RestoreWorkspaceSnapshotLabel => WorkspaceSnapshotRestoreCopy.For(Language).Restore;

    /// <summary>Localized, keyboard-reachable entry to the backup and restore actions.</summary>
    public string WorkspaceBackupRestoreLabel => WorkspaceSnapshotRestoreCopy.For(Language).BackupRestore;

    /// <summary>Name of the new child folder to create under the selected parent directory.</summary>
    public string RestoreWorkspaceFolderName
    {
        get => _restoreWorkspaceFolderName;
        set => this.RaiseAndSetIfChanged(ref _restoreWorkspaceFolderName, value);
    }

    /// <summary>Localized label for the new restore folder name input.</summary>
    public string RestoreWorkspaceFolderNameLabel => WorkspaceSnapshotRestoreCopy.For(Language).TargetName;

    /// <summary>Localized instruction clarifying that restore creates a folder without opening it.</summary>
    public string RestoreWorkspaceFolderNameHint => WorkspaceSnapshotRestoreCopy.For(Language).TargetNameHint;

    /// <summary>Localized, data-free status of the most recent explicit restore operation.</summary>
    public string RestoreWorkspaceStatus
    {
        get
        {
            if (_restoreMessage is not { } message) return string.Empty;
            var copy = WorkspaceSnapshotRestoreCopy.For(Language);
            return message switch
            {
                RestoreMessage.Restored => copy.Restored,
                RestoreMessage.Cancelled => copy.Cancelled,
                RestoreMessage.Rejected => copy.Rejected,
                RestoreMessage.TargetExists => copy.TargetExists,
                _ => copy.Failed
            };
        }
    }

    /// <summary>Localized, data-free status of the most recent explicit snapshot operation.</summary>
    public string SnapshotStatus
    {
        get
        {
            if (_snapshotMessage is not { } message) return string.Empty;
            var copy = WorkspaceSnapshotCopy.For(Language);
            return message switch
            {
                SnapshotMessage.Saved => copy.Saved,
                SnapshotMessage.Cancelled => copy.Cancelled,
                SnapshotMessage.DestinationExists => copy.DestinationExists,
                SnapshotMessage.DestinationNotAllowed => copy.DestinationNotAllowed,
                _ => copy.Failed
            };
        }
    }

    /// <summary>Whether a workspace owner is currently published.</summary>
    public bool IsWorkspaceOpen => _presentation.CaptureOwner().Session is not null;

    /// <summary>Localized, data-free status for workspace opening.</summary>
    public string Status => OperationError.HasValue ? Copy.ScanFailed : string.Empty;

    /// <summary>Safe failure category without exception text or private paths.</summary>
    public WorkspaceOperationError? OperationError
    {
        get => _operationError;
        private set
        {
            if (_operationError == value) return;
            this.RaiseAndSetIfChanged(ref _operationError, value);
            this.RaisePropertyChanged(nameof(HasOperationError));
            this.RaisePropertyChanged(nameof(Status));
        }
    }

    /// <summary>Whether the latest workspace-opening command produced a safe failure.</summary>
    public bool HasOperationError => OperationError.HasValue;

    private Task SaveWorkspaceSnapshotAsync(CancellationToken commandToken) =>
        _operations.RunAsync(SaveWorkspaceSnapshotCoreAsync, commandToken,
            (error, operation, token) => _uiDispatcher.Post(() =>
            {
                if (!_operations.CanApply(operation, token)) return;
                _snapshotMessage = SnapshotMessage.Failed;
                this.RaisePropertyChanged(nameof(SnapshotStatus));
            }),
            () =>
            {
                _snapshotMessage = null;
                this.RaisePropertyChanged(nameof(SnapshotStatus));
            });

    private async Task SaveWorkspaceSnapshotCoreAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        var owner = _presentation.CaptureOwner();
        if (owner.Session is null || !WorkspaceId.TryParse(owner.Session.Id, out var workspaceId)) return;
        var copy = WorkspaceSnapshotCopy.For(Language);
        string? destinationPath;
        try
        {
            destinationPath = await _operations.PickFolderAsync(
                async () => await PickWorkspaceSnapshotFile.Handle(new WorkspaceSnapshotPickerRequest(copy.PickerTitle, token)),
                token, operation.Lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (_operations.CanApply(operation, CancellationToken.None) &&
                _presentation.IsCurrent(owner.Session, owner.WorkspaceEpoch))
                await SetSnapshotStatusAsync(operation, CancellationToken.None, SnapshotMessage.Cancelled).ConfigureAwait(false);
            return;
        }
        if (!_operations.CanApply(operation, token) || !_presentation.IsCurrent(owner.Session, owner.WorkspaceEpoch)) return;
        if (destinationPath is null)
        {
            await SetSnapshotStatusAsync(operation, token, SnapshotMessage.Cancelled).ConfigureAwait(false);
            return;
        }

        var result = await _createWorkspaceSnapshot.ExecuteAsync(workspaceId,
            owner.Session.SnapshotStore, destinationPath, token).ConfigureAwait(false);
        if (result.Status == WorkspaceSnapshotStatus.Cancelled)
        {
            if (_operations.CanApply(operation, CancellationToken.None) &&
                _presentation.IsCurrent(owner.Session, owner.WorkspaceEpoch))
                await SetSnapshotStatusAsync(operation, CancellationToken.None, SnapshotMessage.Cancelled).ConfigureAwait(false);
            return;
        }
        if (!_operations.CanApply(operation, token) || !_presentation.IsCurrent(owner.Session, owner.WorkspaceEpoch)) return;
        var status = result.Status switch
        {
            WorkspaceSnapshotStatus.Created => SnapshotMessage.Saved,
            WorkspaceSnapshotStatus.DestinationExists => SnapshotMessage.DestinationExists,
            WorkspaceSnapshotStatus.DestinationNotAllowed => SnapshotMessage.DestinationNotAllowed,
            _ => SnapshotMessage.Failed
        };
        await SetSnapshotStatusAsync(operation, token, status).ConfigureAwait(false);
    }

    private async Task SetSnapshotStatusAsync(WorkspaceOperationSession? operation, CancellationToken token, SnapshotMessage? status)
    {
        await _uiDispatcher.InvokeAsync(() =>
        {
            if (operation is not null && !_operations.CanApply(operation, token)) return;
            _snapshotMessage = status;
            this.RaisePropertyChanged(nameof(SnapshotStatus));
        }).ConfigureAwait(false);
    }

    private enum SnapshotMessage { Saved, Cancelled, DestinationExists, DestinationNotAllowed, Failed }

    private Task RestoreWorkspaceSnapshotAsync(CancellationToken commandToken) =>
        _operations.RunAsync(RestoreWorkspaceSnapshotCoreAsync, commandToken,
            (error, operation, token) => _uiDispatcher.Post(() =>
            {
                if (!_operations.CanApply(operation, token)) return;
                _restoreMessage = RestoreMessage.Failed;
                this.RaisePropertyChanged(nameof(RestoreWorkspaceStatus));
            }),
            () =>
            {
                _restoreMessage = null;
                this.RaisePropertyChanged(nameof(RestoreWorkspaceStatus));
            });

    private async Task RestoreWorkspaceSnapshotCoreAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        if (!IsValidRestoreFolderName(RestoreWorkspaceFolderName)) return;
        var targetName = RestoreWorkspaceFolderName;
        var copy = WorkspaceSnapshotRestoreCopy.For(Language);
        try
        {
            var snapshotPath = await _operations.PickFolderAsync(
                async () => await PickWorkspaceRestoreSnapshotFile.Handle(
                    new WorkspaceRestorePickerRequest(copy.SnapshotPickerTitle, token)),
                token, operation.Lifetime.Token).ConfigureAwait(false);
            if (!_operations.CanApply(operation, token)) return;
            if (snapshotPath is null)
            {
                await SetRestoreStatusAsync(operation, token, RestoreMessage.Cancelled).ConfigureAwait(false);
                return;
            }

            var parentPath = await _operations.PickFolderAsync(
                async () => await PickWorkspaceRestoreTargetParent.Handle(
                    new WorkspaceRestorePickerRequest(copy.ParentPickerTitle, token)),
                token, operation.Lifetime.Token).ConfigureAwait(false);
            if (!_operations.CanApply(operation, token)) return;
            if (parentPath is null)
            {
                await SetRestoreStatusAsync(operation, token, RestoreMessage.Cancelled).ConfigureAwait(false);
                return;
            }

            var targetRoot = Path.Combine(parentPath, targetName);
            var result = await _restoreWorkspaceSnapshot.ExecuteAsync(_snapshotRestorer, snapshotPath, targetRoot, token)
                .ConfigureAwait(false);
            if (result.Status == WorkspaceRestoreStatus.Cancelled)
            {
                await SetRestoreStatusAsync(operation, CancellationToken.None, RestoreMessage.Cancelled).ConfigureAwait(false);
                return;
            }
            if (!_operations.CanApply(operation, token)) return;
            var status = result.Status switch
            {
                WorkspaceRestoreStatus.Restored => RestoreMessage.Restored,
                WorkspaceRestoreStatus.Rejected => RestoreMessage.Rejected,
                WorkspaceRestoreStatus.TargetExists => RestoreMessage.TargetExists,
                _ => RestoreMessage.Failed
            };
            await SetRestoreStatusAsync(operation, token, status).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await SetRestoreStatusAsync(operation, CancellationToken.None, RestoreMessage.Cancelled).ConfigureAwait(false);
        }
    }

    private async Task SetRestoreStatusAsync(WorkspaceOperationSession operation, CancellationToken token,
        RestoreMessage status)
    {
        await _uiDispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(operation, token)) return;
            _restoreMessage = status;
            this.RaisePropertyChanged(nameof(RestoreWorkspaceStatus));
        }).ConfigureAwait(false);
    }

    private static bool IsValidRestoreFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !string.Equals(name, name.Trim(), StringComparison.Ordinal) ||
            name is "." or ".." || Path.IsPathRooted(name) || name.Contains('/') || name.Contains('\\') ||
            name.Any(char.IsControl))
            return false;
        return !name.Any(Path.GetInvalidFileNameChars().Contains);
    }

    private enum RestoreMessage { Restored, Cancelled, Rejected, TargetExists, Failed }

    /// <summary>Opens one explicit root through the UI-independent preparation use case.</summary>
    public Task OpenWorkspaceAsync(string root, CancellationToken cancellationToken = default) =>
        OpenWorkspaceCoreAsync(root, cancellationToken, operationSession: null);

    private Task OpenWorkspaceFromPickerAsync(CancellationToken commandToken) => _operations.RunAsync(async (token, session) =>
    {
        if (!await _uiDispatcher.InvokeAsync(_canSwitchWorkspace)) return;
        var folder = await _operations.PickFolderAsync(
            async () => await PickFolder.Handle(new WorkspacePickerRequest(token)), token, session.Token);
        token.ThrowIfCancellationRequested();
        if (folder is not null) await OpenWorkspaceCoreAsync(folder, token, session);
    }, commandToken, (error, session, token) =>
    {
        if (!_operations.CanApply(session, token)) return;
        OperationError = Classify(error);
    }, () =>
    {
        OperationError = null;
    });

    private async Task OpenWorkspaceCoreAsync(string root, CancellationToken cancellationToken,
        WorkspaceOperationSession? operationSession)
    {
        if (!await _uiDispatcher.InvokeAsync(_canSwitchWorkspace).ConfigureAwait(false)) return;
        int openAttempt;
        lock (_openGate) openAttempt = ++_openAttempt;
        await using var preparation = await _openWorkspace.PrepareAsync(root, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrentOpenAttempt(openAttempt) || !_operations.CanApply(operationSession, cancellationToken)) return;

        IWorkspaceResources? superseded = null;
        IWorkspaceResources? transferred = null;
        var committed = false;
        IWorkspaceResources? adopted = null;
        try
        {
            await OnUiAsync(() =>
            {
                lock (_openGate)
                {
                    if (openAttempt != _openAttempt || !_operations.CanApply(operationSession, cancellationToken)) return;
                    if (!_canSwitchWorkspace())
                    {
                        return;
                    }
                    var resources = preparation.TransferResources();
                    transferred = resources;
                    var adoption = _presentation.AdoptWorkspace(resources.Session, resources,
                        preparation.ExcludedSourceIds, preparation.VisibleSources, preparation.Root);
                    superseded = adoption.PreviousResources;
                    committed = true;
                    adopted = resources;
                    transferred = null;
                }
                if (!committed) return;
                try
                {
                    try
                    {
                        _applyWorkspaceAdoption(new WorkspaceOpenPresentation(preparation.Root,
                            preparation.RevocationCleanupCandidates, preparation.RevocationCleanupStateUnknown));
                    }
                    finally { RecordRecentWorkspace(preparation.Root); }
                }
                finally
                {
                    try
                    {
                        this.RaisePropertyChanged(nameof(WorkspacePath));
                        this.RaisePropertyChanged(nameof(WorkspaceHeader));
                        this.RaisePropertyChanged(nameof(IsWorkspaceOpen));
                        OperationError = null;
                        _snapshotMessage = null;
                        this.RaisePropertyChanged(nameof(SnapshotStatus));
                    }
                    finally { adopted!.Activate(); }
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            if (committed)
            {
                if (superseded is not null) await superseded.DisposeAsync().ConfigureAwait(false);
            }
            else if (transferred is not null)
            {
                await transferred.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static WorkspaceOperationError Classify(Exception error) =>
        error is WorkspaceOpenRejectedException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException
            ? WorkspaceOperationError.Expected
            : WorkspaceOperationError.Unexpected;

    private Task OpenRecentWorkspaceAsync(CancellationToken commandToken)
    {
        var selected = SelectedRecentWorkspace;
        if (selected is null) return Task.CompletedTask;
        return _operations.RunAsync(async (token, session) =>
        {
            await OpenWorkspaceCoreAsync(selected.Root, token, session);
        }, commandToken, (error, session, token) =>
        {
            if (!_operations.CanApply(session, token)) return;
            OperationError = Classify(error);
        }, () => OperationError = null);
    }

    private void RecordRecentWorkspace(string root)
    {
        var canonicalRoot = Path.GetFullPath(root);
        var roots = _recentWorkspaceItems.Select(item => item.Root)
            .Where(existing => !string.Equals(existing, canonicalRoot, StringComparison.Ordinal))
            .Prepend(canonicalRoot)
            .Take(RecentWorkspaceLimit)
            .ToArray();
        var displayNames = roots.Select(path => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)))
            .Select(name => string.IsNullOrEmpty(name) ? Copy.EmptyTitle : name)
            .ToArray();
        _recentWorkspaceItems.Clear();
        for (var index = 0; index < roots.Length; index++)
        {
            // The position makes every option distinguishable, including real
            // folder names that resemble generated labels. Keep it first so
            // ellipsis cannot hide the only distinguishing part.
            _recentWorkspaceItems.Add(new RecentWorkspaceEntry(roots[index], $"{index + 1} · {displayNames[index]}"));
        }

        if (_selectedRecentWorkspace is not null)
            SelectedRecentWorkspace = _recentWorkspaceItems.FirstOrDefault(item =>
                string.Equals(item.Root, _selectedRecentWorkspace.Root, StringComparison.Ordinal));
    }

    private bool IsCurrentOpenAttempt(int attempt)
    {
        lock (_openGate) return attempt == _openAttempt;
    }

    private Task OnUiAsync(Action action) => _uiDispatcher.CheckAccess()
        ? RunInline(action)
        : _uiDispatcher.InvokeAsync(action);

    private static Task RunInline(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}

/// <summary>Safe display name and local root retained only for explicit opening during this application session.</summary>
public sealed record RecentWorkspaceEntry(string Root, string DisplayName);

/// <summary>Request passed from the workspace command to the window-owned native picker.</summary>
public sealed record WorkspacePickerRequest(CancellationToken CancellationToken);

/// <summary>UI-only state needed by the source/document transition module after workspace ownership commits.</summary>
internal sealed record WorkspaceOpenPresentation(string Root,
    IReadOnlyList<SourceGrant> RevocationCleanupCandidates,
    bool RevocationCleanupStateUnknown);
