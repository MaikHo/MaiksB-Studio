using Avalonia.Markup.Xaml;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Standalone local chat panel; the host supplies the preselected-profile presentation model.</summary>
public sealed partial class LocalChatPanelView : ReactiveUserControl<LocalChatPanelViewModel>
{
    /// <summary>Loads the standalone chat panel bindings.</summary>
    public LocalChatPanelView() => AvaloniaXamlLoader.Load(this);
    /// <summary>Re-enables the panel when the host reattaches the same view instance.</summary>
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (ViewModel is { ManualModelEntry: false }) ViewModel.IsEnabled = true;
        base.OnAttachedToVisualTree(e);
    }
    /// <summary>Invalidates pending response fragments when the panel leaves the visual tree.</summary>
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (ViewModel is not null) ViewModel.IsEnabled = false;
        base.OnDetachedFromVisualTree(e);
    }
}
