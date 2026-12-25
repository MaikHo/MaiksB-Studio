using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Localization;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Linq;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SourceBrowserViewModel
{
    private enum ComparisonState { Idle, Checking, Identical, Different, Unavailable, Changed, NotAuthorized, Cancelled }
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

    /// <summary>Two distinct candidate identities are selected in the current inventory.</summary>
    public bool CanCompareSelection => _source is { IsEnabled: true } && _selectionLifetime is not null &&
        _comparisonFirst is { } first && _comparisonSecond is { } second &&
        !string.Equals(first.RelativePath, second.RelativePath, StringComparison.Ordinal) &&
        _candidates.Any(candidate => ReferenceEquals(candidate, first)) &&
        _candidates.Any(candidate => ReferenceEquals(candidate, second));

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
        ComparisonState.NotAuthorized => ComparisonCopy.NotAuthorized,
        ComparisonState.Cancelled => ComparisonCopy.Cancelled,
        _ => ComparisonCopy.Hint
    };

    /// <summary>Relative paths and actual revision of a positively verified pair; never content or absolute roots.</summary>
    public string ComparisonEvidence => _comparisonEvidence is { } evidence
        ? string.Join("\n", evidence.Documents.Select(document => document.RelativePath)
            .Append(ComparisonCopy.Revision + ": " + evidence.Revision))
        : string.Empty;

    private void InitializeComparisonCommand() => CompareTextCommand = ReactiveCommand.CreateFromTask(RunComparisonAsync,
        _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
            .CombineLatest(this.WhenAnyValue(owner => owner.CanCompareSelection), (idle, selected) => idle && selected));

    private void SetComparisonCandidate(ref MarkdownDocumentCandidate? field, MarkdownDocumentCandidate? value, string property)
    {
        VerifyUiThread();
        if (value is not null && (_source is not { IsEnabled: true } || _selectionLifetime is null ||
            !_candidates.Any(candidate => ReferenceEquals(candidate, value)))) value = null;
        if (ReferenceEquals(field, value)) return;
        field = value;
        List<Exception>? failures = null;
        InvalidateComparison(ref failures);
        Publish(property, ref failures);
        Publish(nameof(CanCompareSelection), ref failures);
        ThrowObserverFailures(failures, "Duplicate comparison selection observers failed.");
    }

    private void InvalidateComparison(ref List<Exception>? failures)
    {
        _comparisonGeneration++;
        var cancellation = _comparisonCancellation;
        _comparisonCancellation = null;
        _comparisonState = ComparisonState.Idle;
        _comparisonEvidence = null;
        try { cancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }
        Publish(nameof(ComparisonStatus), ref failures);
        Publish(nameof(ComparisonEvidence), ref failures);
    }

    private void ResetComparison(ref List<Exception>? failures)
    {
        _comparisonFirst = null;
        _comparisonSecond = null;
        InvalidateComparison(ref failures);
        Publish(nameof(ComparisonFirst), ref failures);
        Publish(nameof(ComparisonSecond), ref failures);
        Publish(nameof(CanCompareSelection), ref failures);
    }

    private void ResetComparison()
    {
        List<Exception>? failures = null;
        ResetComparison(ref failures);
        ThrowObserverFailures(failures, "Duplicate comparison reset observers failed.");
    }

    private void SetComparisonOutcome(ComparisonState state, IdenticalSourceTextCandidate? evidence = null)
    {
        VerifyUiThread();
        _comparisonState = state;
        _comparisonEvidence = evidence;
        this.RaisePropertyChanged(nameof(ComparisonStatus));
        this.RaisePropertyChanged(nameof(ComparisonEvidence));
    }

    private async Task RunComparisonAsync(CancellationToken commandToken)
    {
        VerifyUiThread();
        if (_operations.IsBusy || !CanCompareSelection || _source is not { } source ||
            _selectionLifetime is not { } lifetime || _comparisonFirst is not { } first || _comparisonSecond is not { } second) return;
        var capture = Capture(source);
        var listingGeneration = _listingGeneration;
        var selectionGeneration = _selectionGeneration;
        var generation = ++_comparisonGeneration;
        var selected = new SelectedSourceDocument[] { new(source, first), new(source, second) };
        using var cancellation = new CancellationTokenSource();
        _comparisonCancellation = cancellation;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, lifetime.Token, cancellation.Token);
        bool IsCurrentComparison() => generation == _comparisonGeneration && IsCurrent(source, listingGeneration, selectionGeneration) &&
            ReferenceEquals(first, _comparisonFirst) && ReferenceEquals(second, _comparisonSecond);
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
                            SetComparisonOutcome(ComparisonState.Different); break;
                        case FindIdenticalSourceTextCandidatesDisposition.Complete when result.Candidates.Count == 1:
                            SetComparisonOutcome(ComparisonState.Identical, result.Candidates[0]); break;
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
