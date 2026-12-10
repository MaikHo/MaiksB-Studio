using Avalonia.Markup.Xaml;
using ReactiveUI.Avalonia.Reactive;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Native view for explicit workspace selection and its safe display state.</summary>
public sealed partial class WorkspaceView : ReactiveUserControl<WorkspaceViewModel>
{
    /// <summary>Loads the workspace selector bindings.</summary>
    public WorkspaceView() => AvaloniaXamlLoader.Load(this);
}
