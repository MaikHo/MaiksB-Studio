using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace MaiksB.Studio.Views;

/// <summary>Displays the search module's selectable, revision-bound results.</summary>
public sealed partial class SearchResultsView : UserControl
{
    /// <summary>Loads the native selectable search-result bindings.</summary>
    public SearchResultsView() => AvaloniaXamlLoader.Load(this);
}
