using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SearchViewModel
{
    private enum SnapshotState { None, Snapshot, Unconfirmed, RevisionMismatch }
    private sealed record ResultRevision(string RelativePath, string Revision);
    private sealed record ObservedSearchSource(SourceGrant Grant, int SourceEpoch, ResultRevision[] Revisions);
    private sealed record SearchSnapshotObservation(bool Hybrid, SearchScopeCapture Scope,
        int FilterGeneration, ObservedSearchSource[] Sources)
    {
        public List<Action> Unsubscribe { get; } = [];
    }

    private SearchSnapshotObservation? _ftsObservation;
    private SearchSnapshotObservation? _hybridObservation;
    private SnapshotState _ftsSnapshotState;
    private SnapshotState _hybridSnapshotState;

    /// <summary>Freshness evidence for the historical full-text list, not authority to open any hit.</summary>
    public string SearchSnapshotNotice => FormatSnapshotNotice(_ftsSnapshotState);
    /// <summary>Whether to display the full-text snapshot notice.</summary>
    public bool HasSearchSnapshotNotice => _ftsSnapshotState != SnapshotState.None;
    /// <summary>Freshness evidence for the explicitly generated hybrid ranking; no automatic model call.</summary>
    public string HybridSnapshotNotice => FormatSnapshotNotice(_hybridSnapshotState);
    /// <summary>Whether to display the hybrid snapshot notice.</summary>
    public bool HasHybridSnapshotNotice => _hybridSnapshotState != SnapshotState.None;

    private string FormatSnapshotNotice(SnapshotState state) => state switch
    {
        SnapshotState.Snapshot => German
            ? "Momentaufnahme der letzten Suche; neue Treffer erfordern eine erneute Suche."
            : "Snapshot of the last search; search again for new results.",
        SnapshotState.Unconfirmed => German
            ? "Beobachteter Quellenabgleich nicht bestätigt. Ergebnisliste kann veraltet sein. Erneut suchen."
            : "Observed source reconciliation unconfirmed. Results may be stale. Search again.",
        SnapshotState.RevisionMismatch => German
            ? "Beobachteter Quellenabgleich bestätigt mindestens eine Trefferrevision nicht. Erneut suchen."
            : "Observed source reconciliation does not confirm at least one result revision. Search again.",
        _ => ""
    };

    private void SetSnapshotState(bool hybrid, SnapshotState state)
    {
        if (hybrid)
        {
            if (_hybridSnapshotState == state) return;
            _hybridSnapshotState = state;
            this.RaisePropertyChanged(nameof(HybridSnapshotNotice));
            this.RaisePropertyChanged(nameof(HasHybridSnapshotNotice));
        }
        else
        {
            if (_ftsSnapshotState == state) return;
            _ftsSnapshotState = state;
            this.RaisePropertyChanged(nameof(SearchSnapshotNotice));
            this.RaisePropertyChanged(nameof(HasSearchSnapshotNotice));
        }
    }

    private void StartSearchSnapshotObservation(bool hybrid, SearchScopeCapture scope,
        IReadOnlyList<SourceGrant> grants, IReadOnlyList<SearchHit> hits, int filterGeneration)
    {
        if (filterGeneration != _filterGeneration) return;
        StopSearchSnapshotObservation(hybrid);
        SetSnapshotState(hybrid, SnapshotState.Snapshot);
        if (scope.Resources is null || scope.SourceEpochs.Count == 0) return;
        var sources = grants.Where(grant => scope.SourceEpochs.ContainsKey(grant.SourceId))
            .Select(grant => new ObservedSearchSource(grant, scope.SourceEpochs[grant.SourceId],
                hits.Where(hit => hit.SourceId == grant.SourceId)
                    .Select(hit => new ResultRevision(hit.RelativePath, hit.Revision)).ToArray()))
            .ToArray();
        if (sources.Length != scope.SourceEpochs.Count)
        {
            SetSnapshotState(hybrid, SnapshotState.Unconfirmed);
            return;
        }

        var observation = new SearchSnapshotObservation(hybrid, scope, filterGeneration, sources);
        if (hybrid) _hybridObservation = observation;
        else _ftsObservation = observation;
        if (!IsSearchSnapshotCurrent(observation))
        {
            StopSearchSnapshotObservation(hybrid);
            SetSnapshotState(hybrid, SnapshotState.Unconfirmed);
            return;
        }

        foreach (var source in sources)
            BindSearchSnapshotWatcher(observation, source);
    }

    private bool IsSearchSnapshotCurrent(SearchSnapshotObservation observation) =>
        ReferenceEquals(observation.Hybrid ? _hybridObservation : _ftsObservation, observation) &&
        observation.FilterGeneration == _filterGeneration && _operations.IsActive &&
        observation.Scope.Resources is { IsDisposed: false } resources &&
        resources is not IWorkspaceRetirementState { IsRetired: true } &&
        _workspace.IsCurrent(observation.Scope.Session, observation.Scope.WorkspaceEpoch) &&
        observation.Sources.All(source => _workspace.IsSourceProjectionCurrent(resources, observation.Scope.Session,
                source.Grant.SourceId, source.SourceEpoch, true) &&
            _workspace.CaptureOpenScope([source.Grant.SourceId]) is [var visible] && visible == source.Grant);

    private void BindSearchSnapshotWatcher(SearchSnapshotObservation observation, ObservedSearchSource source)
    {
        if (_workspace.ReconcilerForCurrentOwner(observation.Scope.Resources!, source.Grant) is not
            ISourceReconciliationNotifications notifications) return;
        long lastSeenGeneration = -1;
        void Observe(BackgroundReconciliationNotice notice)
        {
            var generation = notice.RequestedGeneration;
            var result = notice.Result;
            var confirmed = result.Disposition == SourceReconciliationDisposition.Indexed;
            if (confirmed && !IsBoundSearchScan(observation, source, result.Scan)) return;
            var state = !confirmed ? SnapshotState.Unconfirmed : MismatchedRevision(source, result.Scan!)
                ? SnapshotState.RevisionMismatch : SnapshotState.Snapshot;
            // Do not queue indexed document text or rerun a query.
            _dispatcher.Post(() =>
            {
                if (generation < lastSeenGeneration || !IsSearchSnapshotCurrent(observation) ||
                    !ReferenceEquals(_workspace.ReconcilerForCurrentOwner(observation.Scope.Resources!, source.Grant), notifications))
                    return;
                lastSeenGeneration = generation; // Equal hint generations may represent successive real scans.
                ObserveSnapshotState(observation.Hybrid, state);
            });
        }
        notifications.BackgroundReconciled += Observe;
        observation.Unsubscribe.Add(() => notifications.BackgroundReconciled -= Observe);
        // Observe the existing watcher only. Searching does not request another full source scan.
        // A notice can be from a scan already in flight; this is conservative evidence, not proof
        // of a change after the query or a new ranking. A fresh explicit search resets the notice.
    }

    private static bool IsBoundSearchScan(SearchSnapshotObservation observation, ObservedSearchSource source,
        MarkdownScanResult? scan) =>
        scan is { Status: ScanStatus.Complete, Grant: { } grant, SourcePath: { } root } &&
        grant == source.Grant && scan.WorkspaceId == observation.Scope.Session.Id &&
        SourcePathRules.SamePath(root, source.Grant.Root);

    private static bool MismatchedRevision(ObservedSearchSource source, MarkdownScanResult scan)
    {
        foreach (var hit in source.Revisions)
        {
            var matches = scan.Documents.Where(document =>
                string.Equals(document.RelativePath, hit.RelativePath, StringComparison.Ordinal)).Take(2).ToArray();
            if (matches.Length != 1 || DocumentRevision.Compute(matches[0].Content) != hit.Revision)
                return true;
        }
        return false;
    }

    private void ObserveSnapshotState(bool hybrid, SnapshotState state)
    {
        // A success for one source is not proof of the complete result set, and must
        // not erase a mismatch or failed observation of another.
        if (state > (hybrid ? _hybridSnapshotState : _ftsSnapshotState))
            SetSnapshotState(hybrid, state);
    }

    /// <summary>Checks historical search evidence against an existing explicit scan handoff without rerunning a query.</summary>
    internal void ObserveSearchScan(SourceScanPresentation result)
    {
        if (!(result.AllowCancelledToken
                ? result.OperationSession is null || _operations.CanApply(result.OperationSession, result.OperationSession.Token)
                : _operations.CanApply(result.OperationSession, result.OperationToken))) return;
        foreach (var observation in new[] { _ftsObservation, _hybridObservation })
        {
            if (observation is null || !IsSearchSnapshotCurrent(observation) ||
                !ReferenceEquals(result.Store, observation.Scope.Session) || result.WorkspaceEpoch != observation.Scope.WorkspaceEpoch ||
                observation.Sources.SingleOrDefault(source => source.Grant.SourceId == result.SourceId) is not { } matched ||
                result.SourceEpoch != matched.SourceEpoch || !IsBoundSearchScan(observation, matched, result.Scan)) continue;
            if (MismatchedRevision(matched, result.Scan))
                ObserveSnapshotState(observation.Hybrid, SnapshotState.RevisionMismatch);
        }
    }

    private void CheckFtsSnapshotScope()
    {
        if (_ftsObservation is not { } observation || IsSearchSnapshotCurrent(observation)) return;
        StopSearchSnapshotObservation(hybrid: false);
        ObserveSnapshotState(hybrid: false, SnapshotState.Unconfirmed);
    }

    private void StopSearchSnapshotObservation(bool hybrid, bool resetNotice = false)
    {
        var observation = hybrid ? _hybridObservation : _ftsObservation;
        if (hybrid) _hybridObservation = null;
        else _ftsObservation = null;
        if (observation is not null)
            foreach (var unsubscribe in observation.Unsubscribe) unsubscribe();
        if (resetNotice) SetSnapshotState(hybrid, SnapshotState.None);
    }
}
