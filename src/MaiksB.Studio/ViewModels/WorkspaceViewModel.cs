using MaiksB.Studio.Localization;
using MaiksB.Studio.Core.Sources;
using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns the selected workspace presentation and transfers its prepared resources to the window owner.</summary>
public sealed class WorkspaceViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly OpenWorkspace _openWorkspace;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Action<WorkspaceOpenPresentation> _applyWorkspaceAdoption;
    private readonly object _openGate = new();
    private int _openAttempt;
    private WorkspaceOperationError? _operationError;

    /// <summary>Safe presentation category for the most recent workspace-opening failure.</summary>
    public enum WorkspaceOperationError
    {
        /// <summary>An expected path, identity, or persistence rejection.</summary>
        Expected,
        /// <summary>An unexpected runtime or adapter failure.</summary>
        Unexpected
    }

    /// <summary>Creates the workspace presentation with the shared window owner and the existing transition collaborator.</summary>
    internal WorkspaceViewModel(OpenWorkspace openWorkspace, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, IUiDispatcher uiDispatcher,
        Action<WorkspaceOpenPresentation> applyWorkspaceAdoption)
    {
        _openWorkspace = openWorkspace ?? throw new ArgumentNullException(nameof(openWorkspace));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _applyWorkspaceAdoption = applyWorkspaceAdoption ?? throw new ArgumentNullException(nameof(applyWorkspaceAdoption));
        ToggleLanguage = ReactiveCommand.Create(() =>
        {
            _presentation.Language = _presentation.Language == UiLanguage.Deutsch ? UiLanguage.English : UiLanguage.Deutsch;
        });
        OpenWorkspaceCommand = ReactiveCommand.CreateFromTask(OpenWorkspaceFromPickerAsync,
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy));

        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ =>
                {
                    this.RaisePropertyChanged(nameof(Copy));
                    this.RaisePropertyChanged(nameof(WorkspaceHeader));
                    this.RaisePropertyChanged(nameof(OpenWorkspaceLabel));
                    this.RaisePropertyChanged(nameof(Status));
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

    /// <summary>The window owner for the current session, resources, and local scope projections.</summary>
    internal WorkspacePresentationContext Presentation => _presentation;

    /// <summary>Interaction handled by the window's native folder-picker adapter.</summary>
    public Interaction<WorkspacePickerRequest, FolderPickerOperation> PickFolder { get; } = new();

    /// <summary>Opens a folder explicitly selected by the user.</summary>
    public ReactiveCommand<Unit, Unit> OpenWorkspaceCommand { get; }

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

    /// <summary>Opens one explicit root through the UI-independent preparation use case.</summary>
    public Task OpenWorkspaceAsync(string root, CancellationToken cancellationToken = default) =>
        OpenWorkspaceCoreAsync(root, cancellationToken, operationSession: null);

    private Task OpenWorkspaceFromPickerAsync(CancellationToken commandToken) => _operations.RunAsync(async (token, session) =>
    {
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
                    _applyWorkspaceAdoption(new WorkspaceOpenPresentation(preparation.Root,
                        preparation.RevocationCleanupCandidates, preparation.RevocationCleanupStateUnknown));
                }
                finally
                {
                    try
                    {
                        this.RaisePropertyChanged(nameof(WorkspacePath));
                        this.RaisePropertyChanged(nameof(WorkspaceHeader));
                        this.RaisePropertyChanged(nameof(IsWorkspaceOpen));
                        OperationError = null;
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

/// <summary>Request passed from the workspace command to the window-owned native picker.</summary>
public sealed record WorkspacePickerRequest(CancellationToken CancellationToken);

/// <summary>UI-only state needed by the source/document transition module after workspace ownership commits.</summary>
internal sealed record WorkspaceOpenPresentation(string Root,
    IReadOnlyList<SourceGrant> RevocationCleanupCandidates,
    bool RevocationCleanupStateUnknown);
