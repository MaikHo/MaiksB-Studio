using System.Reactive;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LearningPathsViewModel
{
    private readonly IWorkspaceLearningSourceReferenceStore? _referenceStore;
    private readonly LearningSourceReferenceOperations _referenceOperations = new();
    private LearningSourceOwner? _referenceTarget;
    private WorkspaceLearningSourceReferences? _referenceBaseline;
    private string _referenceText = string.Empty;
    private ReferenceState _referenceState;
    private int _referenceEpoch;
    private int _referenceInFlight;
    private int _referenceDraftEpoch;

    /// <summary>Localized reference editor labels.</summary>
    public LearningSourceReferencesCopy ReferenceCopy => LearningSourceReferencesCopy.For(Language);
    /// <summary>Loads the selected path's citations.</summary>
    public ReactiveCommand<Unit, Unit> LoadPathReferencesCommand { get; private set; } = null!;
    /// <summary>Loads the selected lesson's citations.</summary>
    public ReactiveCommand<Unit, Unit> LoadLessonReferencesCommand { get; private set; } = null!;
    /// <summary>Loads the selected exercise's citations.</summary>
    public ReactiveCommand<Unit, Unit> LoadExerciseReferencesCommand { get; private set; } = null!;
    /// <summary>Loads the selected flashcard's citations.</summary>
    public ReactiveCommand<Unit, Unit> LoadFlashcardReferencesCommand { get; private set; } = null!;
    /// <summary>Explicitly saves the loaded item's edited references.</summary>
    public ReactiveCommand<Unit, Unit> SaveReferencesCommand { get; private set; } = null!;

    private bool CanUseReferences => CanEdit && _referenceStore is not null &&
        _referenceStore.WorkspaceId == _workspaceId.Value;
    /// <summary>Whether the current path is eligible for loading.</summary>
    public bool CanLoadPathReferences => CanLoadReferences(LearningSourceOwnerKind.Path);
    /// <summary>Whether the current lesson is eligible for loading.</summary>
    public bool CanLoadLessonReferences => CanLoadReferences(LearningSourceOwnerKind.Lesson);
    /// <summary>Whether the current exercise is eligible for loading.</summary>
    public bool CanLoadExerciseReferences => CanLoadReferences(LearningSourceOwnerKind.Exercise);
    /// <summary>Whether the current flashcard is eligible for loading.</summary>
    public bool CanLoadFlashcardReferences => CanLoadReferences(LearningSourceOwnerKind.Flashcard);
    private bool CanLoadReferences(LearningSourceOwnerKind kind) => CanRefresh && ReferenceSelection(kind) is not null;

    /// <summary>Text draft, one reference per line. Editing never opens a link.</summary>
    public string ReferenceText
    {
        get => _referenceText;
        set
        {
            this.RaiseAndSetIfChanged(ref _referenceText, value ?? string.Empty);
            Interlocked.Increment(ref _referenceDraftEpoch);
            RaiseReferenceProperties();
        }
    }

    /// <summary>Current editor target label; no source content or URL is dereferenced.</summary>
    public string ReferenceTargetLabel => _referenceTarget?.Kind switch
    {
        LearningSourceOwnerKind.Path => SelectedPath?.Name ?? string.Empty,
        LearningSourceOwnerKind.Lesson => SelectedLesson?.Title ?? string.Empty,
        LearningSourceOwnerKind.Exercise => SelectedExercise?.Prompt ?? string.Empty,
        LearningSourceOwnerKind.Flashcard => SelectedFlashcard?.Front ?? string.Empty,
        _ => string.Empty
    };

    /// <summary>Only a loaded and still selected item may be edited.</summary>
    public bool CanEditReferences => CanRefresh && _referenceBaseline is not null && _referenceTarget is { } target &&
        ReferenceSelection(target.Kind) == target && _referenceState != ReferenceState.Conflict;

    /// <summary>Only a valid literal draft may be saved.</summary>
    public bool CanSaveReferences => CanEditReferences &&
        WorkspaceLearningSourceReferences.TryCreate(_workspaceId.Value, _referenceTarget, ReferenceLines(), out _);

    /// <summary>Validates draft input independently of the read/write result.</summary>
    public string ReferenceValidation => CanEditReferences && !CanSaveReferences ? ReferenceCopy.Invalid : string.Empty;
    /// <summary>Localized status of the reference editor.</summary>
    public string ReferenceStatus => !CanUseReferences ? ReferenceCopy.Unavailable : _referenceState switch
    {
        ReferenceState.Ready => ReferenceCopy.Ready,
        ReferenceState.Saved => ReferenceCopy.Saved,
        ReferenceState.Conflict => ReferenceCopy.Conflict,
        ReferenceState.Invalid => ReferenceCopy.Invalid,
        ReferenceState.Failed => ReferenceCopy.Failed,
        ReferenceState.Cancelled => ReferenceCopy.Cancelled,
        _ => ReferenceCopy.NoSelection
    };

    private string[] ReferenceLines() => ReferenceText.Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries);

    private LearningSourceOwner? ReferenceSelection(LearningSourceOwnerKind kind)
    {
        if (!IsActive || !CanUseReferences || SelectedPath is not { } path ||
            !Paths.Any(row => ReferenceEquals(row, path))) return null;
        if (kind == LearningSourceOwnerKind.Path)
            return LearningSourceOwner.TryCreate(kind, path.Id, null, path.Id, out var owner) ? owner : null;
        if (SelectedLesson is not { } lesson || lesson.PathId != path.Id ||
            !Lessons.Any(row => ReferenceEquals(row, lesson))) return null;
        var item = kind switch
        {
            LearningSourceOwnerKind.Lesson => lesson.Id,
            LearningSourceOwnerKind.Exercise when SelectedExercise is { } exercise && exercise.LessonId == lesson.Id
                && Exercises.Any(row => ReferenceEquals(row, exercise)) => exercise.Id,
            LearningSourceOwnerKind.Flashcard when SelectedFlashcard is { } card && card.LessonId == lesson.Id
                && Flashcards.Any(row => ReferenceEquals(row, card)) => card.Id,
            _ => null
        };
        return LearningSourceOwner.TryCreate(kind, path.Id, lesson.Id, item, out var selected) ? selected : null;
    }

    private void InitializeReferenceCommands()
    {
        LoadPathReferencesCommand = ReactiveCommand.CreateFromTask(token => LoadReferencesAsync(LearningSourceOwnerKind.Path, token),
            this.WhenAnyValue(vm => vm.CanLoadPathReferences));
        LoadLessonReferencesCommand = ReactiveCommand.CreateFromTask(token => LoadReferencesAsync(LearningSourceOwnerKind.Lesson, token),
            this.WhenAnyValue(vm => vm.CanLoadLessonReferences));
        LoadExerciseReferencesCommand = ReactiveCommand.CreateFromTask(token => LoadReferencesAsync(LearningSourceOwnerKind.Exercise, token),
            this.WhenAnyValue(vm => vm.CanLoadExerciseReferences));
        LoadFlashcardReferencesCommand = ReactiveCommand.CreateFromTask(token => LoadReferencesAsync(LearningSourceOwnerKind.Flashcard, token),
            this.WhenAnyValue(vm => vm.CanLoadFlashcardReferences));
        SaveReferencesCommand = ReactiveCommand.CreateFromTask(SaveReferencesAsync, this.WhenAnyValue(vm => vm.CanSaveReferences));
    }

    private void OnReferenceSelectionChanged()
    {
        if (_referenceTarget is { } target && ReferenceSelection(target.Kind) != target) ResetReferences();
        RaiseReferenceProperties();
    }

    private void ResetReferences()
    {
        Interlocked.Increment(ref _referenceEpoch);
        _referenceTarget = null;
        _referenceBaseline = null;
        _referenceState = ReferenceState.None;
        ReferenceText = string.Empty;
        RaiseReferenceProperties();
    }

    private void RaiseReferenceProperties()
    {
        this.RaisePropertyChanged(nameof(CanLoadPathReferences));
        this.RaisePropertyChanged(nameof(CanLoadLessonReferences));
        this.RaisePropertyChanged(nameof(CanLoadExerciseReferences));
        this.RaisePropertyChanged(nameof(CanLoadFlashcardReferences));
        this.RaisePropertyChanged(nameof(CanEditReferences));
        this.RaisePropertyChanged(nameof(CanSaveReferences));
        this.RaisePropertyChanged(nameof(ReferenceValidation));
        this.RaisePropertyChanged(nameof(ReferenceTargetLabel));
        this.RaisePropertyChanged(nameof(ReferenceStatus));
    }

    private async Task LoadReferencesAsync(LearningSourceOwnerKind kind, CancellationToken token)
    {
        if (!CanLoadReferences(kind) || ReferenceSelection(kind) is not { } selected || _referenceStore is not { } store ||
            Interlocked.CompareExchange(ref _referenceInFlight, 1, 0) != 0) return;
        try
        {
            ResetReferences();
            _referenceTarget = selected;
            var epoch = Volatile.Read(ref _referenceEpoch);
            var activation = Volatile.Read(ref _activation);
            bool Current() => IsCurrent(activation) && epoch == Volatile.Read(ref _referenceEpoch) &&
                ReferenceSelection(kind) == selected && _referenceTarget == selected;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, ActiveToken);
            await ExecuteReferenceAsync(ct => _referenceOperations.ReadAsync(_workspaceId, store, selected, ct),
                Current, activation, saved: false, linked.Token).ConfigureAwait(false);
        }
        finally { Volatile.Write(ref _referenceInFlight, 0); }
    }

    private async Task SaveReferencesAsync(CancellationToken token)
    {
        if (!CanSaveReferences || _referenceBaseline is not { } baseline || _referenceStore is not { } store ||
            Interlocked.CompareExchange(ref _referenceInFlight, 1, 0) != 0) return;
        try
        {
            var epoch = Volatile.Read(ref _referenceEpoch);
            var draftEpoch = Volatile.Read(ref _referenceDraftEpoch);
            var activation = Volatile.Read(ref _activation);
            var lines = ReferenceLines();
            bool Current() => IsCurrent(activation) && epoch == Volatile.Read(ref _referenceEpoch) &&
                draftEpoch == Volatile.Read(ref _referenceDraftEpoch) &&
                ReferenceSelection(baseline.Owner.Kind) == baseline.Owner && ReferenceEquals(_referenceBaseline,baseline);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, ActiveToken);
            await ExecuteReferenceAsync(ct => _referenceOperations.SaveAsync(_workspaceId, store, baseline, lines, ct),
                Current, activation, saved: true, linked.Token).ConfigureAwait(false);
        }
        finally { Volatile.Write(ref _referenceInFlight, 0); }
    }

    private async Task ExecuteReferenceAsync(Func<CancellationToken,Task<LearningSourceReferenceResult>> work,
        Func<bool> current, int activation, bool saved, CancellationToken token)
    {
        try
        {
            await RunExclusiveAsync(async ct =>
            {
                var applicable = false;
                await DispatchToUiAsync(() => applicable = current()).ConfigureAwait(false);
                if (!applicable) return Unit.Default;
                var result = await work(ct).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (!current()) return;
                    if (result.Status == LearningSourceReferenceStatus.Completed && result.Snapshot is { } snapshot &&
                        snapshot.WorkspaceId == _workspaceId.Value && snapshot.Owner == _referenceTarget)
                    {
                        _referenceBaseline = snapshot;
                        ReferenceText = string.Join("\n", snapshot.References);
                        _referenceState = saved ? ReferenceState.Saved : ReferenceState.Ready;
                    }
                    else _referenceState = result.Status switch
                    {
                        LearningSourceReferenceStatus.Conflict => ReferenceState.Conflict,
                        LearningSourceReferenceStatus.Invalid => ReferenceState.Invalid,
                        _ => ReferenceState.Failed
                    };
                    RaiseReferenceProperties();
                }).ConfigureAwait(false);
                return Unit.Default;
            }, token, activation).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            await DispatchToUiAsync(() =>
            {
                if (!current()) return;
                _referenceState = error is OperationCanceledException && token.IsCancellationRequested ?
                    ReferenceState.Cancelled : ReferenceState.Failed;
                RaiseReferenceProperties();
            }).ConfigureAwait(false);
        }
    }

    private enum ReferenceState { None, Ready, Saved, Conflict, Invalid, Failed, Cancelled }
}
