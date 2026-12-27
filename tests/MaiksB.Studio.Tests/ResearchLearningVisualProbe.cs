using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

/// <summary>Separate Skia render and real keyboard navigation of synthetic research and learning records.</summary>
[Collection("Avalonia headless")]
public sealed class ResearchLearningVisualProbe
{
    [Fact, Trait("Suite", "Visual")]
    public async Task CaptureResearchAndLearning()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(VisualLayoutProbe.SkiaApplication));
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.True(await session.Dispatch(async () => { await CaptureAsync(); return true; }, timeout.Token));
        }
        finally { await Task.Run(session.Dispose); }
    }

    private static async Task CaptureAsync()
    {
        var root = Directory.CreateTempSubdirectory("b-studio-research-learning-");
        var workspace = root.CreateSubdirectory("Example-Workspace");
        var output = Environment.GetEnvironmentVariable("B_STUDIO_VISUAL_CAPTURE_DIR") ?? root.CreateSubdirectory("Screenshots").FullName;
        Directory.CreateDirectory(output);
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        try
        {
            window.Width = 560; window.Height = 400;
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(workspace.FullName);
            shell.Workspace.Language = UiLanguage.English;
            shell.SelectedThemeIndex = 2;
            Press(window.FindControl<Button>("ResearchToggle")!);
            await WaitFor(() => shell.Research?.CanCreate == true);
            var research = Assert.IsType<ResearchExperimentsView>(window.FindControl<ContentControl>("ResearchHost")!.Content);
            var model = shell.Research!;
            Capture("research-min-overview");
            var left = research.FindControl<ScrollViewer>("ResearchOverviewScroll")!;
            var outer = research.FindControl<ScrollViewer>("ResearchOuterScroll")!;
            Assert.True(left.Bounds.Width > 470);
            Assert.True(outer.Extent.Height > outer.Viewport.Height);
            Press(research.FindControl<Button>("ResearchCreateJump")!);
            Capture("research-min-create");
            Assert.True(outer.Offset.Y > 0);
            model.NewKind = ResearchExperimentKind.Measurement;
            model.NewQuestion = "Synthetic experiment";
            model.NewSetup = "Isolated fixture";
            model.NewSoftwareVersion = "1.0";
            model.NewDataVersion = "1.0";
            model.NewReproductionSteps = "One step";
            model.NewSourceReferences = "Synthetic reference";
            model.NewMeasureName = "Measure";
            model.NewMeasureValue = "1";
            var create = research.FindControl<Button>("ResearchExperimentCreateButton")!;
            create.BringIntoView();
            Capture("research-min-create-action");
            Press(create);
            await WaitFor(() => model.Experiments.Count == 1 && !model.IsBusy && !model.HasPendingOperation);
            Press(research.FindControl<Button>("ResearchListJump")!);
            Capture("research-min-list");
            research.FindControl<ListBox>("ResearchExperimentsList")!.SelectedItem = Assert.Single(model.VisibleExperiments);
            await WaitFor(() => model.SelectedExperiment is not null);
            Press(research.FindControl<Button>("ResearchDetailsJump")!);
            Capture("research-min-details");
            Assert.True(outer.Offset.Y > 0);
            Assert.True(research.FindControl<StackPanel>("ResearchDetails")!.IsEffectivelyVisible);
            window.Width = 1280; window.Height = 720;
            shell.Workspace.Language = UiLanguage.Deutsch;
            shell.SelectedThemeIndex = 1;
            Capture("research-wide");
            Assert.True(left.Bounds.Width >= 280 && left.Bounds.Width <= 460);
            Press(window.FindControl<Button>("ResearchToggle")!);
            await WaitFor(() => shell.Research is null);

            window.Width = 560; window.Height = 400;
            shell.Workspace.Language = UiLanguage.English;
            shell.SelectedThemeIndex = 2;
            Press(window.FindControl<Button>("LearningToggle")!);
            await WaitFor(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var learning = Assert.IsType<LearningPathsView>(window.FindControl<ContentControl>("LearningHost")!.Content);
            var learner = shell.Learning!;
            Capture("learning-min-paths");
            learning.FindControl<TextBox>("LearningPathsName")!.Text = "Synthetic path";
            await WaitFor(() => learner.CanCreate);
            Press(learning.FindControl<Button>("LearningPathsCreateButton")!);
            await WaitFor(() => learner.Paths.Count == 1 && !learner.IsBusy && !learner.HasPendingOperation);
            learning.FindControl<ListBox>("LearningPathsList")!.SelectedItem = Assert.Single(learner.Paths);
            await WaitFor(() => learner.CanRefreshLessons && !learner.HasPendingOperation);
            var content = learning.FindControl<ScrollViewer>("LearningContentScroll")!;
            Assert.True(content.Extent.Height > content.Viewport.Height);
            Press(learning.FindControl<Button>("LearningLessonJump")!);
            Capture("learning-min-lessons");
            Assert.True(content.Offset.Y > 0);
            var lessonTitle = learning.FindControl<TextBox>("LearningLessonTitleInput")!;
            lessonTitle.Text = "Synthetic lesson";
            learning.FindControl<TextBox>("LearningLessonTextInput")!.Text = "Example text.";
            var lessonCreate = learning.FindControl<Button>("LearningLessonCreateButton")!;
            lessonCreate.BringIntoView();
            Capture("learning-min-lesson-create");
            Press(lessonCreate);
            await WaitFor(() => learner.Lessons.Count == 1 && !learner.IsBusy && !learner.HasPendingOperation);
            learning.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = Assert.Single(learner.Lessons);
            Press(learning.FindControl<Button>("LearningExerciseJump")!);
            Capture("learning-min-exercises");
            Press(learning.FindControl<Button>("LearningFlashcardJump")!);
            Capture("learning-min-flashcards");
            Press(learning.FindControl<Button>("LearningReferenceJump")!);
            Capture("learning-min-references");
            Press(learning.FindControl<Button>("LearningPathJump")!);
            Capture("learning-min-return");
            Assert.InRange(content.Offset.Y, 0, 1);
            Assert.Equal("Synthetic path", learner.SelectedPath?.Name);
            Assert.Equal("Synthetic lesson", learner.SelectedLesson?.Title);
            window.Width = 1280; window.Height = 720;
            shell.Workspace.Language = UiLanguage.Deutsch;
            shell.SelectedThemeIndex = 1;
            Capture("learning-wide");
            Press(learning.FindControl<Button>("LearningLessonJump")!);
            Capture("learning-wide-lesson");
        }
        finally
        {
            window.ApproveClose(); window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            await shell.Sources.DisposeWatchersAsync();
            Directory.Delete(root.FullName, true);
        }

        void Capture(string name)
        {
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var size = new Size(window.Width, window.Height);
            window.Measure(size); window.Arrange(new Rect(size));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame");
            Assert.Equal(new PixelSize((int)size.Width, (int)size.Height), bitmap.PixelSize);
            bitmap.Save(Path.Combine(output, name + ".png"));
        }

        void Press(Button button)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
            Assert.True(button.Focus(NavigationMethod.Tab));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task WaitFor(Func<bool> ready)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < limit) await Task.Delay(20);
        Assert.True(ready());
    }
}
