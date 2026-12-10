using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using ReactiveUI.Avalonia.Reactive;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Native bindings for the bounded search query and its ReactiveCommand.</summary>
public sealed partial class SearchView : ReactiveUserControl<SearchViewModel>
{
    /// <summary>Loads the native search-entry bindings.</summary>
    public SearchView() => AvaloniaXamlLoader.Load(this);
}
