using ReactiveUI;
using System.Reactive;
using System.Reactive.Linq;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SourceBrowserViewModel
{
    private enum ReviewKind { KnowledgeGap, Contradiction }
    private const int MaximumReviewReasonLength = 512;
    private string _reviewReason = string.Empty;
    private ReviewKind? _reviewKind;

    /// <summary>A completed comparison of a still-bound pair is a snapshot, not semantic proof.</summary>
    public bool HasReviewPair => (_comparisonState is ComparisonState.Identical or ComparisonState.Different) &&
        _comparisonObservation is { } observation && IsComparisonObservationCurrent(observation);

    /// <summary>User-authored reason for a possible gap or contradiction; held only in this presentation.</summary>
    public string ReviewReason
    {
        get => HasReviewPair ? _reviewReason : string.Empty;
        set
        {
            VerifyUiThread();
            var reason = HasReviewPair ? value ?? string.Empty : string.Empty;
            if (reason.Length > MaximumReviewReasonLength || string.Equals(_reviewReason, reason, StringComparison.Ordinal))
                return;
            _reviewReason = reason;
            _reviewKind = null;
            PublishReviewState();
        }
    }

    /// <summary>A bounded, nonempty reason and a current explicitly compared pair are required.</summary>
    public bool CanMarkKnowledgeGap => HasReviewPair && !string.IsNullOrWhiteSpace(_reviewReason);
    /// <summary>Identical text cannot support a cross-document contradiction candidate.</summary>
    public bool CanMarkContradiction => CanMarkKnowledgeGap && _comparisonState == ComparisonState.Different;
    /// <summary>Only a separate explicit user action creates this unverified candidate.</summary>
    public bool HasReviewCandidate => HasReviewPair && _reviewKind is not null;

    /// <summary>Local selectable review draft; not an authority, a stored finding, or a model result.</summary>
    public string ReviewCandidateText
    {
        get
        {
            if (!HasReviewCandidate || _comparisonObservation is not { } observation) return string.Empty;
            var kind = _reviewKind == ReviewKind.KnowledgeGap ? ComparisonCopy.PossibleGap : ComparisonCopy.PossibleContradiction;
            return string.Join("\n", new[] { ComparisonCopy.ManualCandidate + ": " + kind,
                    ComparisonCopy.ReviewReason + ": " + _reviewReason, ComparisonCopy.ReviewReferences }
                .Concat(observation.Sources.SelectMany(source => source.Identities)
                    .Select(identity => identity.SourceId + " / " + identity.RelativePath + "\n" +
                        ComparisonCopy.Revision + ": " + identity.Revision)));
        }
    }

    /// <summary>Registers a manual, unverified gap hypothesis for the current pair.</summary>
    public ReactiveCommand<Unit, Unit> MarkKnowledgeGapCommand { get; private set; } = null!;
    /// <summary>Registers a manual, unverified contradiction hypothesis for the current differing pair.</summary>
    public ReactiveCommand<Unit, Unit> MarkContradictionCommand { get; private set; } = null!;
    /// <summary>Discards the local hypothesis and reason without changing the source.</summary>
    public ReactiveCommand<Unit, Unit> ClearReviewCandidateCommand { get; private set; } = null!;

    private void InitializeKnowledgeReviewCommands(IObservable<bool> idle)
    {
        MarkKnowledgeGapCommand = ReactiveCommand.Create(() => MarkReview(ReviewKind.KnowledgeGap),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanMarkKnowledgeGap), (ready, allowed) => ready && allowed));
        MarkContradictionCommand = ReactiveCommand.Create(() => MarkReview(ReviewKind.Contradiction),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanMarkContradiction), (ready, allowed) => ready && allowed));
        ClearReviewCandidateCommand = ReactiveCommand.Create(() =>
        {
            VerifyUiThread();
            ClearReviewState();
            PublishReviewState();
        }, this.WhenAnyValue(owner => owner.HasReviewCandidate));
    }

    private void MarkReview(ReviewKind kind)
    {
        VerifyUiThread();
        if (_operations.IsBusy || !CanMarkKnowledgeGap ||
            kind == ReviewKind.Contradiction && !CanMarkContradiction) return;
        _reviewKind = kind;
        PublishReviewState();
    }

    private void ClearReviewState()
    {
        _reviewReason = string.Empty;
        _reviewKind = null;
    }

    private void PublishReviewState()
    {
        List<Exception>? failures = null;
        PublishReviewState(ref failures);
        ThrowObserverFailures(failures, "Knowledge review observers failed.");
    }

    private void PublishReviewState(ref List<Exception>? failures)
    {
        Publish(nameof(HasReviewPair), ref failures);
        Publish(nameof(ReviewReason), ref failures);
        Publish(nameof(CanMarkKnowledgeGap), ref failures);
        Publish(nameof(CanMarkContradiction), ref failures);
        Publish(nameof(HasReviewCandidate), ref failures);
        Publish(nameof(ReviewCandidateText), ref failures);
    }
}
