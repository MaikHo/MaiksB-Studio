using Avalonia.Markup.Xaml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
        SizeChanged += (_, args) => ApplyResponsiveLayout(args.NewSize.Width);
        this.FindControl<Button>("ResearchListJump")!.Click += (_, _) =>
            JumpTo(this.FindControl<StackPanel>("ResearchOverview")!, details: false);
        this.FindControl<Button>("ResearchCreateJump")!.Click += (_, _) =>
            JumpTo(this.FindControl<TextBlock>("ResearchCreateHeading")!, details: false);
        this.FindControl<Button>("ResearchDetailsJump")!.Click += (_, _) =>
        {
            var details = this.FindControl<StackPanel>("ResearchDetails")!;
            JumpTo(details.IsEffectivelyVisible ? details : this.FindControl<TextBlock>("ResearchDetailsEmpty")!, details: true);
        };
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

    // The compact layout removes the unused half-window without changing the research VM.
    private void ApplyResponsiveLayout(double width)
    {
        var compact = width < 820;
        this.FindControl<TextBlock>("ResearchFullHeading")!.IsVisible = !compact;
        this.FindControl<TextBlock>("ResearchCompactHeading")!.IsVisible = compact;
        var grid = this.FindControl<Grid>("ResearchLayout")!;
        var overview = this.FindControl<ScrollViewer>("ResearchOverviewScroll")!;
        var details = this.FindControl<ScrollViewer>("ResearchDetailsScroll")!;
        var outer = this.FindControl<ScrollViewer>("ResearchOuterScroll")!;
        grid.ColumnDefinitions[0].MaxWidth = compact ? double.PositiveInfinity : 460;
        grid.ColumnDefinitions[0].Width = new GridLength(compact ? 1 : 2, GridUnitType.Star);
        grid.ColumnDefinitions[1].Width = new GridLength(compact ? 0 : 3, GridUnitType.Star);
        grid.RowDefinitions[0].Height = compact ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        grid.RowDefinitions[1].Height = compact ? GridLength.Auto : new GridLength(0);
        Grid.SetColumn(details, compact ? 0 : 1);
        Grid.SetRow(details, compact ? 1 : 0);
        overview.VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        details.VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        outer.VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    private void JumpTo(Control target, bool details)
    {
        var outer = this.FindControl<ScrollViewer>("ResearchOuterScroll")!;
        var scroll = outer.VerticalScrollBarVisibility == ScrollBarVisibility.Auto ? outer :
            this.FindControl<ScrollViewer>(details ? "ResearchDetailsScroll" : "ResearchOverviewScroll")!;
        if (scroll.Content is Visual content && target.TranslatePoint(new Point(), content) is { } point)
            scroll.Offset = new Vector(scroll.Offset.X, Math.Clamp(point.Y, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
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
