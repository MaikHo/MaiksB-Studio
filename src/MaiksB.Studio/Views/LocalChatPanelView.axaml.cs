using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using MaiksB.Studio.Sources;
using ReactiveUI;
using System.Reactive.Disposables;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Standalone local chat panel; the host supplies the preselected-profile presentation model.</summary>
public sealed partial class LocalChatPanelView : ReactiveUserControl<LocalChatPanelViewModel>
{
    /// <summary>Loads the standalone chat panel bindings.</summary>
    public LocalChatPanelView()
    {
        AvaloniaXamlLoader.Load(this);
        this.WhenActivated(disposables =>
        {
            ViewModel?.PickConversationFile.RegisterHandler(context =>
            {
                var owner = TopLevel.GetTopLevel(this) as Window ??
                    throw new InvalidOperationException("The conversation picker requires its owning window.");
                context.SetOutput(SavePickerFactory(owner).PickFileAsync(context.Input.Title,
                    context.Input.CancellationToken));
            }).DisposeWith(disposables);
        });
    }

    internal Func<Window, IConversationJsonSaveFilePicker> SavePickerFactory { get; set; } =
        owner => new AvaloniaConversationJsonSaveFilePicker(owner);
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
