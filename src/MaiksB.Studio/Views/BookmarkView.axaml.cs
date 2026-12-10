using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using ReactiveUI.Avalonia.Reactive;
using MaiksB.Studio.ViewModels;
using ReactiveUI.Reactive;
using ReactiveUI.Primitives.Reactive;
using System.Reactive.Disposables;

namespace MaiksB.Studio.Views;

/// <summary>Small workspace-scoped bookmark view with commands owned by its feature view model.</summary>
public sealed partial class BookmarkView : ReactiveUserControl<BookmarkViewModel>
{
    /// <summary>Loads the bookmark feature view and its activation boundary.</summary>
    public BookmarkView()
    {
        AvaloniaXamlLoader.Load(this);
        this.WhenActivated(disposables => ViewModel?.Activator.Activate().DisposeWith(disposables));
    }
}
