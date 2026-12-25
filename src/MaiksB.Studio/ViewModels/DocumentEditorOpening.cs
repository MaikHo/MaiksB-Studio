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
                draft = new MarkdownDraftViewModel(snapshot, _presentation.Language, _editorOwnerCurrent);
                _editorDraft = draft;
                this.RaisePropertyChanged(nameof(CanOpenEditorDraft));
                this.RaisePropertyChanged(nameof(OpenEditorLabel));
            });
        }, cancellationToken, (_, _, _) => { });
        return draft;
    }

    internal bool CanExportEditorCopy(MarkdownDraftViewModel draft) =>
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
        if (scope is not [var grant] || !grant.PermitsExplicitWrite) return null;
        var epoch = _presentation.SourceEpoch(identity.SourceId);
        if (!_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, identity.SourceId, epoch, true)) return null;
        return new(capture.Session, capture.Resources, capture.WorkspaceEpoch, epoch, identity, grant, scope);
    }

    private sealed record EditorTarget(IWorkspaceSession Session, IWorkspaceResources Resources, int WorkspaceEpoch,
        int SourceEpoch, OpenedSourceDocumentIdentity Identity, SourceGrant Grant, SourceGrant[] Scope);
}
