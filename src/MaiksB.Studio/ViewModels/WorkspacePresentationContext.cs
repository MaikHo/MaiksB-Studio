using System.Collections.ObjectModel;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Window-owned identity and presentation projections used at asynchronous workspace and search boundaries.</summary>
internal sealed class WorkspacePresentationContext : ReactiveObject
{
    private UiLanguage _language = UiLanguage.Deutsch;
    internal object Gate { get; } = new();
    internal IWorkspaceSession? Session { get; set; }
    internal IWorkspaceResources? Resources { get; set; }
    internal int WorkspaceEpoch;
    internal Dictionary<string, int> SourceEpochs { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> ExcludedSourceIds { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> RevokingSourceIds { get; } = new(StringComparer.Ordinal);
    internal ObservableCollection<SourceGrant> Sources { get; } = new();
    internal UiLanguage Language { get => _language; set => this.RaiseAndSetIfChanged(ref _language, value); }
    internal WorkspaceCopy Copy => WorkspaceCopy.For(Language);

    /// <summary>Captures the current session, owner, source visibility and source epochs for one read-only search.</summary>
    internal SearchScopeCapture? CaptureSearchScope()
    {
        lock (Gate)
        {
            if (Session is not { } session) return null;
            var sourceEpochs = Sources.Where(source => source.IsEnabled && !IsExcludedLocked(source.SourceId))
                .DistinctBy(source => source.SourceId, StringComparer.Ordinal)
                .ToDictionary(source => source.SourceId, source => SourceEpochs.GetValueOrDefault(source.SourceId), StringComparer.Ordinal);
            return new SearchScopeCapture(session, Resources, Volatile.Read(ref WorkspaceEpoch), sourceEpochs);
        }
    }

    /// <summary>Rechecks captured workspace/resource identity and each visible source projection before search results commit.</summary>
    internal bool TryFilterCurrentHits(SearchScopeCapture capture, IReadOnlyList<SearchHit> hits,
        out SearchHit[] filtered)
    {
        lock (Gate)
        {
            if (Volatile.Read(ref WorkspaceEpoch) != capture.WorkspaceEpoch ||
                !ReferenceEquals(Session, capture.Session) || !ReferenceEquals(Resources, capture.Resources))
            {
                filtered = [];
                return false;
            }

            var visibleIds = Sources.Where(source => source.IsEnabled).Select(source => source.SourceId)
                .ToHashSet(StringComparer.Ordinal);
            filtered = hits.Where(hit => capture.SourceEpochs.TryGetValue(hit.SourceId, out var capturedEpoch) &&
                    visibleIds.Contains(hit.SourceId) && SourceEpochs.GetValueOrDefault(hit.SourceId) == capturedEpoch &&
                    !IsExcludedLocked(hit.SourceId))
                .ToArray();
            return true;
        }
    }

    private bool IsExcludedLocked(string sourceId) => ExcludedSourceIds.Contains(sourceId) ||
        Resources?.UnavailableSourceIds.Contains(sourceId) == true || RevokingSourceIds.Contains(sourceId);
}

internal sealed record SearchScopeCapture(IWorkspaceSession Session, IWorkspaceResources? Resources,
    int WorkspaceEpoch, IReadOnlyDictionary<string, int> SourceEpochs)
{
    public string[] AllowedSourceIds => SourceEpochs.Keys.ToArray();
}
