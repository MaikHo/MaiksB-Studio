using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class DocumentViewModel
{
    private readonly OpenMarkdownEditSnapshot? _editOpen;
    private MarkdownDraftViewModel? _editorDraft;
    private Func<bool>? _editorOwnerCurrent;
    private Action? _stopEditorReconciliation;
    private Func<bool>? _retryEditorReconciliation;

    /// <summary>Locally scoped editing is opt-in and only offered for a currently opened writable Markdown source.</summary>
    public bool CanOpenEditorDraft => _editorDraft is not null || (_editOpen is not null && !_operations.IsBusy &&
        _operations.IsActive && CaptureEditorTarget() is not null);
    internal bool HasEditorDraft => _editorDraft is not null;
    /// <summary>Localized label for the explicitly opened in-memory editor.</summary>
    public string OpenEditorLabel => _editorDraft is not null
        ? (_presentation.Language == UiLanguage.Deutsch ? "Entwurf wieder anzeigen" : "Show draft again")
        : (_presentation.Language == UiLanguage.Deutsch ? "Markdown-Entwurf öffnen" : "Open Markdown draft");
    internal UiLanguage EditorLanguage => _presentation.Language;

    internal async Task<MarkdownDraftViewModel?> OpenEditorDraftAsync(CancellationToken cancellationToken = default)
    {
        if (_editorDraft is { } existing) { RefreshEditorAuthority(); return existing; }
        if (!CanOpenEditorDraft || _editOpen is null) return null;
        var capture = CaptureEditorTarget();
        if (capture is null) return null;
        MarkdownDraftViewModel? draft = null;
        await _operations.RunAsync(async (token, operation) =>
        {
            bool OwnerCurrent() => _presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) &&
                _presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, capture.Grant.SourceId,
                    capture.SourceEpoch, requireVisible: true) && !EditorDisposed(capture.Resources) &&
                _presentation.CaptureOpenScope([capture.Grant.SourceId]) is [var visible] && visible == capture.Grant;
            var opened = await _editOpen.ExecuteAsync(capture.Session, capture.Session.Id, capture.Identity,
                capture.Grant, capture.Scope, true, () => OwnerCurrent() && _operations.CanApply(operation, token), token)
                .ConfigureAwait(false);
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (opened.Snapshot is not { } snapshot || !_operations.CanApply(operation, token) || !OwnerCurrent() ||
                    _currentOpenedIdentity != capture.Identity || _editorDraft is not null) return;
                _editorOwnerCurrent = () => OwnerCurrent() && _operations.IsActive && _currentOpenedIdentity == capture.Identity;
                draft = new MarkdownDraftViewModel(snapshot, _presentation.Language, () => _editorOwnerCurrent?.Invoke() == true);
                _editorDraft = draft;
                ObserveDraftReconciliation(draft, capture);
                this.RaisePropertyChanged(nameof(CanOpenEditorDraft));
                this.RaisePropertyChanged(nameof(OpenEditorLabel));
            });
        }, cancellationToken, (_, _, _) => { });
        return draft;
    }

    private void ObserveDraftReconciliation(MarkdownDraftViewModel draft, EditorTarget capture)
    {
        if (_presentation.ReconcilerForCurrentOwner(capture.Resources, capture.Grant) is not
            ISourceReconciliationNotifications notifications)
        {
            draft.ObserveReconciliation(null, false);
            return;
        }
        long minimumGeneration = long.MaxValue;
        long lastSeenGeneration = -1;
        void Observe(BackgroundReconciliationNotice notice)
        {
            var requestedGeneration = notice.RequestedGeneration;
            var result = notice.Result;
            // Derive only safe metadata on the watcher thread. No document text is queued to the UI.
            var scan = result.Scan;
            var confirmed = result.Disposition == SourceReconciliationDisposition.Indexed &&
                scan is { Status: ScanStatus.Complete, Grant: { } grant, SourcePath: { } root } &&
                grant == capture.Grant && scan.WorkspaceId == capture.Session.Id &&
                SourcePathRules.SamePath(root, capture.Grant.Root);
            var difference = confirmed ? SourceRevisionObservation.Observe(capture.Identity, scan!)?.Kind : null;
            var inventory = confirmed ? CaptureProjectionInventory(scan!, CancellationToken.None) : null;
            _uiDispatcher.Post(() =>
            {
                if (requestedGeneration < minimumGeneration || requestedGeneration < lastSeenGeneration ||
                    !ReferenceEquals(draft, _editorDraft) || draft.Snapshot?.Identity != capture.Identity || _editorOwnerCurrent?.Invoke() != true ||
                    !ReferenceEquals(_presentation.ReconcilerForCurrentOwner(capture.Resources, capture.Grant), notifications))
                    return;
                lastSeenGeneration = requestedGeneration;
                if (_impactRequest is not null && confirmed) _impactPendingInventory = inventory;
                var impactChanged = _impactPreviewInventory is { } previous &&
                    (inventory is null || !previous.SequenceEqual(inventory));
                if (impactChanged || difference is not null || !confirmed) _impactPreviewInventory = null;
                draft.ObserveReconciliation(difference, confirmed, impactChanged, completesRetry: true);
            });
        }
        notifications.BackgroundReconciled += Observe;
        _stopEditorReconciliation = () => notifications.BackgroundReconciled -= Observe;
        _retryEditorReconciliation = () =>
        {
            if (!ReferenceEquals(_presentation.ReconcilerForCurrentOwner(capture.Resources, capture.Grant), notifications) ||
                notifications.RequestCatchUp() is not { } requested) return false;
            // Old already queued observations cannot acknowledge the new explicit request.
            minimumGeneration = Math.Max(minimumGeneration, requested);
            draft.MarkReconciliationRequested();
            return true;
        };
        if (notifications.RequestCatchUp() is { } generation)
            minimumGeneration = generation;
        else
        {
            StopDraftReconciliation();
            draft.ObserveReconciliation(null, false);
        }
    }

    private void StopDraftReconciliation()
    {
        _stopEditorReconciliation?.Invoke();
        _stopEditorReconciliation = null;
        _retryEditorReconciliation = null;
        _impactPreviewInventory = null;
        _impactPendingInventory = null;
        _impactRequest = null;
        _impactMoveProposal = null;
        _impactDeleteEpoch = null;
    }

    internal bool RetryDraftReconciliation(MarkdownDraftViewModel draft) =>
        _uiDispatcher.CheckAccess() && CanReadCurrentDraft(draft) && draft.ReconciliationUnconfirmed &&
        !draft.ReconciliationRetryPending && _retryEditorReconciliation?.Invoke() == true;

    internal bool CanCheckEditorOriginal(MarkdownDraftViewModel draft) =>
        _editOpen is not null && CanReadCurrentDraft(draft);

    // Check precisely the originally opened bytes and observed native identity, not the current
    // draft or FTS revision alone. This is a read-only observation, never admission to write.
    internal async Task<MarkdownSavePreparationDisposition> CheckEditorOriginalAsync(MarkdownDraftViewModel draft,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return MarkdownSavePreparationDisposition.Cancelled;
        if (!_uiDispatcher.CheckAccess() || !CanCheckEditorOriginal(draft) || _editOpen is null ||
            draft.Snapshot is not { } original || CaptureEditorTarget() is not { } target ||
            target.Grant != original.Grant || target.Identity != original.Identity)
            return MarkdownSavePreparationDisposition.NotAuthorized;
        var disposition = MarkdownSavePreparationDisposition.Cancelled;
        await _operations.RunAsync(async (token, operation) =>
        {
            bool Current() => ReferenceEquals(draft, _editorDraft) && draft.IsAuthorized &&
                _editorOwnerCurrent?.Invoke() == true && _operations.CanApply(operation, token);
            // Passing the opened content, not the editable buffer, intentionally requests
            // only the existing exact-original preflight; it cannot prepare different bytes.
            var result = await new PrepareMarkdownSave(_editOpen).ExecuteAsync(target.Session,
                target.Session.Id, original, target.Scope, original.Content, true, Current, token)
                .ConfigureAwait(false);
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (!Current()) return;
                disposition = result.Disposition;
                if (disposition == MarkdownSavePreparationDisposition.Conflict)
                {
                    _impactPreviewInventory = null;
                    draft.ObserveOriginalCheckConflict();
                }
            });
        }, cancellationToken, (_, _, _) => disposition = MarkdownSavePreparationDisposition.Unavailable);
        if (!ReferenceEquals(draft, _editorDraft) || !draft.IsAuthorized || _editorOwnerCurrent?.Invoke() != true)
            return MarkdownSavePreparationDisposition.NotAuthorized;
        return cancellationToken.IsCancellationRequested ? MarkdownSavePreparationDisposition.Cancelled : disposition;
    }

    internal bool CanSaveEditorOriginal(MarkdownDraftViewModel draft) =>
        _editOpen is not null && CanReadCurrentDraft(draft) && draft.IsDirty &&
        draft.ObservedConflict is null && draft.Snapshot?.NativeIdentity is not null &&
        !OperatingSystem.IsWindows() && _presentation.CaptureOwner().Session is IWorkspaceMarkdownOriginalSaveStore;

    internal async Task<MarkdownOriginalSaveResult> SaveEditorOriginalAsync(MarkdownDraftViewModel draft,
        CancellationToken cancellationToken = default)
    {
        if (!CanSaveEditorOriginal(draft) || _editOpen is null || draft.Snapshot is not { } original ||
            CaptureEditorTarget() is not { } target || target.Identity != original.Identity ||
            target.Grant != original.Grant || target.Session is not IWorkspaceMarkdownOriginalSaveStore store)
            return new(MarkdownOriginalSaveStatus.NotAuthorized);
        var text = draft.Source;
        var result = new MarkdownOriginalSaveResult(MarkdownOriginalSaveStatus.Cancelled);
        draft.SetSaveRunning(true);
        try
        {
            await _operations.RunAsync(async (token, operation) =>
            {
                bool CurrentOwner() => _presentation.IsCurrent(target.Session, target.WorkspaceEpoch) &&
                    _presentation.IsSourceProjectionCurrent(target.Resources, target.Session, target.Grant.SourceId,
                        target.SourceEpoch, requireVisible: true) && !EditorDisposed(target.Resources) &&
                    _presentation.CaptureOpenScope([target.Grant.SourceId]) is [var visible] && visible == target.Grant &&
                    _operations.IsActive;
                bool Current() => ReferenceEquals(draft, _editorDraft) && draft.IsAuthorized &&
                    _editorOwnerCurrent?.Invoke() == true && _operations.CanApply(operation, token);
                result = await new SaveMarkdownOriginal(new PrepareMarkdownSave(_editOpen)).ExecuteAsync(target.Session,
                    store, original, target.Scope, text, true, Current, token).ConfigureAwait(false);
                var outcome = result;
                await _uiDispatcher.InvokeAsync(() =>
                {
                    if (!Current()) return;
                    if (outcome.Status == MarkdownOriginalSaveStatus.Saved && outcome.ConfirmedSnapshot is { } saved)
                    {
                        StopDraftReconciliation();
                        StopDocumentProjectionObservation();
                        var freshnessChanged = _freshness is not null;
                        _freshness = null;
                        WithdrawLinkProjection(freshnessChanged);
                        _browser?.InvalidateDocumentNavigation();
                        Interlocked.Increment(ref _openHitRequestGeneration);
                        _openHitRequestSourceId = null;
                        _currentOpenedIdentity = saved.Identity;
                        _editorOwnerCurrent = () => CurrentOwner() && _currentOpenedIdentity == saved.Identity;
                        draft.AcceptSavedSnapshot(saved);
                        this.RaiseAndSetIfChanged(ref _selectedDocument,
                            new MarkdownDocument(saved.Identity.RelativePath, (saved.HasUtf8Bom ? "\uFEFF" : "") + saved.Content),
                            nameof(SelectedDocument));
                        _bookmarks?.SetCurrentDocument(saved.Identity);
                        ObserveDraftReconciliation(draft, target with { Identity = saved.Identity });
                    }
                    else if (outcome.Status is MarkdownOriginalSaveStatus.Conflict or MarkdownOriginalSaveStatus.ConflictAfterExchange
                        or MarkdownOriginalSaveStatus.OutcomeUnknown)
                    {
                        draft.ObserveOriginalCheckConflict();
                        WithdrawLinkProjection(false);
                        _impactPreviewInventory = null;
                        if (outcome.RecoveryEntry is not null) _retryEditorReconciliation?.Invoke();
                    }
                });
            }, cancellationToken, (_, _, _) => { if (result.RecoveryEntry is null) result = new(MarkdownOriginalSaveStatus.Failed); });
            return result;
        }
        finally { draft.SetSaveRunning(false); }
    }

    internal bool CanMoveEditorOriginal(MarkdownDraftViewModel draft, long epoch, string destination) =>
        !OperatingSystem.IsWindows() && !draft.IsDirty && draft.ObservedConflict is null &&
        draft.Snapshot?.NativeIdentity is not null && _impactPreviewInventory is not null &&
        _impactMoveProposal == (epoch, destination) && CanPublishImpact(draft, epoch) &&
        _presentation.CaptureOwner().Session is IWorkspaceMarkdownSourceMoveStore;

    internal async Task<MarkdownSourceMoveStatus> MoveEditorOriginalAsync(MarkdownDraftViewModel draft,
        long epoch, string destination, CancellationToken cancellationToken = default)
    {
        if (!CanMoveEditorOriginal(draft, epoch, destination) || draft.Snapshot is not { } original ||
            CaptureEditorTarget() is not { } target || target.Session is not IWorkspaceMarkdownSourceMoveStore store)
            return MarkdownSourceMoveStatus.NotAuthorized;
        var result = MarkdownSourceMoveStatus.Cancelled;
        draft.SetSaveRunning(true);
        try
        {
            await _operations.RunAsync(async (token, operation) =>
            {
                bool OwnerCurrent() => ReferenceEquals(draft, _editorDraft) && draft.IsAuthorized &&
                    _editorOwnerCurrent?.Invoke() == true && _operations.CanApply(operation, token);
                bool Current() => OwnerCurrent() && !draft.IsDirty && draft.ImpactEpoch == epoch &&
                    _impactPreviewInventory is not null && _impactMoveProposal == (epoch, destination);
                result = await new MoveMarkdownSourceFile().ExecuteAsync(target.Session, store, original,
                    destination, true, Current, token).ConfigureAwait(false);
                var outcome = result;
                await _uiDispatcher.InvokeAsync(() =>
                {
                    if (!OwnerCurrent()) return;
                    _impactMoveProposal = null;
                    _impactPreviewInventory = null;
                    if (outcome is MarkdownSourceMoveStatus.Moved or MarkdownSourceMoveStatus.OutcomeUnknown)
                    {
                        InvalidateAfterSourceMutation(draft, target.Grant);
                    }
                    else if (outcome == MarkdownSourceMoveStatus.Conflict)
                        draft.ObserveOriginalCheckConflict();
                });
            }, cancellationToken, (_, _, _) => { if (result != MarkdownSourceMoveStatus.Moved && result != MarkdownSourceMoveStatus.OutcomeUnknown) result = MarkdownSourceMoveStatus.Failed; });
            return result;
        }
        finally { draft.SetSaveRunning(false); }
    }

    private void InvalidateAfterSourceMutation(MarkdownDraftViewModel draft, SourceGrant grant)
    {
        StopDocumentProjectionObservation();
        var freshnessChanged = _freshness is not null;
        _freshness = null;
        WithdrawLinkProjection(freshnessChanged);
        _browser?.InvalidateDocumentNavigation();
        _browser?.RequestRefreshAfterMutation(grant);
        Interlocked.Increment(ref _openHitRequestGeneration);
        _openHitRequestSourceId = null;
        _bookmarks?.SetCurrentDocument(null);
        // Keep the clean old draft as a frozen snapshot. Never silently redirect any reference.
        draft.ObserveOriginalCheckConflict();
        draft.Freeze();
        _retryEditorReconciliation?.Invoke();
    }

    internal bool CanDeleteEditorOriginal(MarkdownDraftViewModel draft, long epoch) =>
        !OperatingSystem.IsWindows() && !draft.IsDirty && draft.ObservedConflict is null &&
        draft.Snapshot?.NativeIdentity is not null && _impactPreviewInventory is not null &&
        _impactDeleteEpoch == epoch && CanPublishImpact(draft, epoch) &&
        _presentation.CaptureOwner().Session is IWorkspaceMarkdownSourceDeleteStore;

    internal async Task<MarkdownSourceDeleteResult> DeleteEditorOriginalAsync(MarkdownDraftViewModel draft,
        long epoch, CancellationToken cancellationToken = default)
    {
        if (!CanDeleteEditorOriginal(draft, epoch) || draft.Snapshot is not { } original ||
            CaptureEditorTarget() is not { } target || target.Session is not IWorkspaceMarkdownSourceDeleteStore store)
            return new(MarkdownSourceDeleteStatus.NotAuthorized);
        var result = new MarkdownSourceDeleteResult(MarkdownSourceDeleteStatus.Cancelled);
        draft.SetSaveRunning(true);
        try
        {
            await _operations.RunAsync(async (token, operation) =>
            {
                bool OwnerCurrent() => ReferenceEquals(draft, _editorDraft) && draft.IsAuthorized &&
                    _editorOwnerCurrent?.Invoke() == true && _operations.CanApply(operation, token);
                bool Current() => OwnerCurrent() && !draft.IsDirty && draft.ImpactEpoch == epoch &&
                    _impactPreviewInventory is not null && _impactDeleteEpoch == epoch;
                result = await new DeleteMarkdownSourceFile().ExecuteAsync(target.Session, store, original,
                    true, Current, token).ConfigureAwait(false);
                var outcome = result;
                await _uiDispatcher.InvokeAsync(() =>
                {
                    if (!OwnerCurrent()) return;
                    _impactDeleteEpoch = null;
                    _impactMoveProposal = null;
                    _impactPreviewInventory = null;
                    if (outcome.Status is MarkdownSourceDeleteStatus.Removed or MarkdownSourceDeleteStatus.OutcomeUnknown)
                        InvalidateAfterSourceMutation(draft, target.Grant);
                    else if (outcome.Status == MarkdownSourceDeleteStatus.Conflict)
                        draft.ObserveOriginalCheckConflict();
                });
            }, cancellationToken, (_, _, _) => { if (result.RecoveryEntry is null) result = new(MarkdownSourceDeleteStatus.Failed); });
            return result;
        }
        finally { draft.SetSaveRunning(false); }
    }

    internal bool CanExportEditorCopy(MarkdownDraftViewModel draft) => CanReadCurrentDraft(draft);

    private bool CanReadCurrentDraft(MarkdownDraftViewModel draft) =>
        ReferenceEquals(draft, _editorDraft) && draft.IsAuthorized && draft.Snapshot is not null &&
        _editorOwnerCurrent?.Invoke() == true && _operations.IsActive && !_operations.IsBusy;

    internal async Task<MarkdownDraftCopyStatus> ExportEditorCopyAsync(MarkdownDraftViewModel draft,
        string destination, CancellationToken cancellationToken = default)
    {
        if (!CanExportEditorCopy(draft) || draft.Snapshot is not { } snapshot)
            return MarkdownDraftCopyStatus.NotAuthorized;
        var capture = _presentation.CaptureOwner();
        if (capture.Session is null || capture.Session is not IWorkspaceMarkdownDraftCopyStore store ||
            capture.Session.Id != snapshot.Identity.WorkspaceId)
            return MarkdownDraftCopyStatus.NotAuthorized;
        var source = draft.Source;
        var result = MarkdownDraftCopyStatus.NotAuthorized;
        await _operations.RunAsync(async (token, operation) =>
        {
            bool Current() => ReferenceEquals(draft, _editorDraft) && draft.IsAuthorized &&
                _editorOwnerCurrent?.Invoke() == true && _operations.CanApply(operation, token);
            result = await new ExportMarkdownDraftCopy().ExecuteAsync(capture.Session, store, snapshot, source,
                destination, true, Current, token).ConfigureAwait(false);
        }, cancellationToken, (_, _, _) => { result = MarkdownDraftCopyStatus.Failed; });
        // The copy is not the original. Never reset dirty state or silently discard the draft here.
        return result;
    }

    private static bool EditorDisposed(IWorkspaceResources resources) => resources.IsDisposed ||
        resources is IWorkspaceRetirementState { IsRetired: true };

    internal bool ReleaseEditorDraft(MarkdownDraftViewModel draft, bool explicitlyDiscarded)
    {
        if (!ReferenceEquals(draft, _editorDraft) || (draft.IsDirty && !explicitlyDiscarded)) return false;
        StopDraftReconciliation();
        _editorDraft.InvalidateAuthority();
        _editorDraft = null;
        _editorOwnerCurrent = null;
        this.RaisePropertyChanged(nameof(CanOpenEditorDraft));
        this.RaisePropertyChanged(nameof(OpenEditorLabel));
        return true;
    }

    private void RefreshEditorAuthority()
    {
        if (_editorOwnerCurrent?.Invoke() == false) InvalidateEditorDraft();
        this.RaisePropertyChanged(nameof(CanOpenEditorDraft));
    }

    private void InvalidateEditorDraft()
    {
        // A retained dirty buffer is no longer visible or editable after its owner changed. Never silently discard it.
        StopDraftReconciliation();
        _editorDraft?.InvalidateAuthority();
        this.RaisePropertyChanged(nameof(CanOpenEditorDraft));
    }

    private EditorTarget? CaptureEditorTarget()
    {
        var identity = _currentOpenedIdentity;
        if (identity is null || _selectedDocument is null || !MarkdownEditPathPolicy.IsAllowed(identity.RelativePath)) return null;
        var capture = _presentation.CaptureOwner();
        if (capture.Session is null || capture.Resources is null || capture.Session.Id != identity.WorkspaceId ||
            !ReferenceEquals(capture.Resources.Session, capture.Session) || EditorDisposed(capture.Resources)) return null;
        var scope = _presentation.CaptureOpenScope([identity.SourceId]);
        if (scope is not [var grant] || !grant.PermitsExplicitWrite ||
            !MarkdownEditPathPolicy.IsAllowedRoot(grant.Root)) return null;
        var epoch = _presentation.SourceEpoch(identity.SourceId);
        if (!_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, identity.SourceId, epoch, true)) return null;
        return new(capture.Session, capture.Resources, capture.WorkspaceEpoch, epoch, identity, grant, scope);
    }

    private sealed record EditorTarget(IWorkspaceSession Session, IWorkspaceResources Resources, int WorkspaceEpoch,
        int SourceEpoch, OpenedSourceDocumentIdentity Identity, SourceGrant Grant, SourceGrant[] Scope);
}
