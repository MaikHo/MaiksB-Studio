using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Native source-selection and source-operation view.</summary>
public sealed partial class SourceManagerView : ReactiveUserControl<SourceManagerViewModel>
{
    /// <summary>Loads the source manager bindings.</summary>
    public SourceManagerView()
    {
        AvaloniaXamlLoader.Load(this);
        var scroll = this.FindControl<ScrollViewer>("SourceManagerScrollViewer")!;
        var list = this.FindControl<ListBox>("SourceListBox")!;
        // A nested list must itself fit into the available scrolling viewport,
        // especially in the narrow navigation mode. Long lists still scroll internally.
        scroll.SizeChanged += (_, args) =>
            list.MaxHeight = Math.Clamp(args.NewSize.Height - 4, 44, 112);
    }
}
