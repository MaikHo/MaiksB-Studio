using MaiksB.Studio.Localization;
using System.Collections.ObjectModel;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;
using ReactiveUI.Reactive;

namespace MaiksB.Studio.ViewModels;

/// <summary>Window-owned workspace identity and local scope projections at asynchronous presentation boundaries.</summary>
internal sealed class WorkspacePresentationContext : ReactiveObject
{
    private readonly object _gate = new();
    private ReadOnlyCollection<SourceGrant> _sources = Array.AsReadOnly(Array.Empty<SourceGrant>());
    private Dictionary<string, int> _sourceEpochs = new(StringComparer.Ordinal);
    private HashSet<string> _excludedSourceIds = new(StringComparer.Ordinal);
    private HashSet<string> _revokingSourceIds = new(StringComparer.Ordinal);
    private UiLanguage _language = UiLanguage.Deutsch;
    private IWorkspaceSession? _session;
    private IWorkspaceResources? _resources;
    private string? _workspaceRoot;
    private int _workspaceEpoch;

    internal WorkspacePresentationContext() { }

    internal IReadOnlyList<SourceGrant> Sources
    {
        get { lock (_gate) return _sources; }
    }
    internal string? WorkspaceRoot { get { lock (_gate) return _workspaceRoot; } }
    internal UiLanguage Language { get => _language; set => this.RaiseAndSetIfChanged(ref _language, value); }
    internal WorkspaceCopy Copy => WorkspaceCopy.For(Language);

    /// <summary>Captures the matching session, resource owner, and workspace epoch under one gate.</summary>
    internal WorkspaceOwnerCapture CaptureOwner()
    {
        lock (_gate) return new WorkspaceOwnerCapture(_session, _resources, _workspaceEpoch, _workspaceRoot);
    }

    /// <summary>Publishes a prepared workspace owner as one identity transition and resets only workspace-scoped projections.</summary>
    internal WorkspaceAdoption AdoptWorkspace(IWorkspaceSession session, IWorkspaceResources? resources,
        IEnumerable<string> excludedSourceIds, IEnumerable<SourceGrant>? visibleSources = null, string? workspaceRoot = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(excludedSourceIds);
        if (resources is not null && !ReferenceEquals(resources.Session, session))
            throw new InvalidOperationException("A workspace resource owner must expose the adopted session.");
        var excluded = excludedSourceIds.ToHashSet(StringComparer.Ordinal);
        var visible = visibleSources?.ToArray() ?? [];
        var sourceSnapshot = Array.AsReadOnly(visible);
        var revoking = new HashSet<string>(StringComparer.Ordinal);
        var sourceEpochs = new Dictionary<string, int>(StringComparer.Ordinal);
        lock (_gate)
        {
            var previous = _resources;
            var nextEpoch = checked(_workspaceEpoch + 1);
            var adoption = new WorkspaceAdoption(previous);
            // Retirement is a nonblocking owner operation: it closes the old derived-index
            // admission before the new workspace identity can be observed.
            previous?.Retire();
            _workspaceEpoch = nextEpoch;
            _resources = resources;
            _session = session;
            _workspaceRoot = workspaceRoot;
            _excludedSourceIds = excluded;
            _revokingSourceIds = revoking;
            _sourceEpochs = sourceEpochs;
            _sources = sourceSnapshot;
            return adoption;
        }
    }

    internal bool AddVisibleSource(SourceGrant source)
    {
        lock (_gate)
        {
            if (_sources.Any(item => item.SourceId == source.SourceId)) return false;
            _sources = Array.AsReadOnly(_sources.Append(source).ToArray());
        }
        this.RaisePropertyChanged(nameof(Sources));
        return true;
    }

    internal bool RemoveVisibleSource(string sourceId)
    {
        lock (_gate)
        {
            var next = _sources.Where(item => item.SourceId != sourceId).ToArray();
            if (next.Length == _sources.Count) return false;
            _sources = Array.AsReadOnly(next);
        }
        this.RaisePropertyChanged(nameof(Sources));
        return true;
    }

    internal int CurrentWorkspaceEpoch => CaptureOwner().WorkspaceEpoch;

    internal bool IsCurrent(IWorkspaceSession? session, int epoch)
    {
        lock (_gate) return epoch == _workspaceEpoch && ReferenceEquals(_session, session);
    }

    internal int SourceEpoch(string sourceId)
    {
        lock (_gate) return _sourceEpochs.GetValueOrDefault(sourceId);
    }

    /// <summary>Advances the local source generation and hides it while revocation/cleanup is being decided.</summary>
    internal int BeginSourceRevocation(string sourceId)
    {
        lock (_gate)
        {
            _revokingSourceIds.Add(sourceId);
            return _sourceEpochs[sourceId] = _sourceEpochs.GetValueOrDefault(sourceId) + 1;
        }
    }

    /// <summary>Sets the pending-revocation visibility and advances its local generation as one transition.</summary>
    internal int SetSourceRevocationState(string sourceId, bool revoking, bool advanceEpoch)
    {
        lock (_gate)
        {
            if (revoking) _revokingSourceIds.Add(sourceId);
            else _revokingSourceIds.Remove(sourceId);
            if (advanceEpoch) _sourceEpochs[sourceId] = _sourceEpochs.GetValueOrDefault(sourceId) + 1;
            return _sourceEpochs.GetValueOrDefault(sourceId);
        }
    }

    internal bool IsSourceProjectionCurrent(IWorkspaceResources owner, IWorkspaceSession session,
        string sourceId, int sourceEpoch, bool requireVisible, bool allowUnavailable = false)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_resources, owner) || !ReferenceEquals(_session, session) ||
                !ReferenceEquals(owner.Session, session) || _sourceEpochs.GetValueOrDefault(sourceId) != sourceEpoch ||
                _excludedSourceIds.Contains(sourceId) || _revokingSourceIds.Contains(sourceId) ||
                (!allowUnavailable && owner.UnavailableSourceIds.Contains(sourceId))) return false;
            return !requireVisible || _sources.Any(source => source.IsEnabled && source.SourceId == sourceId);
        }
    }

    internal bool IsCurrentSourceProjection(string sourceId, int sourceEpoch, bool requireVisible)
    {
        lock (_gate)
        {
            if (_sourceEpochs.GetValueOrDefault(sourceId) != sourceEpoch || IsExcludedLocked(sourceId) ||
                _revokingSourceIds.Contains(sourceId)) return false;
            return !requireVisible || _sources.Any(source => source.IsEnabled && source.SourceId == sourceId);
        }
    }

    internal bool TryAddReconciler(SourceGrant grant)
    {
        lock (_gate)
        {
            if (_resources is null || !ReferenceEquals(_resources.Session, _session)) return false;
            _resources.TryAddReconciler(grant);
            return true;
        }
    }

    internal ISourceReconciler? ReconcilerForCurrentOwner(IWorkspaceResources owner, SourceGrant grant)
    {
        lock (_gate) return ReferenceEquals(_resources, owner) && ReferenceEquals(owner.Session, _session)
            ? owner.GetReconciler(grant.SourceId) : null;
    }

    internal SourceGrant[] CaptureOpenScope(IReadOnlyCollection<string>? requestedSourceIds = null)
    {
        var requested = requestedSourceIds?.ToHashSet(StringComparer.Ordinal);
        lock (_gate) return _sources.Where(grant => (requested is null || requested.Contains(grant.SourceId)) && grant.IsEnabled && !_revokingSourceIds.Contains(grant.SourceId) &&
            !IsExcludedLocked(grant.SourceId)).ToArray();
    }

    /// <summary>Captures only currently visible grants named by an explicit search scope.</summary>
    internal SearchScopeCapture? CaptureSearchScope(IReadOnlyCollection<string> requestedSourceIds)
    {
        ArgumentNullException.ThrowIfNull(requestedSourceIds);
        var requested = requestedSourceIds.ToHashSet(StringComparer.Ordinal);
        lock (_gate)
        {
            if (_session is not { } session) return null;
            var sourceEpochs = _sources.Where(source => requested.Contains(source.SourceId) && source.IsEnabled && !IsExcludedLocked(source.SourceId) &&
                    !_revokingSourceIds.Contains(source.SourceId))
                .DistinctBy(source => source.SourceId, StringComparer.Ordinal)
                .ToDictionary(source => source.SourceId, source => _sourceEpochs.GetValueOrDefault(source.SourceId), StringComparer.Ordinal);
            return new SearchScopeCapture(session, _resources, _workspaceEpoch, sourceEpochs);
        }
    }

    /// <summary>Rechecks captured owner identity and visible-source projections before search results commit.</summary>
    internal bool TryFilterCurrentHits(SearchScopeCapture capture, IReadOnlyList<SearchHit> hits,
        out SearchHit[] filtered)
    {
        lock (_gate)
        {
            if (_workspaceEpoch != capture.WorkspaceEpoch || !ReferenceEquals(_session, capture.Session) ||
                !ReferenceEquals(_resources, capture.Resources))
            {
                filtered = [];
                return false;
            }

            var visibleIds = _sources.Where(source => source.IsEnabled).Select(source => source.SourceId)
                .ToHashSet(StringComparer.Ordinal);
            filtered = hits.Where(hit => capture.SourceEpochs.TryGetValue(hit.SourceId, out var capturedEpoch) &&
                    visibleIds.Contains(hit.SourceId) && _sourceEpochs.GetValueOrDefault(hit.SourceId) == capturedEpoch &&
                    !IsExcludedLocked(hit.SourceId) && !_revokingSourceIds.Contains(hit.SourceId))
                .ToArray();
            return true;
        }
    }

    internal bool IsSourceExcluded(string sourceId)
    {
        lock (_gate) return IsExcludedLocked(sourceId);
    }

    private bool IsExcludedLocked(string sourceId) => _excludedSourceIds.Contains(sourceId) ||
        _resources?.UnavailableSourceIds.Contains(sourceId) == true;
}

internal sealed record WorkspaceOwnerCapture(IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch,
    string? WorkspaceRoot);
internal sealed record WorkspaceAdoption(IWorkspaceResources? PreviousResources);
internal sealed record SearchScopeCapture(IWorkspaceSession Session, IWorkspaceResources? Resources,
    int WorkspaceEpoch, IReadOnlyDictionary<string, int> SourceEpochs)
{
    public string[] AllowedSourceIds => SourceEpochs.Keys.ToArray();
}
