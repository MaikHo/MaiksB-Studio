using Avalonia.Markup.Xaml;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio.Views;

/// <summary>Standalone notes presentation; the containing window supplies its shared workspace-bound view model.</summary>
public sealed partial class NotesView : ReactiveUserControl<NotesViewModel>
{
    /// <summary>Loads the standalone notes view and owns its reactive activation boundary.</summary>
    public NotesView()
    {
        AvaloniaXamlLoader.Load(this);
        this.WhenActivated(disposables => ViewModel?.Activator.Activate().DisposeWith(disposables));
    }
}
