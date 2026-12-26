using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SourceBrowserViewModel
{
    private sealed record ComparedSource(SourceGrant Grant, int SourceEpoch,
        OpenedSourceDocumentIdentity[] Identities);

    private sealed record ComparisonObservation(IWorkspaceSession Session, IWorkspaceResources Resources,
        int WorkspaceEpoch, long ComparisonGeneration, ComparedSource[] Sources)
    {
        public List<Action> Unsubscribe { get; } = [];
    }

    private ComparisonObservation? _comparisonObservation;

    private void ObserveComparisonOutcome(IWorkspaceSession session, IWorkspaceResources resources,
        int workspaceEpoch, long generation, SelectedSourceDocument[] selected,
        IReadOnlyList<OpenedSourceDocumentIdentity> verified)
    {
        if (generation != _comparisonGeneration) return;
        StopComparisonObservation();
        // A successful comparison must bind both explicit choices, even if they differ.
        if (verified.Count != selected.Length || selected.Any(choice => verified.Count(identity =>
                identity.WorkspaceId == session.Id && identity.SourceId == choice.Source.SourceId &&
                identity.RelativePath == choice.Candidate.RelativePath) != 1))
        {
            SetComparisonOutcome(ComparisonState.Unavailable);
            return;
        }

        var sources = selected.GroupBy(choice => choice.Source.SourceId, StringComparer.Ordinal)
            .Select(group => new ComparedSource(group.First().Source, _presentation.SourceEpoch(group.Key),
                verified.Where(identity => identity.SourceId == group.Key).ToArray())).ToArray();
        var observation = new ComparisonObservation(session, resources, workspaceEpoch, generation, sources);
        _comparisonObservation = observation;
        if (!IsComparisonObservationCurrent(observation))
        {
            StopComparisonObservation();
            SetComparisonOutcome(ComparisonState.NotAuthorized);
            return;
        }
        foreach (var source in sources)
            BindComparisonWatcher(observation, source);
        PublishReviewState();
    }

    private bool IsComparisonObservationCurrent(ComparisonObservation observation) =>
        ReferenceEquals(_comparisonObservation, observation) && _comparisonGeneration == observation.ComparisonGeneration &&
        _operations.IsActive && !observation.Resources.IsDisposed &&
        observation.Resources is not IWorkspaceRetirementState { IsRetired: true } &&
        _presentation.IsCurrent(observation.Session, observation.WorkspaceEpoch) &&
        observation.Sources.All(source => _presentation.IsSourceProjectionCurrent(observation.Resources, observation.Session,
                source.Grant.SourceId, source.SourceEpoch, true) &&
            _presentation.CaptureOpenScope([source.Grant.SourceId]) is [var visible] && visible == source.Grant);

    private void BindComparisonWatcher(ComparisonObservation observation, ComparedSource source)
    {
        if (_presentation.ReconcilerForCurrentOwner(observation.Resources, source.Grant) is not
            ISourceReconciliationNotifications notifications) return;
        long minimumGeneration = long.MaxValue;
        long lastSeenGeneration = -1;
        void Observe(BackgroundReconciliationNotice notice)
        {
            var generation = notice.RequestedGeneration;
            var result = notice.Result;
            var confirmed = result.Disposition == SourceReconciliationDisposition.Indexed;
            if (confirmed && !IsBoundComparisonScan(observation, source, result.Scan)) return;
            // Do not queue document contents, only whether the selected revision evidence remains valid.
            var changed = !confirmed || source.Identities.Any(identity => SourceRevisionObservation.Observe(identity, result.Scan!) is not null);
            _dispatcher.Post(() =>
            {
                if (generation < minimumGeneration || generation < lastSeenGeneration ||
                    !IsComparisonObservationCurrent(observation) ||
                    !ReferenceEquals(_presentation.ReconcilerForCurrentOwner(observation.Resources, source.Grant), notifications))
                    return;
                // The worker can publish multiple actual scans with one hint generation.
                lastSeenGeneration = generation;
                if (changed) MarkComparisonStale();
            });
        }
        notifications.BackgroundReconciled += Observe;
        Action unsubscribe = () => notifications.BackgroundReconciled -= Observe;
        observation.Unsubscribe.Add(unsubscribe);
        if (notifications.RequestCatchUp() is { } generation)
            minimumGeneration = generation;
        else
        {
            unsubscribe();
            observation.Unsubscribe.Remove(unsubscribe);
        }
    }

    private static bool IsBoundComparisonScan(ComparisonObservation observation, ComparedSource source,
        MarkdownScanResult? scan) =>
        scan is { Status: ScanStatus.Complete, Grant: { } grant, SourcePath: { } root } &&
        grant == source.Grant && scan.WorkspaceId == observation.Session.Id &&
        SourcePathRules.SamePath(root, source.Grant.Root);

    /// <summary>Revalidates the compared revisions against the existing explicit scan handoff.</summary>
    internal void ObserveComparisonScan(SourceScanPresentation result)
    {
        VerifyUiThread();
        if (_comparisonObservation is not { } observation || !IsComparisonObservationCurrent(observation) ||
            !ReferenceEquals(result.Store, observation.Session) || result.WorkspaceEpoch != observation.WorkspaceEpoch ||
            observation.Sources.SingleOrDefault(source => source.Grant.SourceId == result.SourceId) is not { } matched ||
            result.SourceEpoch != matched.SourceEpoch || !IsBoundComparisonScan(observation, matched, result.Scan)) return;
        if (matched.Identities.Any(identity => SourceRevisionObservation.Observe(identity, result.Scan) is not null))
            MarkComparisonStale();
    }

    private void MarkComparisonStale()
    {
        StopComparisonObservation();
        SetComparisonOutcome(ComparisonState.Stale);
    }

    private void StopComparisonObservation()
    {
        var observation = _comparisonObservation;
        _comparisonObservation = null;
        if (observation is null) return;
        foreach (var unsubscribe in observation.Unsubscribe) unsubscribe();
    }
}
