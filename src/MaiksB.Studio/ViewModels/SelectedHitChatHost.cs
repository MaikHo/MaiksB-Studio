using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.ViewModels;

/// <summary>Window-local selection; it contains identity and authority, not reopened document text.</summary>
internal sealed record SelectedHitChatSelection(SearchHit Hit, IWorkspaceSession Session,
    IWorkspaceResources Resources, int WorkspaceEpoch, int SourceEpoch, SourceGrant Grant);

/// <summary>Connects a deliberate desktop selection to the existing bounded Core use case.</summary>
internal sealed class SelectedHitChatHost(SearchViewModel search, WorkspacePresentationContext presentation,
    WorkspaceOperationLifecycle operations, BuildSelectedRetrievalContext build, IUiDispatcher dispatcher,
    DocumentViewModel document)
{
    internal SelectedHitChatSelection? Capture()
    {
        if (!dispatcher.CheckAccess() || !operations.IsActive || operations.IsBusy ||
            search.SelectedHit is not { } hit || !search.Results.Contains(hit) || !search.IsSelected(hit)) return null;
        var owner = presentation.CaptureOwner();
        if (owner.Session is null || owner.Resources is null || owner.Session.Id != hit.WorkspaceId) return null;
        var grants = search.CaptureOpenScope().Where(g => g.SourceId == hit.SourceId).Take(2).ToArray();
        if (grants.Length != 1) return null;
        var selection = new SelectedHitChatSelection(hit, owner.Session, owner.Resources, owner.WorkspaceEpoch,
            presentation.SourceEpoch(hit.SourceId), grants[0]);
        return IsCurrent(selection) ? selection : null;
    }

    internal bool IsCurrent(SelectedHitChatSelection selection) => dispatcher.CheckAccess() &&
        operations.IsActive && !selection.Resources.IsDisposed &&
        (selection.Resources is not IWorkspaceRetirementState retirement || !retirement.IsRetired) && presentation.IsCurrent(selection.Session, selection.WorkspaceEpoch) &&
        presentation.IsSourceProjectionCurrent(selection.Resources, selection.Session, selection.Hit.SourceId,
            selection.SourceEpoch, requireVisible: true) &&
        search.Results.Contains(selection.Hit) && search.IsSelected(selection.Hit) &&
        search.CaptureOpenScope().Count(g => g == selection.Grant) == 1;

    internal async Task<SelectedAnswerResult?> SendAsync(SelectedHitChatSelection selection,
        StreamTextModelRequest request, string providerId, string modelId, string question,
        Func<bool> isCurrentSend, CancellationToken token)
    {
        SelectedAnswerResult? result = null;
        var operation = await dispatcher.InvokeAsync(() => operations.RunAsync(async (ct, _) =>
        {
            if (!IsCurrent(selection) || !isCurrentSend()) return;
            var approval = new SelectionApproval(selection, providerId, modelId, dispatcher,
                () => IsCurrent(selection) && isCurrentSend());
            var generate = new GenerateAnswerFromSelectedContext(build, request, approval);
            result = await generate.ExecuteAsync(selection.Session, selection.Hit.WorkspaceId, [selection.Hit],
                [selection.Grant], providerId, modelId, question, ct);
            if (result?.Status == SelectedAnswerStatus.Ready)
            {
                var current = await selection.Session.GetSourceGrantsAsync(selection.Hit.WorkspaceId, ct);
                var matched = current.Where(grant => grant.SourceId == selection.Grant.SourceId).Take(2).ToArray();
                if (matched.Length != 1 || matched[0] != selection.Grant) result = null;
            }
            if (ct.IsCancellationRequested || !IsCurrent(selection) || !isCurrentSend()) result = null;
        }, token, (_, _, _) => result = null));
        await operation.ConfigureAwait(false);
        return result;
    }

    internal async Task<bool> OpenReferenceAsync(SelectedHitChatSelection selection, CancellationToken token)
    {
        var opened = false;
        var operation = await dispatcher.InvokeAsync(() => operations.RunAsync(async (ct, _) =>
        {
            if (!IsCurrent(selection)) return;
            opened = await document.OpenReferencedSearchHitAsync(selection.Hit, ct);
            if (ct.IsCancellationRequested || !IsCurrent(selection)) opened = false;
        }, token, (_, _, _) => opened = false));
        await operation.ConfigureAwait(false);
        return opened && !token.IsCancellationRequested;
    }

    private sealed class SelectionApproval(SelectedHitChatSelection selection, string provider, string model,
        IUiDispatcher dispatcher, Func<bool> isCurrent) : ISelectedContextTransferApproval
    {
        public async ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            // The click authorizes exactly the displayed hit/revision and explicit model route.
            // Re-evaluate the live window projection on its own thread just before Core's late grant readback.
            var allowed = await dispatcher.InvokeAsync(() =>
                !cancellationToken.IsCancellationRequested && isCurrent() &&
                context.WorkspaceId == selection.Hit.WorkspaceId && context.ProviderId == provider &&
                context.ModelId == model && context.Sources.Count == 1 &&
                SourceDocumentPathRules.TryCanonicalizeNativeScanPath(selection.Hit.RelativePath, out var path) &&
                context.Sources[0] == new RetrievalProvenance(selection.Hit.WorkspaceId,
                    selection.Hit.SourceId, path, selection.Hit.Revision));
            return allowed ? SelectedContextTransferApprovalDecision.Allow : SelectedContextTransferApprovalDecision.Deny;
        }
    }
}
