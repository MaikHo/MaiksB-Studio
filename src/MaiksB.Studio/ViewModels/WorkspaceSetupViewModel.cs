using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Small presentation workflow over the existing workspace and source commands.</summary>
public sealed class WorkspaceSetupViewModel : ReactiveObject
{
    private readonly WorkspaceViewModel _workspace;
    private readonly Func<bool> _closeTransientPanels;
    private bool _isOpen;
    private bool _isSourceStep;

    internal WorkspaceSetupViewModel(WorkspaceViewModel workspace, Func<bool> closeTransientPanels,
        IObservable<bool>? canOpen = null)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _closeTransientPanels = closeTransientPanels ?? throw new ArgumentNullException(nameof(closeTransientPanels));
        OpenWorkspaceCommand = ReactiveCommand.CreateFromTask(OpenWorkspaceAsync,
            _workspace.Operations.WhenAnyValue(operations => operations.IsBusy)
                .CombineLatest(this.WhenAnyValue(vm => vm.IsOpen, vm => vm.IsSourceStep),
                    (busy, state) => !busy && state.Item1 && !state.Item2));
        FinishCommand = ReactiveCommand.Create(Close,
            _workspace.Operations.WhenAnyValue(operations => operations.IsBusy).Select(busy => !busy));
        OpenCommand = ReactiveCommand.Create(Open,
            _workspace.Operations.WhenAnyValue(operations => operations.IsBusy)
                .CombineLatest(canOpen ?? Observable.Return(true), (busy, panelsCanClose) => !busy && panelsCanClose));
        this.WhenAnyValue(vm => vm.IsSourceStep)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(IsWorkspaceStep)));
        this.WhenAnyValue(vm => vm.IsOpen)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(IsClosed)));
    }

    /// <summary>Whether the setup overlay is visible.</summary>
    public bool IsOpen { get => _isOpen; private set => this.RaiseAndSetIfChanged(ref _isOpen, value); }
    /// <summary>Whether the underlying shell controls are active.</summary>
    public bool IsClosed => !IsOpen;
    /// <summary>Whether the optional source step is active.</summary>
    public bool IsSourceStep { get => _isSourceStep; private set => this.RaiseAndSetIfChanged(ref _isSourceStep, value); }
    /// <summary>Whether the initial workspace selection step is active.</summary>
    public bool IsWorkspaceStep => !IsSourceStep;
    /// <summary>Starts setup without opening a workspace or changing grants.</summary>
    public ReactiveCommand<Unit, Unit> OpenCommand { get; }
    /// <summary>Runs the existing explicit workspace picker/open command.</summary>
    public ReactiveCommand<Unit, Unit> OpenWorkspaceCommand { get; }
    /// <summary>Closes the wizard while retaining any already completed operation.</summary>
    public ReactiveCommand<Unit, Unit> FinishCommand { get; }

    private async Task OpenWorkspaceAsync()
    {
        var epoch = _workspace.Presentation.CurrentWorkspaceEpoch;
        await _workspace.OpenWorkspaceCommand.Execute().ToTask();
        if (_workspace.Presentation.CurrentWorkspaceEpoch != epoch && _workspace.IsWorkspaceOpen)
            IsSourceStep = true;
    }

    private void Open()
    {
        if (_workspace.Operations.IsBusy || IsOpen || !_closeTransientPanels()) return;
        IsSourceStep = false;
        IsOpen = true;
    }

    private void Close() => IsOpen = false;
}
