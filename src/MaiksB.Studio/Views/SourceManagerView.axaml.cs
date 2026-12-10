using Avalonia.Markup.Xaml;
using ReactiveUI.Avalonia.Reactive;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Native source-selection and source-operation view.</summary>
public sealed partial class SourceManagerView : ReactiveUserControl<SourceManagerViewModel>
{
    /// <summary>Loads the source manager bindings.</summary>
    public SourceManagerView() => AvaloniaXamlLoader.Load(this);
}
