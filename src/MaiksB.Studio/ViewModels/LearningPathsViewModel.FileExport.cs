using System.Reactive;
using System.Reactive.Linq;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LearningPathsViewModel
{
    private readonly IWorkspaceLearningPathFileExportStore? _fileExportStore;
    private CancellationTokenSource? _exportCancellation;
    private LearningPathFileExportStatus? _fileExportStatus;
    private int _exportSelection;

    /// <summary>Localized labels for the explicit saved-path export.</summary>
    public LearningPathExportCopy ExportCopy => LearningPathExportCopy.For(Language);
    /// <summary>Starts a complete, explicitly selected local JSON export.</summary>
    public ReactiveCommand<Unit, Unit> ExportLearningPathCommand { get; private set; } = null!;
    /// <summary>Invokes only the owning window's explicit JSON save picker.</summary>
    public Interaction<LearningPathFilePickerRequest, FolderPickerOperation> PickLearningPathFile { get; } = new();
    /// <summary>Only a saved current path and matching workspace-bound capability enable publication.</summary>
    public bool CanExportLearningPath => CanRefresh && CanEdit && _exportCancellation is null &&
        _fileExportStore?.WorkspaceId == _workspaceId.Value && WindowOperations is { IsActive: true, IsBusy: false } &&
        SelectedPath is { } path && Paths.Any(row => ReferenceEquals(row, path));
    /// <summary>Localized publication outcome; no path or adapter error is exposed.</summary>
    public string LearningPathFileExportStatusText => _fileExportStatus switch
    {
        LearningPathFileExportStatus.Exported => ExportCopy.Exported,
        LearningPathFileExportStatus.Cancelled => ExportCopy.Cancelled,
        LearningPathFileExportStatus.Conflict => ExportCopy.Conflict,
        LearningPathFileExportStatus.DestinationExists => ExportCopy.Exists,
        LearningPathFileExportStatus.DestinationNotAllowed => ExportCopy.Forbidden,
        null => string.Empty,
        _ => ExportCopy.Failed
    };

    private void InitializeFileExportCommand() => ExportLearningPathCommand = ReactiveCommand.CreateFromTask(
        ExportLearningPathAsync, this.WhenAnyValue(vm => vm.CanExportLearningPath));

    private void RaiseExportProperties()
    {
        this.RaisePropertyChanged(nameof(CanExportLearningPath));
        this.RaisePropertyChanged(nameof(LearningPathFileExportStatusText));
    }

    private void InvalidateFileExport()
    {
        Interlocked.Increment(ref _exportSelection);
        _exportCancellation?.Cancel();
        _fileExportStatus = null;
        RaiseExportProperties();
    }

    private async Task ExportLearningPathAsync(CancellationToken commandToken)
    {
        if (!CanExportLearningPath || SelectedPath is not { } selected || _fileExportStore is not { } store ||
            WindowOperations is not { } operations || _uiDispatcher is not { } dispatcher) return;
        var generation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _exportSelection);
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        _exportCancellation = owner;
        _fileExportStatus = null;
        RaiseExportProperties();
        bool Current() => IsCurrent(generation) && selection == Volatile.Read(ref _exportSelection) &&
            ReferenceEquals(SelectedPath, selected) && Paths.Any(row => ReferenceEquals(row, selected)) &&
            store.WorkspaceId == _workspaceId.Value;
        var result = LearningPathFileExportStatus.Failed;
        try
        {
            await operations.RunAsync(async (token, session) =>
            {
                try
                {
                    result = await RunExclusiveAsync(async ct =>
                    {
                        if (!await dispatcher.InvokeAsync(() => Current() && operations.CanApply(session, ct)))
                            return LearningPathFileExportStatus.Cancelled;
                        var prepared = await WorkspaceLearningPathExport.PrepareAsync(_workspaceId, store, selected.Id, ct);
                        if (prepared.Status != LearningPathExportStatus.Ready)
                            return prepared.Status == LearningPathExportStatus.Cancelled
                                ? LearningPathFileExportStatus.Cancelled : LearningPathFileExportStatus.Failed;
                        if (!await dispatcher.InvokeAsync(() => Current() && operations.CanApply(session, ct)))
                            return LearningPathFileExportStatus.Cancelled;
                        var target = await operations.PickFolderAsync(async () => await PickLearningPathFile.Handle(
                            new LearningPathFilePickerRequest(ExportCopy.PickerTitle, ct)), ct, session.Token);
                        if (target is null || !await dispatcher.InvokeAsync(() => Current() && operations.CanApply(session, ct)))
                            return LearningPathFileExportStatus.Cancelled;
                        return await WorkspaceLearningPathFileExport.ExecuteAsync(_workspaceId, store, selected.Id, prepared, target, ct);
                    }, token, generation);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    result = LearningPathFileExportStatus.Cancelled;
                }
            }, owner.Token, (_, _, _) => result = LearningPathFileExportStatus.Failed);
            if (owner.IsCancellationRequested && result != LearningPathFileExportStatus.Exported)
                result = LearningPathFileExportStatus.Cancelled;
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested) { result = LearningPathFileExportStatus.Cancelled; }
        catch (Exception) { result = LearningPathFileExportStatus.Failed; }
        finally
        {
            await dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(_exportCancellation, owner)) return;
                _exportCancellation = null;
                if (Current()) _fileExportStatus = result;
                RaiseExportProperties();
            });
        }
    }
}

/// <summary>Explicit localized JSON save-dialog invocation and cancellation lifetime.</summary>
public sealed record LearningPathFilePickerRequest(string Title, CancellationToken CancellationToken);
