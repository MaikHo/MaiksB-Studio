using Avalonia.Markup.Xaml;
using Avalonia;
using Avalonia.Controls;
using MaiksB.Studio.Sources;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace MaiksB.Studio.Views;

/// <summary>Standalone learning-path panel; its caller supplies an explicitly workspace-bound view model.</summary>
public sealed partial class LearningPathsView : ReactiveUserControl<LearningPathsViewModel>
{
    /// <summary>Loads the standalone panel and owns its ReactiveUI activation boundary.</summary>
    public LearningPathsView()
    {
        AvaloniaXamlLoader.Load(this);
        SizeChanged += (_, args) => this.FindControl<TextBlock>("LearningFullHeading")!.IsVisible = args.NewSize.Width >= 820;
        foreach (var (button, section) in new[]
        {
            ("LearningPathJump", "LearningContent"), ("LearningLessonJump", "LearningLessonsPanel"),
            ("LearningExerciseJump", "LearningExercisesPanel"), ("LearningFlashcardJump", "LearningFlashcardsPanel"),
            ("LearningReferenceJump", "LearningReferencePanel")
        })
        {
            this.FindControl<Button>(button)!.Click += (_, _) =>
            {
                var scroll = this.FindControl<ScrollViewer>("LearningContentScroll")!;
                var target = this.FindControl<Control>(section)!;
                var content = this.FindControl<StackPanel>("LearningContent")!;
                if (target.TranslatePoint(new Point(), content) is { } point)
                    scroll.Offset = new Vector(scroll.Offset.X, Math.Clamp(point.Y, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
            };
        }
        this.WhenAnyValue(view => view.ViewModel)
            .Where(viewModel => viewModel is not null)
            .Subscribe(viewModel => viewModel!.AttachDispatcher(new AvaloniaUiDispatcher()));
        this.WhenActivated(disposables =>
        {
            if (ViewModel is not { } viewModel) return;
            viewModel.PickLearningPathFile.RegisterHandler(context =>
            {
                var owner = TopLevel.GetTopLevel(this) as Window ??
                    throw new InvalidOperationException("The learning path picker requires its owning window.");
                context.SetOutput(SavePickerFactory(owner).PickFileAsync(context.Input.Title, context.Input.CancellationToken));
            }).DisposeWith(disposables);
            viewModel.Activator.Activate().DisposeWith(disposables);
        });
    }

    // The existing JSON picker has exactly the same local-only destination contract.
    internal Func<Window, IConversationJsonSaveFilePicker> SavePickerFactory { get; set; } =
        owner => new AvaloniaConversationJsonSaveFilePicker(owner);
}
