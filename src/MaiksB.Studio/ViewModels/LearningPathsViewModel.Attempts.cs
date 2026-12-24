using System.Collections.ObjectModel;
using System.Globalization;
using System.Reactive;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LearningPathsViewModel
{
    private readonly IWorkspaceLearningExerciseAttemptStore? _attemptStore;
    private readonly LearningExerciseAttemptOperations _attemptOperations = new();
    private IReadOnlyList<WorkspaceLearningExerciseAttempt> _attempts = [];
    private string _nextReviewUtcText = string.Empty;
    private AttemptState _attemptState;
    private int _attemptInFlight;

    /// <summary>Current localized manual attempt labels.</summary>
    public LearningAttemptsCopy AttemptCopy => LearningAttemptsCopy.For(Language);
    /// <summary>Localized history for the selected exercise only.</summary>
    public ObservableCollection<string> AttemptHistory { get; } = [];
    /// <summary>Explicitly reloads the history without writing anything.</summary>
    public ReactiveCommand<Unit, Unit> RefreshAttemptsCommand { get; private set; } = null!;
    /// <summary>Explicitly records a correct answer.</summary>
    public ReactiveCommand<Unit, Unit> RecordCorrectCommand { get; private set; } = null!;
    /// <summary>Explicitly records an incorrect answer.</summary>
    public ReactiveCommand<Unit, Unit> RecordIncorrectCommand { get; private set; } = null!;
    /// <summary>Explicitly records an unanswered exercise.</summary>
    public ReactiveCommand<Unit, Unit> RecordUnansweredCommand { get; private set; } = null!;

    /// <summary>Optional explicit UTC review time, never an automatically calculated schedule.</summary>
    public string NextReviewUtcText
    {
        get => _nextReviewUtcText;
        set
        {
            this.RaiseAndSetIfChanged(ref _nextReviewUtcText, value ?? string.Empty);
            RaiseAttemptCanExecute();
        }
    }

    private bool CanUseAttempts => CanUseExercises && _attemptStore is not null &&
        string.Equals(_attemptStore.WorkspaceId, _workspaceId.Value, StringComparison.Ordinal);

    private bool HasAttemptTarget => IsActive && CanUseAttempts && SelectedPath is not null &&
        SelectedLesson is { } lesson && SelectedExercise is { } exercise &&
        exercise.LessonId == lesson.Id && Exercises.Any(row => ReferenceEquals(row, exercise));

    /// <summary>History may only be read from a selected, bound exercise.</summary>
    public bool CanRefreshAttempts => !IsBusy && HasAttemptTarget;
    /// <summary>Manual attempt requires an explicit selection and a valid optional review time.</summary>
    public bool CanRecordAttempt => CanRefreshAttempts && TryReviewTime(DateTimeOffset.UtcNow, out _);
    /// <summary>Validation is distinct from a confirmed write or read.</summary>
    public string AttemptValidation => HasAttemptTarget && !TryReviewTime(DateTimeOffset.UtcNow, out _)
        ? AttemptCopy.InvalidDate : string.Empty;
    /// <summary>Localized read/write state; a committed attempt and failed reload are distinct.</summary>
    public string AttemptStatus => !CanUseAttempts ? AttemptCopy.Unavailable :
        !HasAttemptTarget ? AttemptCopy.NoSelection : _attemptState switch
        {
            AttemptState.Empty => AttemptCopy.Empty,
            AttemptState.Ready => AttemptCopy.Ready,
            AttemptState.Saved => AttemptCopy.Saved,
            AttemptState.SavedReloadFailed => AttemptCopy.SavedReloadFailed,
            AttemptState.Limit => AttemptCopy.Limit,
            AttemptState.Failed => AttemptCopy.Failed,
            AttemptState.Cancelled => AttemptCopy.Cancelled,
            _ => string.Empty
        };

    private void InitializeAttemptCommands()
    {
        RefreshAttemptsCommand = ReactiveCommand.CreateFromTask(token => RunAttemptAsync(null, token),
            this.WhenAnyValue(vm => vm.CanRefreshAttempts));
        RecordCorrectCommand = ReactiveCommand.CreateFromTask(token => RunAttemptAsync(LearningExerciseAttemptOutcome.Correct, token),
            this.WhenAnyValue(vm => vm.CanRecordAttempt));
        RecordIncorrectCommand = ReactiveCommand.CreateFromTask(token => RunAttemptAsync(LearningExerciseAttemptOutcome.Incorrect, token),
            this.WhenAnyValue(vm => vm.CanRecordAttempt));
        RecordUnansweredCommand = ReactiveCommand.CreateFromTask(token => RunAttemptAsync(LearningExerciseAttemptOutcome.Unanswered, token),
            this.WhenAnyValue(vm => vm.CanRecordAttempt));
    }

    private bool TryReviewTime(DateTimeOffset now, out DateTimeOffset? review)
    {
        review = null;
        if (string.IsNullOrWhiteSpace(NextReviewUtcText)) return true;
        if (!DateTimeOffset.TryParseExact(NextReviewUtcText, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value) || value < now)
            return false;
        review = value;
        return true;
    }

    private async Task RunAttemptAsync(LearningExerciseAttemptOutcome? outcome, CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _attemptInFlight, 1, 0) != 0) return;
        try
        {
            var activation = Volatile.Read(ref _activation);
            var selection = Volatile.Read(ref _exerciseSelection);
            var exerciseSelection = Volatile.Read(ref _exerciseEditSelection);
            var pathId = SelectedPath?.Id;
            var lessonId = SelectedLesson?.Id;
            var exercise = SelectedExercise;
            var exerciseStore = _exerciseStore;
            var store = _attemptStore;
            var now = DateTimeOffset.UtcNow;
            DateTimeOffset? review = null;
            if (store is null || exerciseStore is null || pathId is null || lessonId is null || exercise is null ||
                !CanRefreshAttempts || outcome is not null && !TryReviewTime(now, out review))
            {
                RaiseAttemptCanExecute();
                return;
            }

            bool Current() => HasAttemptTarget && ReferenceEquals(store, _attemptStore) &&
                IsCurrentExerciseTarget(activation, selection, pathId, lessonId, exerciseStore) &&
                exerciseSelection == Volatile.Read(ref _exerciseEditSelection) &&
                ReferenceEquals(SelectedExercise, exercise);

            var saved = false;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                await RunExclusiveAsync(async token =>
                {
                    bool current = false;
                    await DispatchToUiAsync(() => current = Current()).ConfigureAwait(false);
                    if (!current) return Unit.Default;
                    if (outcome is { } explicitOutcome)
                    {
                        var recorded = await _attemptOperations.RecordAsync(_workspaceId, exerciseStore,
                            exercise.Id, explicitOutcome, now, review, token).ConfigureAwait(false);
                        if (recorded.Status != LearningExerciseAttemptRecordStatus.Completed ||
                            recorded.Attempt is not { } attempt || attempt.LessonId != lessonId || attempt.ExerciseId != exercise.Id)
                        {
                            await DispatchToUiAsync(() => { if (Current()) SetAttemptState(AttemptState.Failed); }).ConfigureAwait(false);
                            return Unit.Default;
                        }
                        await DispatchToUiAsync(() => current = Current()).ConfigureAwait(false);
                        if (!current) return Unit.Default;
                        var write = await _attemptOperations.PersistAsync(_workspaceId, store, attempt, token).ConfigureAwait(false);
                        if (write.Status != LearningExerciseAttemptWriteStatus.Completed || write.Attempt != attempt)
                        {
                            await DispatchToUiAsync(() =>
                            {
                                if (Current()) SetAttemptState(write.Status == LearningExerciseAttemptWriteStatus.LimitReached
                                    ? AttemptState.Limit : AttemptState.Failed);
                            }).ConfigureAwait(false);
                            return Unit.Default;
                        }
                        saved = true;
                    }
                    var result = await store.ListAsync(lessonId, exercise.Id, token).ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        if (!Current()) return;
                        if (result.Status != LearningExerciseAttemptWriteStatus.Completed ||
                            result.Attempts.Count > WorkspaceLearningExerciseAttempt.MaximumPerExercise ||
                            result.Attempts.Any(row => row.WorkspaceId != _workspaceId.Value ||
                                row.LessonId != lessonId || row.ExerciseId != exercise.Id))
                        {
                            _attempts = [];
                            ReprojectAttempts();
                            SetAttemptState(saved ? AttemptState.SavedReloadFailed : AttemptState.Failed);
                            return;
                        }
                        _attempts = result.Attempts.ToArray();
                        ReprojectAttempts();
                        SetAttemptState(saved ? AttemptState.Saved : _attempts.Count == 0 ? AttemptState.Empty : AttemptState.Ready);
                    }).ConfigureAwait(false);
                    return Unit.Default;
                }, linked.Token, activation).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                await DispatchToUiAsync(() =>
                {
                    if (!Current()) return;
                    _attempts = [];
                    ReprojectAttempts();
                    SetAttemptState(saved ? AttemptState.SavedReloadFailed :
                        exception is OperationCanceledException && linked.IsCancellationRequested
                            ? AttemptState.Cancelled : AttemptState.Failed);
                }).ConfigureAwait(false);
            }
        }
        finally { Volatile.Write(ref _attemptInFlight, 0); }
    }

    private void ClearAttemptSelection()
    {
        _attempts = [];
        NextReviewUtcText = string.Empty;
        SetAttemptState(AttemptState.None);
        ReprojectAttempts();
        RaiseAttemptCanExecute();
    }

    private void ReprojectAttempts()
    {
        this.RaisePropertyChanged(nameof(AttemptCopy));
        AttemptHistory.Clear();
        foreach (var attempt in _attempts)
        {
            var outcome = attempt.Outcome switch
            {
                LearningExerciseAttemptOutcome.Correct => AttemptCopy.Correct,
                LearningExerciseAttemptOutcome.Incorrect => AttemptCopy.Incorrect,
                _ => AttemptCopy.Unanswered
            };
            var entry = $"{attempt.AttemptedAtUtc:yyyy-MM-dd HH:mm} UTC: {outcome}";
            if (attempt.NextReviewAtUtc is { } next) entry += $" | {AttemptCopy.ReviewLabel}: {next:yyyy-MM-dd HH:mm} UTC";
            AttemptHistory.Add(entry);
        }
        this.RaisePropertyChanged(nameof(AttemptStatus));
        this.RaisePropertyChanged(nameof(AttemptValidation));
    }

    private void RaiseAttemptCanExecute()
    {
        this.RaisePropertyChanged(nameof(CanRefreshAttempts));
        this.RaisePropertyChanged(nameof(CanRecordAttempt));
        this.RaisePropertyChanged(nameof(AttemptValidation));
        this.RaisePropertyChanged(nameof(AttemptStatus));
    }

    private void SetAttemptState(AttemptState value)
    {
        _attemptState = value;
        this.RaisePropertyChanged(nameof(AttemptStatus));
    }

    private enum AttemptState { None, Empty, Ready, Saved, SavedReloadFailed, Limit, Failed, Cancelled }
}
