using Avalonia.Markup.Xaml;
using ReactiveUI.Avalonia.Reactive;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Native bindings for the bounded, read-only source document browser.</summary>
public sealed partial class SourceBrowserView : ReactiveUserControl<SourceBrowserViewModel>
{
    /// <summary>Loads the browser bindings and activates its presentation state with the view.</summary>
    public SourceBrowserView() => AvaloniaXamlLoader.Load(this);
}
