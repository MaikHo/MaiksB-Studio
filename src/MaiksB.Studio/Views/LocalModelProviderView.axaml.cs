using Avalonia.Markup.Xaml;
using ReactiveUI.Avalonia.Reactive;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Localized bindings for explicit local-provider operations and synthetic stream verification.</summary>
public sealed partial class LocalModelProviderView : ReactiveUserControl<LocalModelProviderViewModel>
{
    /// <summary>Loads the native provider-status bindings.</summary>
    public LocalModelProviderView() => AvaloniaXamlLoader.Load(this);
}
