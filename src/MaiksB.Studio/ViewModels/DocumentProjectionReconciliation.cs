using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class DocumentViewModel
{
    private Action? _stopProjectionObservation;
    private long _projectionObservationEpoch;
    private bool _linkProjectionWithdrawn;

    /// <summary>Whether a later source observation withdrew the previously displayed link snapshot.</summary>
    public bool LinkProjectionWithdrawn => _linkProjectionWithdrawn;
    /// <summary>Explains the conservative withdrawal without asserting that the open text changed.</summary>
    public string LinkProjectionNotice => _linkProjectionWithdrawn
        ? (_presentation.Language == UiLanguage.Deutsch
            ? "Link- und Graph-Nachweise nicht mehr bestätigt. Dokument erneut öffnen."
            : "Link and graph evidence no longer confirmed. Reopen the document.")
        : string.Empty;

    private void SetLinkProjectionWithdrawn(bool value)
    {
        if (_linkProjectionWithdrawn == value) return;
        this.RaiseAndSetIfChanged(ref _linkProjectionWithdrawn, value, nameof(LinkProjectionWithdrawn));
        this.RaisePropertyChanged(nameof(LinkProjectionNotice));
    }

    private sealed record ProjectionRevision(string Path, string Revision);

    // Keep only sorted, bounded relative-path/revision metadata; no source text
    // is retained by the observer or posted in a UI callback.
    private static ProjectionRevision[] CaptureProjectionInventory(MarkdownScanResult scan, CancellationToken token)
    {
        var entries = new List<ProjectionRevision>(scan.Documents.Count);
        foreach (var document in scan.Documents)
        {
            token.ThrowIfCancellationRequested();
            entries.Add(new(document.RelativePath, DocumentRevision.Compute(document.Content)));
        }
        return entries.OrderBy(item => item.Path, StringComparer.Ordinal)
            .ThenBy(item => item.Revision, StringComparer.Ordinal).ToArray();
    }

    private void ObserveDocumentProjection(IWorkspaceSession session, IWorkspaceResources resources,
        int workspaceEpoch, int sourceEpoch, SourceGrant grant, OpenedSourceDocumentIdentity identity,
        ProjectionRevision[] inventory)
    {
        StopDocumentProjectionObservation();
        if (_presentation.ReconcilerForCurrentOwner(resources, grant) is not ISourceReconciliationNotifications notifications)
            return;

        var observerEpoch = _projectionObservationEpoch;
        long minimumGeneration = long.MaxValue;
        long lastSeenGeneration = -1;
        void Observe(BackgroundReconciliationNotice notice)
        {
            var generation = notice.RequestedGeneration;
            var result = notice.Result;
            var scan = result.Scan;
            var confirmed = result.Disposition == SourceReconciliationDisposition.Indexed;
            // Do not treat a claimed successful result with mismatched provenance as evidence.
            if (confirmed && (scan is not { Status: ScanStatus.Complete, Grant: { } observed, SourcePath: { } root } ||
                observed != grant || scan.WorkspaceId != session.Id || !SourcePathRules.SamePath(root, grant.Root)))
                return;
            var differs = confirmed && !inventory.SequenceEqual(CaptureProjectionInventory(scan!, CancellationToken.None));
            var revision = confirmed ? SourceRevisionObservation.Observe(identity, scan!) : null;
            _uiDispatcher.Post(() =>
            {
                if (observerEpoch != _projectionObservationEpoch || generation < minimumGeneration ||
                    generation < lastSeenGeneration || _currentOpenedIdentity != identity || !_operations.IsActive ||
                    !_presentation.IsCurrent(session, workspaceEpoch) || EditorDisposed(resources) ||
                    !_presentation.IsSourceProjectionCurrent(resources, session, grant.SourceId, sourceEpoch, true) ||
                    _presentation.CaptureOpenScope([grant.SourceId]) is not [var visible] || visible != grant ||
                    !ReferenceEquals(_presentation.ReconcilerForCurrentOwner(resources, grant), notifications))
                    return;

                // The single watcher worker can publish multiple real scans with the
                // same hint generation; reject only strictly older results.
                lastSeenGeneration = generation;
                var freshnessChanged = confirmed && !Equals(_freshness, revision);
                if (freshnessChanged) _freshness = revision;
                if (!confirmed || differs)
                    WithdrawLinkProjection(freshnessChanged);
                else if (freshnessChanged)
                    NotifyExplicitGraph();
            });
        }
        notifications.BackgroundReconciled += Observe;
        _stopProjectionObservation = () => notifications.BackgroundReconciled -= Observe;
        // The existing watcher owns this bounded catch-up. Do not start a second scanner or index.
        if (notifications.RequestCatchUp() is { } generation)
            minimumGeneration = generation;
        else
            StopDocumentProjectionObservation();
    }

    private void StopDocumentProjectionObservation()
    {
        _projectionObservationEpoch++;
        _stopProjectionObservation?.Invoke();
        _stopProjectionObservation = null;
    }

    private void WithdrawLinkProjection(bool freshnessChanged)
    {
        var graphChanged = _explicitGraph is not null;
        var backlinksChanged = _backlinks.Count > 0;
        if (graphChanged) _explicitGraph = null;
        if (backlinksChanged) _backlinks = Array.Empty<MaiksB.Studio.Sources.MarkdownBacklink>();
        if (graphChanged || backlinksChanged) SetLinkProjectionWithdrawn(true);
        if (freshnessChanged || graphChanged) NotifyExplicitGraph();
        if (backlinksChanged)
        {
            this.RaisePropertyChanged(nameof(Backlinks));
            this.RaisePropertyChanged(nameof(HasBacklinks));
        }
    }
}
