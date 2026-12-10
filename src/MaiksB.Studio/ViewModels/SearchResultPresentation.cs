using MaiksB.Studio.Core.Search;
using ReactiveUI.Reactive;

namespace MaiksB.Studio.ViewModels;

/// <summary>UI-only labels for a search hit; the original hit remains the selection and open-command value.</summary>
public sealed class SearchResultPresentation : ReactiveObject
{
    private string _sourceLabel;

    /// <summary>Creates the presentation row around its original search result.</summary>
    /// <param name="hit">The unchanged result tuple used for selection and opening.</param>
    /// <param name="sourceLabel">The localized, local-only source context.</param>
    public SearchResultPresentation(SearchHit hit, string sourceLabel)
    {
        Hit = hit ?? throw new ArgumentNullException(nameof(hit));
        _sourceLabel = sourceLabel ?? throw new ArgumentNullException(nameof(sourceLabel));
    }

    /// <summary>The unchanged workspace/source/path/revision hit used for opening.</summary>
    public SearchHit Hit { get; }

    /// <summary>The revision-bound relative document path.</summary>
    public string RelativePath => Hit.RelativePath;

    /// <summary>The bounded search excerpt.</summary>
    public string Snippet => Hit.Snippet;

    /// <summary>Localized, local-only context from the currently visible source grant.</summary>
    public string SourceLabel
    {
        get => _sourceLabel;
        private set => this.RaiseAndSetIfChanged(ref _sourceLabel, value);
    }

    internal void UpdateSourceLabel(string sourceLabel) => SourceLabel = sourceLabel;
}
