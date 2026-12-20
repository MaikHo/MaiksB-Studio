using Avalonia.Markup.Xaml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace MaiksB.Studio.Views;

/// <summary>Standalone read-only research panel; callers supply its explicit workspace-bound view model.</summary>
public sealed partial class ResearchExperimentsView : ReactiveUserControl<ResearchExperimentsViewModel>
{
    internal Func<string, Task<bool>> ClipboardWriter { get; set; } = null!;
    /// <summary>Loads the panel and owns its ReactiveUI activation boundary.</summary>
    public ResearchExperimentsView()
    {
        AvaloniaXamlLoader.Load(this);
        ClipboardWriter = SetClipboardTextAsync;
        var list = this.FindControl<ListBox>("ResearchExperimentsList")!;
        list.PointerPressed += (_, args) =>
        {
            if (IsInsideListItem(args.Source as Visual, list)) ViewModel?.MarkSelectionExplicitly();
        };
        list.KeyDown += (_, args) =>
        {
            if ((args.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.Enter or Key.Space) &&
                IsInsideListItem(args.Source as Visual, list))
                ViewModel?.MarkSelectionExplicitly();
        };
        this.WhenAnyValue(view => view.ViewModel).Where(viewModel => viewModel is not null)
            .Subscribe(viewModel => viewModel!.AttachDispatcher(new AvaloniaUiDispatcher()));
        this.WhenActivated(disposables =>
        {
            if (ViewModel is { } viewModel) viewModel.Activator.Activate().DisposeWith(disposables);
            if (ViewModel is { } activeViewModel)
                activeViewModel.WriteClipboard.RegisterHandler(async context =>
                {
                    try
                    {
                        context.SetOutput(await ClipboardWriter(context.Input));
                    }
                    catch (Exception) { context.SetOutput(false); }
                }).DisposeWith(disposables);
        });
    }

    private static bool IsInsideListItem(Visual? visual, ListBox list)
    {
        while (visual is not null && !ReferenceEquals(visual, list))
        {
            if (visual is ListBoxItem) return true;
            visual = visual.GetVisualParent();
        }
        return false;
    }

    private async Task<bool> SetClipboardTextAsync(string text)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.Clipboard is null) return false;
            await topLevel.Clipboard.SetTextAsync(text);
            return true;
        }
        catch (Exception) { return false; }
    }
}
