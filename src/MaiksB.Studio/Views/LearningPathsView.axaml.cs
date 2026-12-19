using Avalonia.Markup.Xaml;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio.Views;

/// <summary>Standalone learning-path panel; its caller supplies an explicitly workspace-bound view model.</summary>
public sealed partial class LearningPathsView : ReactiveUserControl<LearningPathsViewModel>
{
    /// <summary>Loads the standalone panel and owns its ReactiveUI activation boundary.</summary>
    public LearningPathsView()
    {
        AvaloniaXamlLoader.Load(this);
        this.WhenActivated(disposables => ViewModel?.Activator.Activate().DisposeWith(disposables));
    }
}
