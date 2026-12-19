using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Manages paths through one explicitly captured workspace and its matching capability.</summary>
public sealed class LearningPathsViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly WorkspaceId _workspaceId;
    private readonly IWorkspaceLearningPathStore _store;
    private readonly LearningPathOperations _operations;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private IUiDispatcher? _uiDispatcher;
    private UiLanguage _language;
    private WorkspaceLearningPath? _selectedPath;
    private string _name = string.Empty;
    private LearningPathsPresentationState _status = LearningPathsPresentationState.Loading;
    private bool _isActive;
    private bool _isBusy;
    private int _activation;

    /// <summary>Creates a panel bound to the supplied workspace identity and workspace-bound store.</summary>
    public LearningPathsViewModel(WorkspaceId workspaceId, IWorkspaceLearningPathStore store,
        UiLanguage language = UiLanguage.Deutsch, LearningPathOperations? operations = null)
    {
        if (string.IsNullOrWhiteSpace(workspaceId.Value)) throw new ArgumentException("A workspace identity is required.", nameof(workspaceId));
        _workspaceId = workspaceId;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _operations = operations ?? new LearningPathOperations();
        _language = language;
        RefreshCommand = ReactiveCommand.CreateFromTask(RunRefreshAsync, this.WhenAnyValue(owner => owner.CanRefresh));
        CreateCommand = ReactiveCommand.CreateFromTask(RunCreateAsync, this.WhenAnyValue(owner => owner.CanCreate));
        RenameCommand = ReactiveCommand.CreateFromTask(RunRenameAsync, this.WhenAnyValue(owner => owner.CanRename));

        this.WhenActivated(disposables =>
        {
            _isActive = true;
            this.RaisePropertyChanged(nameof(IsActive));
            this.RaisePropertyChanged(nameof(CanCreate));
            this.RaisePropertyChanged(nameof(CanRename));
            var activation = Interlocked.Increment(ref _activation);
            SetStatus(LearningPathsPresentationState.Loading);
            var lifetime = new CancellationTokenSource();
            Disposable.Create(() =>
            {
                _isActive = false;
                Interlocked.Increment(ref _activation);
                lifetime.Cancel();
                lifetime.Dispose();
                this.RaisePropertyChanged(nameof(IsActive));
                this.RaisePropertyChanged(nameof(CanCreate));
                this.RaisePropertyChanged(nameof(CanRename));
            }).DisposeWith(disposables);

            // Each invocation is linked to this activation; deactivation cancels work and the generation guard
            // prevents adapters that complete despite cancellation from publishing stale UI state.
            // Command exceptions are handled at their call sites so a later activation cannot misattribute them.
            ActiveToken = lifetime.Token;
            if (IsBusy)
            {
                this.WhenAnyValue(owner => owner.IsBusy)
                    .Where(isBusy => !isBusy)
                    .Take(1)
                    .Subscribe(_ => RefreshCommand.Execute(Unit.Default).Subscribe())
                    .DisposeWith(disposables);
            }
            else
            {
                RefreshCommand.Execute(Unit.Default).Subscribe().DisposeWith(disposables);
            }
        });
    }

    private CancellationToken ActiveToken { get; set; }
    /// <summary>ReactiveUI activation boundary owned by the view.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>Paths read from the captured workspace.</summary>
    public ObservableCollection<WorkspaceLearningPath> Paths { get; } = [];
    /// <summary>Reloads the bound workspace path list.</summary>
    public ReactiveCommand<Unit, LearningPathListResult> RefreshCommand { get; }
    /// <summary>Creates a path using the current name field.</summary>
    public ReactiveCommand<Unit, LearningPathWriteResult> CreateCommand { get; }
    /// <summary>Renames the selected path using the current name field.</summary>
    public ReactiveCommand<Unit, LearningPathWriteResult> RenameCommand { get; }
    /// <summary>Localized labels and messages for the panel.</summary>
    public LearningPathsCopy Copy => LearningPathsCopy.For(_language);
    /// <summary>Whether the panel's activation is alive.</summary>
    public bool IsActive => _isActive;
    /// <summary>Whether a workspace operation is in progress across all panel commands.</summary>
    public bool IsBusy => _isBusy;
    /// <summary>Whether the bound store's workspace matches the explicit identity.</summary>
    public bool CanEdit => string.Equals(_workspaceId.Value, _store.WorkspaceId, StringComparison.Ordinal);
    /// <summary>Whether the active panel can start a workspace operation.</summary>
    public bool CanRefresh => IsActive && !IsBusy;
    /// <summary>Whether the current panel and name allow creating a path.</summary>
    public bool CanCreate => CanRefresh && CanEdit && IsValidName(Name);
    /// <summary>Whether a selected path can be renamed to the current valid name.</summary>
    public bool CanRename => CanCreate && SelectedPath is not null;

    /// <summary>Attaches the view-owned dispatcher before this panel is activated.</summary>
    internal void AttachDispatcher(IUiDispatcher dispatcher) =>
        _uiDispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    /// <summary>Selected path; selecting it also loads its name into the editor.</summary>
    public WorkspaceLearningPath? SelectedPath
    {
        get => _selectedPath;
        set
        {
            if (ReferenceEquals(_selectedPath, value)) return;
            this.RaiseAndSetIfChanged(ref _selectedPath, value);
            if (value is not null) Name = value.Name;
            this.RaisePropertyChanged(nameof(CanRename));
        }
    }

    /// <summary>Current name editor value.</summary>
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            this.RaiseAndSetIfChanged(ref _name, value ?? string.Empty);
            this.RaisePropertyChanged(nameof(CanCreate));
            this.RaisePropertyChanged(nameof(CanRename));
        }
    }

    /// <summary>Localized result or validation state.</summary>
    public string Status
    {
        get => _status switch
        {
            LearningPathsPresentationState.Loading => Copy.Loading,
            LearningPathsPresentationState.Empty => Copy.Empty,
            LearningPathsPresentationState.Ready => Copy.Ready,
            LearningPathsPresentationState.Created => Copy.Created,
            LearningPathsPresentationState.Renamed => Copy.Renamed,
            LearningPathsPresentationState.InvalidName => Copy.InvalidName,
            LearningPathsPresentationState.WorkspaceMismatch => Copy.WorkspaceMismatch,
            LearningPathsPresentationState.Unavailable => Copy.Unavailable,
            _ => Copy.UnexpectedFailure
        };
    }

    /// <summary>Sets the panel language while preserving its captured workspace.</summary>
    public UiLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            this.RaiseAndSetIfChanged(ref _language, value);
            this.RaisePropertyChanged(nameof(Copy));
            this.RaisePropertyChanged(nameof(Status));
        }
    }

    private async Task<LearningPathListResult> RunRefreshAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        try
        {
            return await RunExclusiveAsync(async cancellationToken =>
            {
                var result = await _operations.ListAsync(_workspaceId, _store, cancellationToken).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (IsCurrent(generation)) ApplyList(result, generation);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new LearningPathListResult(LearningPathOperationStatus.NotFound, []);
        }
        catch (Exception)
        {
            await ReportUnexpectedFailureAsync(generation).ConfigureAwait(false);
            return new LearningPathListResult(LearningPathOperationStatus.NotFound, []);
        }
    }

    private async Task<LearningPathWriteResult> RunCreateAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        var name = Name;
        try
        {
            return await RunExclusiveAsync(async cancellationToken =>
            {
                LearningPathWriteResult result;
                try { result = await _operations.CreateAsync(_workspaceId, _store, name, cancellationToken).ConfigureAwait(false); }
                catch (ArgumentException) { result = new LearningPathWriteResult(LearningPathOperationStatus.InvalidName, null); }
                await DispatchToUiAsync(() =>
                {
                    if (IsCurrent(generation)) ApplyWrite(result, generation, created: true);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
        catch (Exception)
        {
            await ReportUnexpectedFailureAsync(generation).ConfigureAwait(false);
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
    }

    private async Task<LearningPathWriteResult> RunRenameAsync(CancellationToken commandToken)
    {
        var selected = SelectedPath;
        if (selected is null) return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        var generation = Volatile.Read(ref _activation);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        var name = Name;
        try
        {
            return await RunExclusiveAsync(async cancellationToken =>
            {
                var result = await _operations.RenameAsync(_workspaceId, _store, selected.Id, name, cancellationToken).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (IsCurrent(generation)) ApplyWrite(result, generation, created: false);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
        catch (Exception)
        {
            await ReportUnexpectedFailureAsync(generation).ConfigureAwait(false);
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
    }

    private async Task ReportUnexpectedFailureAsync(int generation)
    {
        try
        {
            await DispatchToUiAsync(() =>
            {
                if (IsCurrent(generation)) SetStatus(LearningPathsPresentationState.UnexpectedFailure);
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Do not re-emit a UI-dispatch failure through ReactiveCommand's untagged exception stream.
        }
    }

    private async Task<T> RunExclusiveAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DispatchToUiAsync(() => SetBusy(true)).ConfigureAwait(false);
            return await operation(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try { await DispatchToUiAsync(() => SetBusy(false)).ConfigureAwait(false); }
            finally { _operationGate.Release(); }
        }
    }

    private Task DispatchToUiAsync(Action action) => (_uiDispatcher ??
        throw new InvalidOperationException("The learning-path view must attach its UI dispatcher before activation."))
        .InvokeAsync(action);

    private void ApplyList(LearningPathListResult result, int generation)
    {
        if (!IsCurrent(generation)) return;
        if (!CanEdit || result.Status == LearningPathOperationStatus.WorkspaceMismatch)
        {
            Paths.Clear(); SelectedPath = null; SetStatus(LearningPathsPresentationState.WorkspaceMismatch); return;
        }
        var selectedId = SelectedPath?.Id;
        Paths.Clear();
        foreach (var path in result.Paths) Paths.Add(path);
        SelectedPath = Paths.FirstOrDefault(path => path.Id == selectedId);
        SetStatus(Paths.Count == 0 ? LearningPathsPresentationState.Empty : LearningPathsPresentationState.Ready);
    }

    private void ApplyWrite(LearningPathWriteResult result, int generation, bool created)
    {
        if (!IsCurrent(generation)) return;
        SetStatus(result.Status switch
        {
            LearningPathOperationStatus.Completed => created ? LearningPathsPresentationState.Created : LearningPathsPresentationState.Renamed,
            LearningPathOperationStatus.InvalidName => LearningPathsPresentationState.InvalidName,
            LearningPathOperationStatus.WorkspaceMismatch => LearningPathsPresentationState.WorkspaceMismatch,
            _ => LearningPathsPresentationState.Unavailable
        });
        if (result.Status == LearningPathOperationStatus.Completed && result.Path is not null)
        {
            var index = -1;
            for (var itemIndex = 0; itemIndex < Paths.Count; itemIndex++)
            {
                if (Paths[itemIndex].Id != result.Path.Id) continue;
                index = itemIndex;
                break;
            }
            if (created && index < 0) Paths.Add(result.Path);
            else if (!created && index >= 0) Paths[index] = result.Path;
            SelectedPath = result.Path;
            Name = result.Path.Name;
        }
    }

    private bool IsCurrent(int generation) => IsActive && generation == Volatile.Read(ref _activation);
    private void SetStatus(LearningPathsPresentationState state)
    {
        if (_status == state) return;
        _status = state;
        this.RaisePropertyChanged(nameof(Status));
    }

    private void SetBusy(bool isBusy)
    {
        if (_isBusy == isBusy) return;
        _isBusy = isBusy;
        this.RaisePropertyChanged(nameof(IsBusy));
        this.RaisePropertyChanged(nameof(CanRefresh));
        this.RaisePropertyChanged(nameof(CanCreate));
        this.RaisePropertyChanged(nameof(CanRename));
    }

    private static bool IsValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= WorkspaceLearningPath.MaximumNameLength;
}

internal enum LearningPathsPresentationState
{
    Loading,
    Empty,
    Ready,
    Created,
    Renamed,
    InvalidName,
    WorkspaceMismatch,
    Unavailable,
    UnexpectedFailure
}
