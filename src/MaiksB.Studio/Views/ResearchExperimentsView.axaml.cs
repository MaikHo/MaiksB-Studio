using Avalonia.Markup.Xaml;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace MaiksB.Studio.Views;

/// <summary>Standalone read-only research panel; callers supply its explicit workspace-bound view model.</summary>
public sealed partial class ResearchExperimentsView : ReactiveUserControl<ResearchExperimentsViewModel>
{
    /// <summary>Loads the panel and owns its ReactiveUI activation boundary.</summary>
    public ResearchExperimentsView()
    {
        AvaloniaXamlLoader.Load(this);
        this.WhenAnyValue(view => view.ViewModel).Where(viewModel => viewModel is not null)
            .Subscribe(viewModel => viewModel!.AttachDispatcher(new AvaloniaUiDispatcher()));
        this.WhenActivated(disposables =>
        {
            if (ViewModel is { } viewModel) viewModel.Activator.Activate().DisposeWith(disposables);
        });
    }
}
