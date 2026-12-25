using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.ViewModels;

/// <summary>Window-local hit identity and authority, not reopened document text.</summary>
internal sealed record SelectedHitChatItem(SearchHit Hit, IWorkspaceSession Session,
    IWorkspaceResources Resources, int WorkspaceEpoch, int SourceEpoch, SourceGrant Grant);

/// <summary>Immutable explicitly collected context; the last item is the current selection anchor.</summary>
internal sealed record SelectedHitChatSelection(IReadOnlyList<SelectedHitChatItem> Items)
{
    internal SelectedHitChatItem Anchor => Items[^1];
}

/// <summary>Connects deliberate desktop selections to the existing bounded Core use case.</summary>
internal sealed class SelectedHitChatHost(SearchViewModel search, WorkspacePresentationContext presentation,
    WorkspaceOperationLifecycle operations, BuildSelectedRetrievalContext build, IUiDispatcher dispatcher,
    DocumentViewModel document)
{
    internal SelectedHitChatSelection? Capture(SelectedHitChatSelection? previous = null)
    {
        if (!dispatcher.CheckAccess() || !operations.IsActive || operations.IsBusy ||
            search.SelectedHit is not { } hit || !search.Results.Any(h => ReferenceEquals(h, hit)) || !search.IsSelected(hit)) return null;
        var owner = presentation.CaptureOwner();
        if (owner.Session is null || owner.Resources is null || owner.Session.Id != hit.WorkspaceId) return null;
        var grants = search.CaptureOpenScope().Where(g => g.SourceId == hit.SourceId).Take(2).ToArray();
        if (grants.Length != 1) return null;
        var item = new SelectedHitChatItem(hit, owner.Session, owner.Resources, owner.WorkspaceEpoch,
            presentation.SourceEpoch(hit.SourceId), grants[0]);
        if (previous is not null && (previous.Items.Count >= BuildSelectedRetrievalContext.MaximumSelections ||
            !previous.Items.All(IsItemCurrent) || previous.Items.Any(x => x.Hit.SourceId == hit.SourceId &&
                x.Hit.RelativePath == hit.RelativePath))) return null;
        var items = previous is null ? new[] { item } : previous.Items.Append(item).ToArray();
        var selection = new SelectedHitChatSelection(Array.AsReadOnly(items));
        return IsCurrent(selection) ? selection : null;
    }

    private bool IsItemCurrent(SelectedHitChatItem item) =>
        !item.Resources.IsDisposed &&
        (item.Resources is not IWorkspaceRetirementState retirement || !retirement.IsRetired) &&
        presentation.IsCurrent(item.Session, item.WorkspaceEpoch) &&
        presentation.IsSourceProjectionCurrent(item.Resources, item.Session, item.Hit.SourceId,
            item.SourceEpoch, requireVisible: true) &&
        search.Results.Any(h => ReferenceEquals(h, item.Hit)) &&
        search.CaptureOpenScope().Count(g => g == item.Grant) == 1;

    internal bool IsCurrent(SelectedHitChatSelection selection) => dispatcher.CheckAccess() &&
        operations.IsActive &&
        selection.Items.Count is > 0 and <= BuildSelectedRetrievalContext.MaximumSelections &&
        search.IsSelected(selection.Anchor.Hit) && ReferenceEquals(search.SelectedHit, selection.Anchor.Hit) &&
        selection.Items.All(i => ReferenceEquals(i.Session, selection.Anchor.Session) &&
            ReferenceEquals(i.Resources, selection.Anchor.Resources) && IsItemCurrent(i));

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
            var grants = selection.Items.Select(i => i.Grant).Distinct().ToArray();
            result = await generate.ExecuteAsync(selection.Anchor.Session, selection.Anchor.Hit.WorkspaceId,
                selection.Items.Select(i => i.Hit).ToArray(), grants, providerId, modelId, question, ct);
            if (result?.Status == SelectedAnswerStatus.Ready)
            {
                var current = await selection.Anchor.Session.GetSourceGrantsAsync(selection.Anchor.Hit.WorkspaceId, ct);
                if (grants.Any(grant => current.Count(g => g.SourceId == grant.SourceId) != 1 || !current.Contains(grant)))
                    result = null;
            }
            if (ct.IsCancellationRequested || !IsCurrent(selection) || !isCurrentSend()) result = null;
        }, token, (_, _, _) => result = null));
        await operation.ConfigureAwait(false);
        return result;
    }

    internal async Task<bool> OpenReferenceAsync(SelectedHitChatSelection selection, RetrievalProvenance provenance, CancellationToken token)
    {
        var opened = false;
        var operation = await dispatcher.InvokeAsync(() => operations.RunAsync(async (ct, _) =>
        {
            if (!IsCurrent(selection)) return;
            var matches = selection.Items.Where(i => Matches(i.Hit, provenance)).Take(2).ToArray();
            if (matches.Length != 1) return;
            opened = await document.OpenReferencedSearchHitAsync(matches[0].Hit, ct, () => IsCurrent(selection));
            if (ct.IsCancellationRequested || !IsCurrent(selection)) opened = false;
        }, token, (_, _, _) => opened = false));
        await operation.ConfigureAwait(false);
        return opened && !token.IsCancellationRequested;
    }

    private static bool Matches(SearchHit hit, RetrievalProvenance provenance) =>
        SourceDocumentPathRules.TryCanonicalizeNativeScanPath(hit.RelativePath, out var path) &&
        provenance == new RetrievalProvenance(hit.WorkspaceId, hit.SourceId, path, hit.Revision);

    private sealed class SelectionApproval(SelectedHitChatSelection selection, string provider, string model,
        IUiDispatcher dispatcher, Func<bool> isCurrent) : ISelectedContextTransferApproval
    {
        public async ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            var allowed = await dispatcher.InvokeAsync(() =>
                !cancellationToken.IsCancellationRequested && isCurrent() &&
                context.WorkspaceId == selection.Anchor.Hit.WorkspaceId && context.ProviderId == provider &&
                context.ModelId == model && context.Sources.Count == selection.Items.Count &&
                selection.Items.Select((item, index) => Matches(item.Hit, context.Sources[index])).All(match => match));
            return allowed ? SelectedContextTransferApprovalDecision.Allow : SelectedContextTransferApprovalDecision.Deny;
        }
    }
}
