using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.ReactiveUI;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio.Views;

/// <summary>Standalone notes presentation; the containing window supplies its shared workspace-bound view model.</summary>
public sealed partial class NotesView : ReactiveUserControl<NotesViewModel>
{
    internal Func<Window, IMarkdownNoteSaveFilePicker> SavePickerFactory { get; set; } =
        owner => new AvaloniaMarkdownNoteSaveFilePicker(owner);

    /// <summary>Loads the standalone notes view and owns its reactive activation boundary.</summary>
    public NotesView()
    {
        AvaloniaXamlLoader.Load(this);
        this.WhenActivated(disposables =>
        {
            if (ViewModel is not { } viewModel) return;
            viewModel.PickMarkdownFile.RegisterHandler(context =>
            {
                var owner = TopLevel.GetTopLevel(this) as Window ??
                    throw new InvalidOperationException("The notes picker requires its owning window.");
                context.SetOutput(SavePickerFactory(owner).PickFileAsync(context.Input.Title,
                    context.Input.CancellationToken));
            }).DisposeWith(disposables);
            viewModel.Activator.Activate().DisposeWith(disposables);
        });
    }
}
