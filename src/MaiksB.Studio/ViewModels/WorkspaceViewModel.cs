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
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Action<WorkspaceOpenPresentation> _applyWorkspaceAdoption;
    private readonly object _openGate = new();
    private readonly ObservableCollection<RecentWorkspaceEntry> _recentWorkspaceItems = [];
    private readonly ReadOnlyObservableCollection<RecentWorkspaceEntry> _recentWorkspaces;
    private int _openAttempt;
    private WorkspaceOperationError? _operationError;
    private RecentWorkspaceEntry? _selectedRecentWorkspace;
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
    internal WorkspaceViewModel(OpenWorkspace openWorkspace, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, IUiDispatcher uiDispatcher,
        Action<WorkspaceOpenPresentation> applyWorkspaceAdoption)
    {
        _openWorkspace = openWorkspace ?? throw new ArgumentNullException(nameof(openWorkspace));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _applyWorkspaceAdoption = applyWorkspaceAdoption ?? throw new ArgumentNullException(nameof(applyWorkspaceAdoption));
        _recentWorkspaces = new ReadOnlyObservableCollection<RecentWorkspaceEntry>(_recentWorkspaceItems);
        _recentWorkspaceItems.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(HasRecentWorkspaces));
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

    /// <summary>Explicitly opens the selected session-local recent workspace.</summary>
    public ReactiveCommand<Unit, Unit> OpenRecentWorkspaceCommand { get; }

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
        var duplicateNames = displayNames.GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _recentWorkspaceItems.Clear();
        for (var index = 0; index < roots.Length; index++)
        {
            var displayName = displayNames[index];
            if (duplicateNames.Contains(displayName))
            {
                var parentName = Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(roots[index])));
                if (!string.IsNullOrEmpty(parentName)) displayName = $"{displayName} — {parentName}";
            }
            _recentWorkspaceItems.Add(new RecentWorkspaceEntry(roots[index], displayName));
        }

        // Parent labels can themselves collide (for example, two roots ending in
        // different /a/team/project and /b/team/project paths). Add a local
        // ordinal only to remaining presentation collisions; never expose roots.
        var duplicateLabels = _recentWorkspaceItems
            .GroupBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.Select((item, ordinal) => (item.Root, Label: $"{item.DisplayName} ({ordinal + 1})")))
            .ToDictionary(item => item.Root, item => item.Label, StringComparer.Ordinal);
        if (duplicateLabels.Count > 0)
        {
            for (var index = 0; index < _recentWorkspaceItems.Count; index++)
            {
                var item = _recentWorkspaceItems[index];
                if (duplicateLabels.TryGetValue(item.Root, out var displayName))
                    _recentWorkspaceItems[index] = new RecentWorkspaceEntry(item.Root, displayName);
            }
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
