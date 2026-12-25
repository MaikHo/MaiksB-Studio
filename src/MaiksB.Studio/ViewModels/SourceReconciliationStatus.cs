using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SourceManagerViewModel
{
    private enum BackgroundIndexState { Unknown, Unavailable, Unconfirmed, Confirmed }
    private BackgroundIndexState _backgroundIndexState;
    private bool _backgroundObservationActive;
    private Action? _releaseBackgroundObservation;
    private long _backgroundObservationGeneration;

    /// <summary>Last observed background reconciliation for the selected source, not a live freshness guarantee.</summary>
    public string BackgroundIndexStatus => SelectedSource is null ? string.Empty : _backgroundIndexState switch
    {
        BackgroundIndexState.Confirmed => German
            ? "Letzter Hintergrundabgleich bestätigt (keine Live-Aktualitätsgarantie)."
            : "Last background reconciliation confirmed (not a live freshness guarantee).",
        BackgroundIndexState.Unconfirmed => German
            ? "Letzter Hintergrundabgleich nicht bestätigt. Neuer Abgleich möglich; Suchstand kann veraltet sein."
            : "Last background reconciliation unconfirmed. Reconcile again; search data may be stale.",
        BackgroundIndexState.Unavailable => German
            ? "Hintergrundabgleich für diese Quelle nicht verfügbar."
            : "Background reconciliation unavailable for this source.",
        _ => German ? "Noch kein Hintergrundabgleich seit Auswahl bestätigt."
            : "No background reconciliation confirmed since selection."
    };

    private void BindSelectedReconciliation()
    {
        ReleaseSelectedReconciliation();
        if (!_backgroundObservationActive || SelectedSource is not { IsEnabled: true } grant) return;
        var owner = _workspace.CaptureOwner();
        var sourceEpoch = _workspace.SourceEpoch(grant.SourceId);
        if (owner.Session is not { } session || owner.Resources is not { } resources ||
            !_workspace.IsSourceProjectionCurrent(resources, session, grant.SourceId, sourceEpoch, true) ||
            _workspace.ReconcilerForCurrentOwner(resources, grant) is not ISourceReconciliationNotifications notifications)
        {
            SetBackgroundIndexState(BackgroundIndexState.Unavailable);
            return;
        }

        // Do not start a second scan just to display a status. Watch the existing, owned reconciler.
        var generation = _backgroundObservationGeneration;
        void Observe(BackgroundReconciliationNotice notice)
        {
            var result = notice.Result;
            var scan = result.Scan;
            var confirmed = result.Disposition == SourceReconciliationDisposition.Indexed &&
                scan is { Status: ScanStatus.Complete, Grant: { } observed, SourcePath: { } root } &&
                observed == grant && scan.WorkspaceId == session.Id && SourcePathRules.SamePath(root, grant.Root);
            // Capture only the boolean on the UI queue, never a document or scan result.
            _dispatcher.Post(() =>
            {
                if (!_backgroundObservationActive || generation != _backgroundObservationGeneration ||
                    SelectedSource != grant || !_workspace.IsCurrent(session, owner.WorkspaceEpoch) ||
                    resources.IsDisposed || resources is IWorkspaceRetirementState { IsRetired: true } ||
                    !_workspace.IsSourceProjectionCurrent(resources, session, grant.SourceId, sourceEpoch, true) ||
                    !ReferenceEquals(_workspace.ReconcilerForCurrentOwner(resources, grant), notifications))
                    return;
                SetBackgroundIndexState(confirmed ? BackgroundIndexState.Confirmed : BackgroundIndexState.Unconfirmed);
            });
        }
        notifications.BackgroundReconciled += Observe;
        _releaseBackgroundObservation = () => notifications.BackgroundReconciled -= Observe;
    }

    private void ReleaseSelectedReconciliation(bool notify = true)
    {
        _backgroundObservationGeneration++;
        _releaseBackgroundObservation?.Invoke();
        _releaseBackgroundObservation = null;
        _backgroundIndexState = BackgroundIndexState.Unknown;
        if (notify) this.RaisePropertyChanged(nameof(BackgroundIndexStatus));
    }

    private void SetBackgroundIndexState(BackgroundIndexState state)
    {
        if (_backgroundIndexState == state) return;
        _backgroundIndexState = state;
        this.RaisePropertyChanged(nameof(BackgroundIndexStatus));
    }
}
