using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.ViewModels;

public sealed partial class DocumentViewModel
{
    internal bool CanPublishImpact(MarkdownDraftViewModel draft, long epoch) =>
        _uiDispatcher.CheckAccess() && draft.ImpactEpoch == epoch && CanReadCurrentDraft(draft) &&
        CaptureEditorTarget() is { } target && draft.Snapshot is { } original &&
        original.Grant == target.Grant && original.Identity == target.Identity;

    internal async Task<MarkdownFileImpactResult?> InspectImpactAsync(MarkdownDraftViewModel draft,
        MarkdownFileImpactKind kind, string? destination, CancellationToken cancellationToken,
        string? directory = null)
    {
        if (cancellationToken.IsCancellationRequested || _editOpen is null || !CanReadCurrentDraft(draft) ||
            draft.Snapshot is not { } original || CaptureEditorTarget() is not { } target ||
            original.Grant != target.Grant || original.Identity != target.Identity ||
            !WorkspaceId.TryParse(target.Session.Id, out var workspace)) return null;

        var id = target.Identity;
        var epoch = draft.ImpactEpoch;
        var dirty = draft.IsDirty;
        var source = draft.Source;
        bool Current() => draft.ImpactEpoch == epoch && ReferenceEquals(draft, _editorDraft) && draft.IsAuthorized &&
            _editorOwnerCurrent?.Invoke() == true && ReferenceEquals(source, draft.Source) &&
            !cancellationToken.IsCancellationRequested;

        MarkdownFileImpactResult? result = null;
        await _operations.RunAsync(async (token, operation) =>
        {
            bool Active() => Current() && _operations.CanApply(operation, token);
            async Task<bool> UnchangedAsync()
            {
                if (!Active()) return false;
                var read = await _editOpen.ExecuteAsync(target.Session, target.Session.Id, id, target.Grant,
                    target.Scope, true, Active, token).ConfigureAwait(false);
                return Active() && read.Snapshot is { } snapshot && snapshot.ByteRevision == original.ByteRevision &&
                    snapshot.NativeIdentity == original.NativeIdentity && snapshot.Identity == id;
            }

            if (!await UnchangedAsync().ConfigureAwait(false)) return;
            var hit = new SearchHit(id.WorkspaceId, id.SourceId, id.RelativePath, id.Revision, string.Empty);
            var opened = await _openSearchHit.ExecuteAsync(target.Session, id.WorkspaceId, hit, target.Scope, token)
                .ConfigureAwait(false);
            if (!Active() || opened.OpenedDocumentIdentity != id || opened.Grant != target.Grant) return;
            var bookmarks = await new BookmarkOperations().ListAsync(workspace, target.Session, token).ConfigureAwait(false);
            if (!Active() || bookmarks.Status != BookmarkListStatus.Listed) return;
            IReadOnlyList<BookmarkReference>? references = null;
            try
            {
                var notes = target.Session.Notes;
                if (notes.WorkspaceId == id.WorkspaceId)
                    references = await notes.ReadNoteReferencesAsync(token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is WorkspacePersistenceException or NotSupportedException)
            {
                // Keep other categories available and report unknown note coverage.
            }
            if (!Active()) return;
            var preview = await Task.Run(() => MarkdownFileImpactPreview.Analyze(opened, id.WorkspaceId,
                target.Grant, kind, destination, bookmarks.Bookmarks, dirty, token, directory, references), token).ConfigureAwait(false);
            if (!await UnchangedAsync().ConfigureAwait(false)) return;
            await _uiDispatcher.InvokeAsync(() => { if (Active()) result = preview; });
        }, cancellationToken, (_, _, _) => result = null);
        return Current() ? result : null;
    }
}
