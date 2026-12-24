using System.Reactive;
using MaiksB.Studio.Core.LearningPaths;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LearningPathsViewModel
{
    private WorkspaceLearningFlashcard? _selectedFlashcard;
    private LearningFlashcardEditBaseline? _flashcardEditBaseline;
    private string _flashcardEditFront = string.Empty;
    private string _flashcardEditBack = string.Empty;
    private FlashcardEditState _flashcardEditState;
    private int _flashcardEditEpoch;
    private int _flashcardEditInFlight;
    private string? _replacingSelectedFlashcardId;
    private readonly HashSet<(string LessonId, string CardId)> _flashcardEditConflicts = [];

    /// <summary>Explicitly saves the selected card without creating a new identity.</summary>
    public ReactiveCommand<Unit, LearningFlashcardEditResult> SaveFlashcardEditCommand { get; }

    /// <summary>Selection from the current lesson's loaded card list; selecting never persists.</summary>
    public WorkspaceLearningFlashcard? SelectedFlashcard
    {
        get => _selectedFlashcard;
        set
        {
            if (ReferenceEquals(_selectedFlashcard, value)) return;
            if (_replacingSelectedFlashcardId is not null && value is null) return;
            if (_replacingSelectedFlashcardId is { } id && value?.Id == id)
            {
                this.RaiseAndSetIfChanged(ref _selectedFlashcard, value);
                return;
            }
            if (value is not null && (!CanUseFlashcards || SelectedLesson?.Id != value.LessonId ||
                !Flashcards.Any(card => ReferenceEquals(card, value)))) value = null;
            this.RaiseAndSetIfChanged(ref _selectedFlashcard, value);
            Interlocked.Increment(ref _flashcardEditEpoch);
            _flashcardEditBaseline = value is null ? null : LearningFlashcardEditBaseline.Capture(_workspaceId, value);
            FlashcardEditFront = value?.Front ?? string.Empty;
            FlashcardEditBack = value?.Back ?? string.Empty;
            SetFlashcardEditState(value is not null && _flashcardEditConflicts.Contains((value.LessonId, value.Id))
                ? FlashcardEditState.Conflict : FlashcardEditState.None);
            RaiseFlashcardEditCanExecute();
        }
    }

    /// <summary>Front draft; does not persist until the explicit save command.</summary>
    public string FlashcardEditFront
    {
        get => _flashcardEditFront;
        set
        {
            if (_flashcardEditFront == value) return;
            this.RaiseAndSetIfChanged(ref _flashcardEditFront, value ?? string.Empty);
            Interlocked.Increment(ref _flashcardEditEpoch);
            if (_flashcardEditState != FlashcardEditState.Conflict) SetFlashcardEditState(FlashcardEditState.None);
            RaiseFlashcardEditCanExecute();
        }
    }

    /// <summary>Back draft; does not persist until the explicit save command.</summary>
    public string FlashcardEditBack
    {
        get => _flashcardEditBack;
        set
        {
            if (_flashcardEditBack == value) return;
            this.RaiseAndSetIfChanged(ref _flashcardEditBack, value ?? string.Empty);
            Interlocked.Increment(ref _flashcardEditEpoch);
            if (_flashcardEditState != FlashcardEditState.Conflict) SetFlashcardEditState(FlashcardEditState.None);
            RaiseFlashcardEditCanExecute();
        }
    }

    /// <summary>The selected card can be edited only with a matching workspace and current lesson.</summary>
    public bool CanEditSelectedFlashcard => CanEditFlashcardDraft && !IsBusy &&
        SelectedFlashcard is { } selected && SelectedLesson?.Id == selected.LessonId &&
        _flashcardEditBaseline is not null && !_flashcardEditConflicts.Contains((selected.LessonId, selected.Id));

    /// <summary>Only a valid current draft may be saved.</summary>
    public bool CanSaveFlashcardEdit => CanEditSelectedFlashcard && IsValidFlashcardSide(FlashcardEditFront) &&
        IsValidFlashcardSide(FlashcardEditBack);

    /// <summary>Validation is separate from the outcome of an explicit write.</summary>
    public string FlashcardEditValidationStatus => CanEditSelectedFlashcard &&
        (!IsValidFlashcardSide(FlashcardEditFront) || !IsValidFlashcardSide(FlashcardEditBack)) ? Copy.InvalidFlashcard : string.Empty;

    /// <summary>Localized outcome of the selected-card edit; language switches keep the state.</summary>
    public string FlashcardEditStatus => _flashcardEditState switch
    {
        FlashcardEditState.Saved => Copy.FlashcardEditSaved,
        FlashcardEditState.Conflict => Copy.FlashcardEditConflict,
        FlashcardEditState.Invalid => Copy.InvalidFlashcard,
        FlashcardEditState.WorkspaceMismatch => Copy.WorkspaceMismatch,
        FlashcardEditState.Missing => Copy.FlashcardEditMissing,
        FlashcardEditState.Cancelled => Copy.FlashcardCancelled,
        FlashcardEditState.Failed => Copy.FlashcardFailure,
        _ => string.Empty
    };

    private async Task<LearningFlashcardEditResult> RunSaveFlashcardEditAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _flashcardEditInFlight, 1, 0) != 0)
            return new(LearningFlashcardOperationStatus.NotFound, null);
        var activation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _flashcardSelection);
        var epoch = Volatile.Read(ref _flashcardEditEpoch);
        var path = SelectedPath?.Id;
        var lesson = SelectedLesson?.Id;
        var card = SelectedFlashcard;
        var baseline = _flashcardEditBaseline;
        var store = _flashcardStore;
        var front = FlashcardEditFront;
        var back = FlashcardEditBack;
        try
        {
            if (store is null || path is null || lesson is null || card is null || baseline is null ||
                !CanSaveFlashcardEdit)
                return new(LearningFlashcardOperationStatus.InvalidFlashcard, null);
            bool Current() => IsCurrentFlashcardTarget(activation, selection, path, lesson, store) &&
                epoch == Volatile.Read(ref _flashcardEditEpoch) && ReferenceEquals(baseline, _flashcardEditBaseline) &&
                ReferenceEquals(card, SelectedFlashcard) && !_flashcardEditConflicts.Contains((lesson, card.Id));

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var current = false;
                    await DispatchToUiAsync(() => current = Current()).ConfigureAwait(false);
                    if (!current) return new LearningFlashcardEditResult(LearningFlashcardOperationStatus.NotFound, null);
                    var result = await _flashcardOperations.UpdateAsync(_workspaceId, store, baseline, front, back, token)
                        .ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        if (!Current()) return;
                        if (result.Status == LearningFlashcardOperationStatus.Completed &&
                            result.Flashcard is { } saved && saved.Id == card.Id && saved.LessonId == lesson &&
                            saved.CreatedAtUtc == card.CreatedAtUtc)
                        {
                            var index = Flashcards.IndexOf(card);
                            if (index < 0) { SetFlashcardEditState(FlashcardEditState.Failed); return; }
                            _replacingSelectedFlashcardId = card.Id;
                            try { Flashcards[index] = saved; }
                            finally { _replacingSelectedFlashcardId = null; }
                            _selectedFlashcard = saved;
                            _flashcardEditBaseline = LearningFlashcardEditBaseline.Capture(_workspaceId, saved);
                            this.RaisePropertyChanged(nameof(SelectedFlashcard));
                            FlashcardEditFront = saved.Front;
                            FlashcardEditBack = saved.Back;
                            SetFlashcardEditState(FlashcardEditState.Saved);
                        }
                        else
                        {
                            if (result.Status == LearningFlashcardOperationStatus.Stale)
                                _flashcardEditConflicts.Add((lesson, card.Id));
                            SetFlashcardEditState(result.Status switch
                            {
                                LearningFlashcardOperationStatus.Stale => FlashcardEditState.Conflict,
                                LearningFlashcardOperationStatus.InvalidFlashcard => FlashcardEditState.Invalid,
                                LearningFlashcardOperationStatus.WorkspaceMismatch => FlashcardEditState.WorkspaceMismatch,
                                LearningFlashcardOperationStatus.NotFound or LearningFlashcardOperationStatus.LessonMismatch or
                                    LearningFlashcardOperationStatus.LessonNotFound => FlashcardEditState.Missing,
                                _ => FlashcardEditState.Failed
                            });
                        }
                        RaiseFlashcardEditCanExecute();
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, activation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                await DispatchToUiAsync(() => { if (Current()) SetFlashcardEditState(FlashcardEditState.Cancelled); }).ConfigureAwait(false);
                return new(LearningFlashcardOperationStatus.NotFound, null);
            }
            catch (Exception)
            {
                await DispatchToUiAsync(() => { if (Current()) SetFlashcardEditState(FlashcardEditState.Failed); }).ConfigureAwait(false);
                return new(LearningFlashcardOperationStatus.NotFound, null);
            }
        }
        finally { Volatile.Write(ref _flashcardEditInFlight, 0); }
    }

    private void SetFlashcardEditState(FlashcardEditState state)
    {
        if (_flashcardEditState == state) return;
        _flashcardEditState = state;
        this.RaisePropertyChanged(nameof(FlashcardEditStatus));
    }

    private void RaiseFlashcardEditCanExecute()
    {
        this.RaisePropertyChanged(nameof(CanEditSelectedFlashcard));
        this.RaisePropertyChanged(nameof(CanSaveFlashcardEdit));
        this.RaisePropertyChanged(nameof(FlashcardEditValidationStatus));
    }

    private enum FlashcardEditState { None, Saved, Conflict, Invalid, WorkspaceMismatch, Missing, Cancelled, Failed }
}
