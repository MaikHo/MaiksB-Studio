using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit.Abstractions;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LearningExercisesPanelHeadlessTests
{
    private readonly ITestOutputHelper _output;

    public LearningExercisesPanelHeadlessTests(ITestOutputHelper output) => _output = output;

    private void TraceDispatcher(string stage)
    {
        var dispatcher = Dispatcher.UIThread;
        var controlled = dispatcher.GetType().GetField("_controlledImpl", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(dispatcher) is not null;
        _output.WriteLine("[HEADLESS-DIAG] {0}; runtime={1}; dispatcher={2}; controlled={3}; syncContext={4}; application={5}",
            stage, RuntimeInformation.FrameworkDescription, dispatcher.GetType().FullName, controlled,
            SynchronizationContext.Current?.GetType().FullName ?? "<null>",
            Application.Current?.GetType().FullName ?? "<null>");
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ButtonCreatesAndReopensLiteralExerciseAndLimitKeepsDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-panel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var exercises = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson", "Lesson text draft remains independent");
            await lessons.CreateLessonAsync(lesson);

            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English,
                lessonStore: lessons, exerciseStore: exercises);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);

            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            var firstExerciseLoad = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            Dispatcher.UIThread.RunJobs();
            await firstExerciseLoad;
            Assert.Empty(vm.Exercises);
            Assert.Empty(await exercises.ListExercisesAsync(lesson.Id));

            var promptInput = view.FindControl<TextBox>("LearningExercisePromptInput")!;
            var hintInput = view.FindControl<TextBox>("LearningExerciseHintInput")!;
            var createButton = view.FindControl<Button>("LearningExerciseCreateButton")!;
            Assert.True(promptInput.IsEnabled);
            Assert.False(createButton.IsEnabled);
            Assert.Equal(vm.Copy.ExercisesEmpty, vm.ExerciseStatus);
            Assert.Equal(string.Empty, vm.ExerciseValidationStatus);
            promptInput.Text = "Line one\n<script>plain text</script>";
            hintInput.Text = "Hint line one\nHint line two";
            Dispatcher.UIThread.RunJobs();
            Assert.True(createButton.IsEnabled);
            var create = (ReactiveCommand<System.Reactive.Unit, LearningExerciseWriteResult>)createButton.Command!;
            var commandFinished = WaitForCommandFinishAsync(create);
            _ = Click(window!, createButton);
            await commandFinished;
            Assert.Equal(vm.Copy.ExerciseCreated, vm.ExerciseStatus);
            var saved = Assert.Single(vm.Exercises);
            Assert.Equal("Line one\n<script>plain text</script>", saved.Prompt);
            Assert.Equal("Hint line one\nHint line two", saved.SolutionHint);
            Assert.Equal(string.Empty, vm.ExercisePrompt);
            Assert.Equal(string.Empty, vm.ExerciseHint);
            Assert.Equal("Lesson text draft remains independent", vm.SelectedLessonText);

            window.Close();
            window = null;
            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            var reopenedExercises = (IWorkspaceLearningExerciseStore)reopened;
            var stored = Assert.Single(await reopenedExercises.ListExercisesAsync(lesson.Id));
            Assert.Equal(saved, stored);

            for (var index = 1; index < WorkspaceLearningExercise.MaximumPerLesson; index++)
                await reopenedExercises.CreateExerciseAsync(WorkspaceLearningExercise.Create(lesson.Id, $"Seed {index}"));
            var limitVm = new LearningPathsViewModel(workspace, (IWorkspaceLearningPathStore)reopened,
                UiLanguage.Deutsch, lessonStore: (IWorkspaceLearningLessonStore)reopened,
                exerciseStore: reopenedExercises);
            var limitView = new LearningPathsView { DataContext = limitVm };
            window = new Window { Content = limitView, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(limitVm, limitVm.Copy.Ready);
            limitView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = limitVm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(limitVm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            limitView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = limitVm.Lessons.Single();
            var limitExerciseLoad = WaitForCommandFinishAsync(limitVm.RefreshExercisesCommand);
            Dispatcher.UIThread.RunJobs();
            await limitExerciseLoad;
            Assert.Equal(WorkspaceLearningExercise.MaximumPerLesson, limitVm.Exercises.Count);
            var limitPrompt = limitView.FindControl<TextBox>("LearningExercisePromptInput")!;
            var limitHint = limitView.FindControl<TextBox>("LearningExerciseHintInput")!;
            var limitButton = limitView.FindControl<Button>("LearningExerciseCreateButton")!;
            limitPrompt.Text = "A 201st exercise";
            limitHint.Text = "Keep this after the rejection";
            Dispatcher.UIThread.RunJobs();
            var limitCommand = (ReactiveCommand<System.Reactive.Unit, LearningExerciseWriteResult>)limitButton.Command!;
            var limitFinished = WaitForCommandFinishAsync(limitCommand);
            _ = Click(window!, limitButton);
            await limitFinished;
            Assert.Equal(limitVm.Copy.ExerciseLimitReached, limitVm.ExerciseStatus);
            Assert.True(limitPrompt.IsEnabled);
            Assert.True(limitHint.IsEnabled);
            Assert.Equal("A 201st exercise", limitPrompt.Text);
            Assert.Equal("Keep this after the rejection", limitHint.Text);
            Assert.Equal(WorkspaceLearningExercise.MaximumPerLesson, (await reopenedExercises.ListExercisesAsync(lesson.Id)).Count);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateExerciseListForAIsDiscardedAcrossAtoBtoASelectionEpochs()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var exerciseStore = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var first = WorkspaceLearningLesson.Create(path.Id, "A");
            var second = WorkspaceLearningLesson.Create(path.Id, "B");
            await lessons.CreateLessonAsync(first);
            await lessons.CreateLessonAsync(second);
            var firstExercise = WorkspaceLearningExercise.Create(first.Id, "A-only task");
            var secondExercise = WorkspaceLearningExercise.Create(second.Id, "B-only task");
            await exerciseStore.CreateExerciseAsync(firstExercise);
            await exerciseStore.CreateExerciseAsync(secondExercise);
            var delayed = new DelayedFirstExerciseListStore(exerciseStore, failFirst: true);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English,
                lessonStore: lessons, exerciseStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 2).ToTask());

            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            var delayedListStart = delayed.ListStarted.Task;
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            await delayedListStart;
            var initialCommandFinished = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Exercises);
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Exercises);
            view.FindControl<TextBox>("LearningExercisePromptInput")!.Text = "Current A draft";
            Dispatcher.UIThread.RunJobs();

            delayed.ReleaseList.TrySetResult();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 1).ToTask());
            Assert.Equal(first.Id, Assert.Single(vm.Exercises).LessonId);
            Assert.Equal("A-only task", vm.Exercises.Single().Prompt);
            Assert.DoesNotContain(vm.Exercises, item => item.LessonId == second.Id);
            Assert.Equal(vm.Copy.ExercisesReady, vm.ExerciseStatus);
            await initialCommandFinished;
            await vm.RefreshExercisesCommand.IsExecuting.FirstAsync(running => !running).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(vm.HasPendingOperation);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RenamingSelectedLessonPreservesExerciseDraftButSelectionChangesClearIt()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-rename-draft-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            var first = WorkspaceLearningLesson.Create(path.Id, "First");
            var second = WorkspaceLearningLesson.Create(path.Id, "Second");
            await paths.CreateLearningPathAsync(path);
            await lessons.CreateLessonAsync(first);
            await lessons.CreateLessonAsync(second);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English,
                lessonStore: lessons, exerciseStore: (IWorkspaceLearningExerciseStore)session);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 2).ToTask());

            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            var firstLoad = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            Dispatcher.UIThread.RunJobs();
            await firstLoad;
            Assert.Equal(vm.Copy.ExercisesEmpty, vm.ExerciseStatus);

            var prompt = view.FindControl<TextBox>("LearningExercisePromptInput")!;
            var hint = view.FindControl<TextBox>("LearningExerciseHintInput")!;
            prompt.Text = "Unsaved task";
            hint.Text = "Unsaved hint";
            var title = view.FindControl<TextBox>("LearningSelectedLessonTitleInput")!;
            var renameButton = view.FindControl<Button>("LearningLessonRenameButton")!;
            title.Text = "Renamed first";
            Dispatcher.UIThread.RunJobs();
            var rename = WaitForCommandFinishAsync(vm.RenameLessonCommand);
            _ = Click(window, renameButton);
            await rename;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Renamed first", Assert.IsType<WorkspaceLearningLesson>(lessonList.SelectedItem).Title);
            Assert.Equal("Renamed first", vm.SelectedLesson?.Title);
            Assert.Equal("Unsaved task", prompt.Text);
            Assert.Equal("Unsaved hint", hint.Text);
            Assert.Equal(vm.Copy.ExercisesEmpty, view.FindControl<TextBlock>("LearningExercisesStatus")!.Text);
            Assert.Equal(string.Empty, view.FindControl<TextBlock>("LearningExerciseValidation")!.Text);

            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, prompt.Text);
            Assert.Equal(string.Empty, hint.Text);
            lessonList.SelectedItem = null;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.ExercisesInactive, view.FindControl<TextBlock>("LearningExercisesStatus")!.Text);
            Assert.Equal("Select a lesson first.", view.FindControl<TextBlock>("LearningExercisesStatus")!.Text);
            Assert.Null(vm.SelectedLesson);
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, prompt.Text);
            Assert.Equal(string.Empty, hint.Text);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task EmptyExerciseListKeepsOperationStatusSeparateFromUntouchedDraftHelp()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-empty-feedback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var exercises = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            await lessons.CreateLessonAsync(WorkspaceLearningLesson.Create(path.Id, "Lesson"));
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English,
                lessonStore: lessons, exerciseStore: exercises);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());

            var exercisesStatus = view.FindControl<TextBlock>("LearningExercisesStatus")!;
            var validation = view.FindControl<TextBlock>("LearningExerciseValidation")!;
            var exerciseLoad = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            await exerciseLoad;

            Assert.Equal(vm.Copy.ExercisesEmpty, vm.ExerciseStatus);
            Assert.Equal(vm.Copy.ExercisesEmpty, exercisesStatus.Text);
            Assert.Equal(string.Empty, vm.ExerciseValidationStatus);
            Assert.Equal(string.Empty, validation.Text);

            vm.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.ExercisesEmpty, exercisesStatus.Text);
            Assert.Equal(string.Empty, validation.Text);
            vm.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("There are no exercises for this lesson yet.", exercisesStatus.Text);
            Assert.Equal(string.Empty, validation.Text);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ExerciseListFailureAndInvalidDraftHaveSeparateLocalizedVisibleStatuses()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-failure-feedback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var exerciseStore = new DelayedFirstExerciseListStore((IWorkspaceLearningExerciseStore)session, failFirst: true);
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            await lessons.CreateLessonAsync(WorkspaceLearningLesson.Create(path.Id, "Lesson"));
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English,
                lessonStore: lessons, exerciseStore: exerciseStore);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());

            var exercisesStatus = view.FindControl<TextBlock>("LearningExercisesStatus")!;
            var validation = view.FindControl<TextBlock>("LearningExerciseValidation")!;
            var prompt = view.FindControl<TextBox>("LearningExercisePromptInput")!;
            var exerciseLoad = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            await exerciseStore.ListStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(vm.Copy.ExercisesLoading, exercisesStatus.Text);
            Assert.Equal(string.Empty, validation.Text);
            exerciseStore.ReleaseList.TrySetResult();
            await exerciseLoad;
            Assert.Equal(vm.Copy.ExerciseFailure, vm.ExerciseStatus);
            Assert.Equal(vm.Copy.ExerciseFailure, exercisesStatus.Text);
            Assert.Equal(string.Empty, validation.Text);

            vm.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Die Übung konnte nicht geladen oder gespeichert werden.", exercisesStatus.Text);
            Assert.Equal(string.Empty, validation.Text);
            prompt.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.InvalidExercise, validation.Text);
            Assert.Equal("Die Übung konnte nicht geladen oder gespeichert werden.", exercisesStatus.Text);

            vm.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("The exercise could not be loaded or saved.", exercisesStatus.Text);
            Assert.Equal(vm.Copy.InvalidExercise, validation.Text);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingExerciseCapabilityDisablesOnlyExerciseActions()
    {
        TraceDispatcher("test entry");
        WorkspaceWindowSmokeTests.SetupHeadless();
        TraceDispatcher("after SetupHeadless");
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-unavailable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            _output.WriteLine("[HEADLESS-DIAG] before open synthetic workspace");
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            _output.WriteLine("[HEADLESS-DIAG] after open synthetic workspace");
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            _output.WriteLine("[HEADLESS-DIAG] before create synthetic path");
            await paths.CreateLearningPathAsync(path);
            _output.WriteLine("[HEADLESS-DIAG] after create synthetic path");
            _output.WriteLine("[HEADLESS-DIAG] before create synthetic lesson");
            await lessons.CreateLessonAsync(WorkspaceLearningLesson.Create(path.Id, "Lesson", "Saved text"));
            _output.WriteLine("[HEADLESS-DIAG] after create synthetic lesson");
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            TraceDispatcher("window shown and jobs drained");
            _output.WriteLine("[HEADLESS-DIAG] before wait for paths ready");
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            _output.WriteLine("[HEADLESS-DIAG] after wait for paths ready");
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            _output.WriteLine("[HEADLESS-DIAG] before wait for lesson list");
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            _output.WriteLine("[HEADLESS-DIAG] after wait for lesson list");
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            _output.WriteLine("[HEADLESS-DIAG] before wait for idle");
            await vm.WhenAnyValue(owner => owner.IsBusy).FirstAsync(isBusy => !isBusy).ToTask()
                .WaitAsync(TimeSpan.FromSeconds(5));
            _output.WriteLine("[HEADLESS-DIAG] after wait for idle");

            Assert.True(vm.CanUseLessons);
            Assert.False(vm.CanUseExercises);
            Assert.False(view.FindControl<Button>("LearningExercisesRefreshButton")!.IsEnabled);
            Assert.False(view.FindControl<TextBox>("LearningExercisePromptInput")!.IsEnabled);
            Assert.False(view.FindControl<TextBox>("LearningExerciseHintInput")!.IsEnabled);
            Assert.False(view.FindControl<Button>("LearningExerciseCreateButton")!.IsEnabled);
            Assert.True(view.FindControl<TextBox>("LearningSelectedLessonTextInput")!.IsEnabled);
            Assert.True(view.FindControl<Button>("LearningLessonCompletionButton")!.IsEnabled);
            Assert.Equal(vm.Copy.ExercisesUnavailable, vm.ExerciseStatus);
            _output.WriteLine("[HEADLESS-DIAG] assertions completed");
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedExerciseListFromPriorActivationCannotPopulateReopenedPanel()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-activation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? firstWindow = null;
        Window? secondWindow = null;
        DelayedFirstExerciseListStore? delayed = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var exerciseStore = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            await exerciseStore.CreateExerciseAsync(WorkspaceLearningExercise.Create(lesson.Id, "Saved task"));
            delayed = new DelayedFirstExerciseListStore(exerciseStore, holdSecond: true);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English,
                lessonStore: lessons, exerciseStore: delayed);
            var firstView = new LearningPathsView { DataContext = vm };
            firstWindow = new Window { Content = firstView, Width = 900, Height = 1500 };
            firstWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            firstView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            firstView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            await delayed.ListStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var priorCommandFinished = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            firstWindow.Close();
            firstWindow = null;
            Assert.False(vm.IsActive);
            Assert.Empty(vm.Exercises);
            var reactivatedReady = vm.WhenAnyValue(owner => owner.Status)
                .SkipWhile(status => status != vm.Copy.Loading).FirstAsync(status => status == vm.Copy.Ready).ToTask()
                .WaitAsync(TimeSpan.FromSeconds(5));
            var published = new List<string>();
            vm.Exercises.CollectionChanged += (_, change) =>
            {
                if (change.NewItems is not null)
                    published.AddRange(change.NewItems.Cast<WorkspaceLearningExercise>().Select(exercise => exercise.Prompt));
            };
            var secondView = new LearningPathsView { DataContext = vm };
            secondWindow = new Window { Content = secondView, Width = 900, Height = 1500 };
            secondWindow.Show();
            Dispatcher.UIThread.RunJobs();
            delayed.ReleaseList.TrySetResult();
            await reactivatedReady;
            await priorCommandFinished;
            Assert.Empty(vm.Exercises);
            Assert.Empty(published);
            Assert.False(delayed.SecondListStarted.Task.IsCompleted);

            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            secondView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Assert.Equal(lesson.Id, await delayed.SecondListStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Empty(vm.Exercises);
            Assert.Empty(published);
            // The previous command already completed; the fresh, individually identified call has not.
            var freshTask = delayed.SecondListCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var freshCommandFinished = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            var ready = vm.WhenAnyValue(owner => owner.ExerciseStatus)
                .FirstAsync(status => status == vm.Copy.ExercisesReady).ToTask()
                .WaitAsync(TimeSpan.FromSeconds(5));
            delayed.ReleaseSecondList.TrySetResult();
            var (freshLessonId, freshExercises) = await freshTask;
            Assert.Equal(lesson.Id, freshLessonId);
            Assert.Equal("Saved task", Assert.Single(freshExercises).Prompt);
            await ready;
            await freshCommandFinished;
            Assert.False(vm.HasPendingOperation);
            Assert.Equal(new[] { "Saved task" }, published);
            Assert.Equal("Saved task", Assert.Single(vm.Exercises).Prompt);
            Assert.Equal(lesson.Id, vm.Exercises.Single().LessonId);
        }
        finally
        {
            firstWindow?.Close();
            secondWindow?.Close();
            delayed?.ReleaseList.TrySetResult();
            delayed?.ReleaseSecondList.TrySetResult();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateCreateSuccessAfterAtoBtoARefreshDoesNotReplaceNewExerciseDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-create-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var exercises = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var first = WorkspaceLearningLesson.Create(path.Id, "A");
            var second = WorkspaceLearningLesson.Create(path.Id, "B");
            await lessons.CreateLessonAsync(first);
            await lessons.CreateLessonAsync(second);
            var delayed = new DelayedFirstExerciseCreateStore(exercises);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English,
                lessonStore: lessons, exerciseStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 2).ToTask());
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            var initialList = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            Dispatcher.UIThread.RunJobs();
            await initialList;

            var prompt = view.FindControl<TextBox>("LearningExercisePromptInput")!;
            prompt.Text = "Old target request";
            Dispatcher.UIThread.RunJobs();
            var createButton = view.FindControl<Button>("LearningExerciseCreateButton")!;
            var create = (ReactiveCommand<System.Reactive.Unit, LearningExerciseWriteResult>)createButton.Command!;
            var createFinished = WaitForCommandFinishAsync(create);
            _ = Click(window!, createButton);
            await delayed.CreateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Exercises);
            prompt.Text = "New A draft";
            Dispatcher.UIThread.RunJobs();
            var currentList = WaitForCommandFinishAsync(vm.RefreshExercisesCommand);
            delayed.ReleaseCreate.TrySetResult();
            await createFinished;
            await currentList;

            Assert.Equal("New A draft", vm.ExercisePrompt);
            Assert.Equal("Old target request", Assert.Single(vm.Exercises).Prompt);
            Assert.Equal(first.Id, vm.Exercises.Single().LessonId);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static bool Click(Window window, Control target)
    {
        window.Measure(new Size(900, 1800));
        window.Arrange(new Rect(0, 0, 900, 1800));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
        var keyboard = ReferenceEquals(window.FocusManager?.GetFocusedElement(), target);
        if (keyboard)
        {
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        }
        else
        {
            var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            Assert.True(point.HasValue);
            window.MouseMove(point!.Value, RawInputModifiers.None);
            window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        }
        Dispatcher.UIThread.RunJobs();
        return keyboard;
    }

    private static Task WaitForCommandFinishAsync<T>(ReactiveCommand<System.Reactive.Unit, T> command) => command.IsExecuting
        .Where(running => running).SelectMany(_ => command.IsExecuting.Where(running => !running).Take(1))
        .FirstAsync().ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static Task WaitForStatusAsync(LearningPathsViewModel vm, string expected) => vm
        .WhenAnyValue(owner => owner.Status).FirstAsync(status => status == expected).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static Task WaitForAsync<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(5));

    private sealed class DelayedFirstExerciseListStore(IWorkspaceLearningExerciseStore inner, bool failFirst = false, bool holdSecond = false) : IWorkspaceLearningExerciseStore
    {
        private int _listCount;
        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) =>
            inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) =>
            inner.GetExerciseAsync(exerciseId, cancellationToken);
        public async Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId,
            CancellationToken cancellationToken = default)
        {
            var callNumber = Interlocked.Increment(ref _listCount);
            if (callNumber == 1)
            {
                // In the reactivation test, return an already-read successful result even if the old
                // activation is cancelled, to prove the presentation generation rejects stale data.
                var oldResult = holdSecond
                    ? await inner.ListExercisesAsync(lessonId, CancellationToken.None)
                    : null;
                ListStarted.TrySetResult();
                await ReleaseList.Task;
                if (failFirst) throw new InvalidOperationException("synthetic delayed failure");
                if (oldResult is not null) return oldResult;
            }
            if (holdSecond && callNumber == 2)
            {
                SecondListStarted.TrySetResult(lessonId);
                await ReleaseSecondList.Task.WaitAsync(cancellationToken);
                var result = await inner.ListExercisesAsync(lessonId, cancellationToken);
                SecondListCompleted.TrySetResult((lessonId, result));
                return result;
            }
            return await inner.ListExercisesAsync(lessonId, cancellationToken);
        }
        public Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline,
            string prompt, string? solutionHint, CancellationToken cancellationToken = default) =>
            inner.UpdateExerciseAsync(baseline, prompt, solutionHint, cancellationToken);
        public TaskCompletionSource ListStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> SecondListStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSecondList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<(string LessonId, IReadOnlyList<WorkspaceLearningExercise> Exercises)> SecondListCompleted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class DelayedFirstExerciseCreateStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        private int _createCount;
        public string WorkspaceId => inner.WorkspaceId;
        public async Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _createCount) == 1)
            {
                CreateStarted.TrySetResult();
                await ReleaseCreate.Task;
            }
            await inner.CreateExerciseAsync(exercise, cancellationToken);
        }
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) =>
            inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId,
            CancellationToken cancellationToken = default) => inner.ListExercisesAsync(lessonId, cancellationToken);
        public Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline,
            string prompt, string? solutionHint, CancellationToken cancellationToken = default) =>
            inner.UpdateExerciseAsync(baseline, prompt, solutionHint, cancellationToken);
        public TaskCompletionSource CreateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseCreate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
