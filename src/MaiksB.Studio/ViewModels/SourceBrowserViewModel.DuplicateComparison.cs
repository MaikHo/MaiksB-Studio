using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Linq;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SourceBrowserViewModel
{
    private sealed record PinnedComparison(SelectedSourceDocument Selection, IWorkspaceSession Session,
        IWorkspaceResources Resources, int WorkspaceEpoch, int SourceEpoch);
    private PinnedComparison? _pinnedComparison;
    private enum ComparisonState { Idle, Checking, Identical, Different, Unavailable, Changed, Stale, NotAuthorized, Cancelled }
    private MarkdownDocumentCandidate? _comparisonFirst;
    private MarkdownDocumentCandidate? _comparisonSecond;
    private ComparisonState _comparisonState;
    private IdenticalSourceTextCandidate? _comparisonEvidence;
    private long _comparisonGeneration;
    private CancellationTokenSource? _comparisonCancellation;

    /// <summary>Labels for the explicit duplicate-text comparison.</summary>
    public DuplicateComparisonCopy ComparisonCopy => DuplicateComparisonCopy.For(_presentation.Language);

    /// <summary>First candidate, strictly from the currently displayed source inventory.</summary>
    public MarkdownDocumentCandidate? ComparisonFirst
    {
        get => _comparisonFirst;
        set => SetComparisonCandidate(ref _comparisonFirst, value, nameof(ComparisonFirst));
    }

    /// <summary>Second candidate, strictly from the currently displayed source inventory.</summary>
    public MarkdownDocumentCandidate? ComparisonSecond
    {
        get => _comparisonSecond;
        set => SetComparisonCandidate(ref _comparisonSecond, value, nameof(ComparisonSecond));
    }

    /// <summary>Whether an explicitly pinned comparison candidate is retained in the current workspace.</summary>
    public bool HasPinnedComparison => _pinnedComparison is not null;
    /// <summary>First selection is editable only when not pinned.</summary>
    public bool CanChooseComparisonFirst => !HasPinnedComparison;
    /// <summary>The selected first candidate can be pinned without reading its content.</summary>
    public bool CanPinComparisonFirst => !HasPinnedComparison && CurrentFirstSelection() is not null;
    /// <summary>Relative identity of the pinned selection, never an absolute source root.</summary>
    public string PinnedComparisonLabel => _pinnedComparison is { } pinned && IsPinnedCurrent(pinned)
        ? ComparisonCopy.Pinned + ": " + pinned.Selection.Source.SourceId + " / " + pinned.Selection.Candidate.RelativePath : string.Empty;
    /// <summary>Explicitly hold the first metadata candidate across a source selection.</summary>
    public ReactiveCommand<Unit, Unit> PinComparisonFirstCommand { get; private set; } = null!;
    /// <summary>Discard the pinned candidate and previous comparison evidence.</summary>
    public ReactiveCommand<Unit, Unit> ClearPinnedComparisonCommand { get; private set; } = null!;

    /// <summary>Two distinct explicit candidate identities are selected, possibly from different currently authorized sources.</summary>
    public bool CanCompareSelection => _source is { IsEnabled: true } source && _selectionLifetime is not null &&
        _listingState == ListingState.Ready &&
        CurrentFirstSelection() is { } first && _comparisonSecond is { } second &&
        (first.Source.SourceId != source.SourceId || !string.Equals(first.Candidate.RelativePath, second.RelativePath, StringComparison.Ordinal)) &&
        _candidates.Any(candidate => ReferenceEquals(candidate, second));

    private SelectedSourceDocument? CurrentFirstSelection()
    {
        if (_pinnedComparison is { } pinned)
            return IsPinnedCurrent(pinned) ? pinned.Selection : null;
        return _source is { IsEnabled: true } source && _selectionLifetime is not null &&
            _listingState == ListingState.Ready && _comparisonFirst is { } first &&
            _candidates.Any(candidate => ReferenceEquals(candidate, first)) ? new(source, first) : null;
    }

    private bool IsPinnedCurrent(PinnedComparison pinned)
    {
        var source = pinned.Selection.Source;
        if (!_presentation.IsCurrent(pinned.Session, pinned.WorkspaceEpoch) ||
            !_presentation.IsSourceProjectionCurrent(pinned.Resources, pinned.Session, source.SourceId, pinned.SourceEpoch, true))
            return false;
        var grants = _presentation.Sources.Where(item => item.SourceId == source.SourceId).Take(2).ToArray();
        return grants.Length == 1 && SameSource(grants[0], source);
    }

    private bool KeepPinnedForOtherSource() => _pinnedComparison is { } pinned && _source is { } current &&
        pinned.Selection.Source.SourceId != current.SourceId && IsPinnedCurrent(pinned);

    private void PinComparisonFirst()
    {
        VerifyUiThread();
        if (_operations.IsBusy || !CanPinComparisonFirst || CurrentFirstSelection() is not { } first) return;
        var capture = Capture(first.Source);
        if (capture.Session is null || capture.Resources is null) return;
        var pinned = new PinnedComparison(first, capture.Session, capture.Resources, capture.WorkspaceEpoch, capture.SourceEpoch);
        if (!IsPinnedCurrent(pinned)) return;
        _pinnedComparison = pinned;
        List<Exception>? failures = null;
        InvalidateComparison(ref failures);
        PublishPinnedComparison(ref failures);
        ThrowObserverFailures(failures, "Pinned comparison observers failed.");
    }

    private void ClearPinnedComparison()
    {
        VerifyUiThread();
        if (_pinnedComparison is null) return;
        ResetComparison();
    }

    private void ObservePinnedScope()
    {
        VerifyUiThread();
        if (_pinnedComparison is { } pinned && !IsPinnedCurrent(pinned)) ResetComparison();
    }

    private void PublishPinnedComparison(ref List<Exception>? failures)
    {
        Publish(nameof(HasPinnedComparison), ref failures);
        Publish(nameof(CanChooseComparisonFirst), ref failures);
        Publish(nameof(CanPinComparisonFirst), ref failures);
        Publish(nameof(PinnedComparisonLabel), ref failures);
        Publish(nameof(CanCompareSelection), ref failures);
    }

    /// <summary>Explicitly compares the two selected documents, without modifying or opening their contents in the UI.</summary>
    public ReactiveCommand<Unit, Unit> CompareTextCommand { get; private set; } = null!;

    /// <summary>Localized state of the most recent comparison; a positive result is a snapshot, not future authority.</summary>
    public string ComparisonStatus => _comparisonState switch
    {
        ComparisonState.Checking => ComparisonCopy.Checking,
        ComparisonState.Identical => ComparisonCopy.Identical,
        ComparisonState.Different => ComparisonCopy.Different,
        ComparisonState.Unavailable => ComparisonCopy.Unavailable,
        ComparisonState.Changed => ComparisonCopy.Changed,
        ComparisonState.Stale => ComparisonCopy.Stale,
        ComparisonState.NotAuthorized => ComparisonCopy.NotAuthorized,
        ComparisonState.Cancelled => ComparisonCopy.Cancelled,
        _ => ComparisonCopy.Hint
    };

    /// <summary>Relative paths and actual revision of a positively verified pair; never content or absolute roots.</summary>
    public string ComparisonEvidence => _comparisonEvidence is { } evidence
        ? string.Join("\n", evidence.Documents.Select(document => document.SourceId + " / " + document.RelativePath)
            .Append(ComparisonCopy.Revision + ": " + evidence.Revision))
        : string.Empty;

    private void InitializeComparisonCommand()
    {
        var idle = _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy);
        InitializeKnowledgeReviewCommands(idle);
        CompareTextCommand = ReactiveCommand.CreateFromTask(RunComparisonAsync,
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanCompareSelection), (ready, selected) => ready && selected));
        PinComparisonFirstCommand = ReactiveCommand.Create(PinComparisonFirst,
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanPinComparisonFirst), (ready, selected) => ready && selected));
        ClearPinnedComparisonCommand = ReactiveCommand.Create(ClearPinnedComparison,
            this.WhenAnyValue(owner => owner.HasPinnedComparison));
    }

    private void SetComparisonCandidate(ref MarkdownDocumentCandidate? field, MarkdownDocumentCandidate? value, string property)
    {
        VerifyUiThread();
        if (property == nameof(ComparisonFirst) && HasPinnedComparison && value is not null) return;
        if (value is not null && (_source is not { IsEnabled: true } || _selectionLifetime is null ||
            !_candidates.Any(candidate => ReferenceEquals(candidate, value)))) value = null;
        if (ReferenceEquals(field, value)) return;
        field = value;
        List<Exception>? failures = null;
        InvalidateComparison(ref failures);
        Publish(property, ref failures);
        Publish(nameof(CanPinComparisonFirst), ref failures);
        Publish(nameof(CanCompareSelection), ref failures);
        ThrowObserverFailures(failures, "Duplicate comparison selection observers failed.");
    }

    private void InvalidateComparison(ref List<Exception>? failures)
    {
        _comparisonGeneration++;
        StopComparisonObservation();
        var cancellation = _comparisonCancellation;
        _comparisonCancellation = null;
        _comparisonState = ComparisonState.Idle;
        _comparisonEvidence = null;
        ClearReviewState();
        try { cancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }
        Publish(nameof(ComparisonStatus), ref failures);
        Publish(nameof(ComparisonEvidence), ref failures);
        PublishReviewState(ref failures);
    }

    private void ResetComparison(ref List<Exception>? failures, bool preservePinned = false)
    {
        if (!preservePinned) _pinnedComparison = null;
        _comparisonFirst = null;
        _comparisonSecond = null;
        InvalidateComparison(ref failures);
        Publish(nameof(ComparisonFirst), ref failures);
        Publish(nameof(ComparisonSecond), ref failures);
        PublishPinnedComparison(ref failures);
    }

    private void ResetComparison(bool preservePinned = false)
    {
        List<Exception>? failures = null;
        ResetComparison(ref failures, preservePinned);
        ThrowObserverFailures(failures, "Duplicate comparison reset observers failed.");
    }

    private void SetComparisonOutcome(ComparisonState state, IdenticalSourceTextCandidate? evidence = null)
    {
        VerifyUiThread();
        _comparisonState = state;
        _comparisonEvidence = evidence;
        ClearReviewState();
        this.RaisePropertyChanged(nameof(ComparisonStatus));
        this.RaisePropertyChanged(nameof(ComparisonEvidence));
        PublishReviewState();
    }

    private async Task RunComparisonAsync(CancellationToken commandToken)
    {
        VerifyUiThread();
        if (_operations.IsBusy || !CanCompareSelection || _source is not { } source ||
            _selectionLifetime is not { } lifetime || CurrentFirstSelection() is not { } first || _comparisonSecond is not { } second) return;
        var pinned = _pinnedComparison;
        var capture = Capture(source);
        var listingGeneration = _listingGeneration;
        var selectionGeneration = _selectionGeneration;
        StopComparisonObservation();
        ClearReviewState();
        PublishReviewState();
        var generation = ++_comparisonGeneration;
        var selected = new SelectedSourceDocument[] { first, new(source, second) };
        using var cancellation = new CancellationTokenSource();
        _comparisonCancellation = cancellation;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, lifetime.Token, cancellation.Token);
        bool IsCurrentComparison() => generation == _comparisonGeneration && IsCurrent(source, listingGeneration, selectionGeneration) &&
            ReferenceEquals(second, _comparisonSecond) && ReferenceEquals(pinned, _pinnedComparison) &&
            (pinned is not null ? IsPinnedCurrent(pinned) : ReferenceEquals(first.Candidate, _comparisonFirst));
        CancellationToken operationToken = default;
        try
        {
            await _operations.RunAsync(async (token, operationSession) =>
            {
                operationToken = token;
                if (!IsCurrentComparison() || !CanApply(capture, source, listingGeneration, selectionGeneration, operationSession, token)) return;
                var result = await new FindIdenticalSourceTextCandidates(_browse).ExecuteAsync(capture.Session!,
                    capture.Session!.Id, capture.Scope, selected, token).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    if (!IsCurrentComparison() || !CanApply(capture, source, listingGeneration, selectionGeneration, operationSession, token)) return;
                    switch (result.Disposition)
                    {
                        case FindIdenticalSourceTextCandidatesDisposition.Complete when result.Candidates.Count == 0:
                            SetComparisonOutcome(ComparisonState.Different);
                            ObserveComparisonOutcome(capture.Session!, capture.Resources!, capture.WorkspaceEpoch, generation, selected, result.VerifiedDocuments);
                            break;
                        case FindIdenticalSourceTextCandidatesDisposition.Complete when result.Candidates.Count == 1:
                            SetComparisonOutcome(ComparisonState.Identical, result.Candidates[0]);
                            ObserveComparisonOutcome(capture.Session!, capture.Resources!, capture.WorkspaceEpoch, generation, selected, result.VerifiedDocuments);
                            break;
                        case FindIdenticalSourceTextCandidatesDisposition.RevisionChanged:
                            SetComparisonOutcome(ComparisonState.Changed); break;
                        case FindIdenticalSourceTextCandidatesDisposition.NotAuthorized:
                            SetComparisonOutcome(ComparisonState.NotAuthorized); break;
                        case FindIdenticalSourceTextCandidatesDisposition.Cancelled:
                            SetComparisonOutcome(ComparisonState.Cancelled); break;
                        default: SetComparisonOutcome(ComparisonState.Unavailable); break;
                    }
                }).ConfigureAwait(false);
            }, linked.Token, (_, operationSession, token) => _dispatcher.Post(() =>
            {
                if (IsCurrentComparison() && CanApply(capture, source, listingGeneration, selectionGeneration, operationSession, token))
                    SetComparisonOutcome(ComparisonState.Unavailable);
            }), () => SetComparisonOutcome(ComparisonState.Checking)).ConfigureAwait(false);
        }
        finally
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(_comparisonCancellation, cancellation)) _comparisonCancellation = null;
                if (IsCurrentComparison() && _comparisonState == ComparisonState.Checking)
                    SetComparisonOutcome(linked.IsCancellationRequested || operationToken.IsCancellationRequested
                        ? ComparisonState.Cancelled : ComparisonState.Unavailable);
            }).ConfigureAwait(false);
        }
    }
}
