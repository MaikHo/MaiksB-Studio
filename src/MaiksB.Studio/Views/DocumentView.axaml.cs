using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio.Views;

/// <summary>Native document selection, inert preview, and revision-checked result presentation.</summary>
public sealed partial class DocumentView : ReactiveUserControl<DocumentViewModel>
{
    private SearchViewModel? _search;

    /// <summary>Loads native bindings for the document module.</summary>
    public DocumentView() => AvaloniaXamlLoader.Load(this);

    /// <summary>The separately owned search selection supplied by the window composition.</summary>
    public SearchViewModel? Search
    {
        get => _search;
        set
        {
            _search = value;
            this.FindControl<ContentControl>("SearchResultsContent")!.Content = value;
            var tab = this.FindControl<TabItem>("SearchResultsTab")!;
            tab.Header = value?.ResultsLabel ?? string.Empty;
            var button = this.FindControl<Button>("OpenResultButton")!;
            button.CommandParameter = value?.SelectedHit;
            this.WhenActivated(disposables =>
            {
                if (value is null) return;
                value.WhenAnyValue(owner => owner.SelectedHit)
                    .Subscribe(hit => button.CommandParameter = hit)
                    .DisposeWith(disposables);
                value.WhenAnyValue(owner => owner.ResultsLabel)
                    .Subscribe(label => tab.Header = label)
                    .DisposeWith(disposables);
            });
        }
    }
}
