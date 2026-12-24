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

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LearningExerciseEditingPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SelectedExerciseEditsOnlyOnSaveAndReopensWithoutChangingNeighborOrCreateDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-edit-" + Guid.NewGuid().ToString("N"));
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
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var target = WorkspaceLearningExercise.Create(lesson.Id, "Original task", "Original hint");
            var neighbor = WorkspaceLearningExercise.Create(lesson.Id, "Neighbor task", null);
            await exercises.CreateExerciseAsync(target);
            await exercises.CreateExerciseAsync(neighbor);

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
            var lessonsList = view.FindControl<ListBox>("LearningLessonsList")!;
            lessonsList.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 2).ToTask());
            await WaitForIdleAsync(vm);
            Dispatcher.UIThread.RunJobs();

            var createPrompt = view.FindControl<TextBox>("LearningExercisePromptInput")!;
            var createHint = view.FindControl<TextBox>("LearningExerciseHintInput")!;
            createPrompt.Text = "Unrelated create draft";
            createHint.Text = "Keep while editing";
            var list = view.FindControl<ListBox>("LearningExercisesList")!;
            var editPrompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            var editHint = view.FindControl<TextBox>("LearningSelectedExerciseHintInput")!;
            var saveButton = view.FindControl<Button>("LearningExerciseEditSaveButton")!;
            var editStatus = view.FindControl<TextBlock>("LearningExerciseEditStatus")!;
            Assert.False(editPrompt.IsEnabled);
            list.SelectedItem = vm.Exercises.Single(item => item.Id == target.Id);
            Dispatcher.UIThread.RunJobs();

            Assert.True(editPrompt.IsEnabled);
            Assert.Equal("Original task", editPrompt.Text);
            Assert.Equal("Original hint", editHint.Text);
            Assert.Equal("Unrelated create draft", createPrompt.Text);
            Assert.Equal("Keep while editing", createHint.Text);
            Assert.Equal("Original task", (await exercises.GetExerciseAsync(target.Id))!.Prompt);
            Assert.True(saveButton.IsEnabled);

            vm.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Aufgabenstellung der ausgewählten Übung", view.FindControl<TextBlock>("LearningExerciseEditPromptLabel")!.Text);
            Assert.Equal("Optionaler Hinweis der ausgewählten Übung", view.FindControl<TextBlock>("LearningExerciseEditHintLabel")!.Text);
            Assert.Equal("Übung speichern", saveButton.Content);
            vm.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Task for the selected exercise", view.FindControl<TextBlock>("LearningExerciseEditPromptLabel")!.Text);
            Assert.Equal("Optional hint for the selected exercise", view.FindControl<TextBlock>("LearningExerciseEditHintLabel")!.Text);
            Assert.Equal("Save exercise", saveButton.Content);

            editPrompt.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(saveButton.IsEnabled);
            Assert.Equal(vm.Copy.InvalidExercise, view.FindControl<TextBlock>("LearningExerciseEditValidation")!.Text);
            editPrompt.Text = "Updated task\nplain text";
            editHint.Text = "Updated hint";
            Dispatcher.UIThread.RunJobs();
            Assert.True(saveButton.IsEnabled);
            Assert.Equal("Original task", (await exercises.GetExerciseAsync(target.Id))!.Prompt);

            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)saveButton.Command!;
            var finished = WaitForCommandFinishAsync(save);
            Click(window, saveButton);
            await finished;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.ExerciseEditSaved, editStatus.Text);
            Assert.Equal("Unrelated create draft", createPrompt.Text);
            Assert.Equal("Keep while editing", createHint.Text);
            Assert.Equal(new[] { target.Id, neighbor.Id }, vm.Exercises.Select(item => item.Id));
            Assert.Equal(target.CreatedAtUtc, vm.Exercises[0].CreatedAtUtc);

            window.Close();
            window = null;
            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            var reopenedExercises = (IWorkspaceLearningExerciseStore)reopened;
            var rows = await reopenedExercises.ListExercisesAsync(lesson.Id);
            Assert.Equal(new[] { target.Id, neighbor.Id }, rows.Select(item => item.Id));
            Assert.Equal("Updated task\nplain text", rows[0].Prompt);
            Assert.Equal("Updated hint", rows[0].SolutionHint);
            Assert.Equal(target.CreatedAtUtc, rows[0].CreatedAtUtc);
            Assert.Equal(neighbor, rows[1]);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task StaleEditKeepsOldDraftUntilExplicitRefreshAndReselection()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-conflict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var inner = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var original = WorkspaceLearningExercise.Create(lesson.Id, "Original");
            await inner.CreateExerciseAsync(original);
            var store = new ConflictOnceStore(inner);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons, exerciseStore: store);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 1).ToTask());
            await WaitForIdleAsync(vm);
            var list = view.FindControl<ListBox>("LearningExercisesList")!;
            list.SelectedItem = vm.Exercises.Single();
            var prompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            var hint = view.FindControl<TextBox>("LearningSelectedExerciseHintInput")!;
            prompt.Text = "My unrebased draft";
            hint.Text = "Local hint";
            var saveButton = view.FindControl<Button>("LearningExerciseEditSaveButton")!;
            Dispatcher.UIThread.RunJobs();
            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)saveButton.Command!;
            var finished = WaitForCommandFinishAsync(save);
            Click(window, saveButton);
            await finished;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.ExerciseEditConflict, view.FindControl<TextBlock>("LearningExerciseEditStatus")!.Text);
            Assert.Equal("External saved version", (await inner.GetExerciseAsync(original.Id))!.Prompt);
            Assert.Equal("My unrebased draft", prompt.Text);
            Assert.Equal(original, vm.SelectedExercise);
            Assert.False(saveButton.IsEnabled);
            Assert.Equal("My unrebased draft", prompt.Text);

            list.SelectedItem = null;
            list.SelectedItem = vm.Exercises.Single(item => item.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.False(saveButton.IsEnabled);
            Assert.Equal(vm.Copy.ExerciseEditConflict, view.FindControl<TextBlock>("LearningExerciseEditStatus")!.Text);
            Assert.NotEqual("External saved version", prompt.Text);

            var refresh = (ReactiveCommand<System.Reactive.Unit, LearningExerciseListResult>)view
                .FindControl<Button>("LearningExercisesRefreshButton")!.Command!;
            await refresh.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(vm.SelectedExercise);
            Assert.Equal(string.Empty, prompt.Text);
            list.SelectedItem = vm.Exercises.Single(item => item.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("External saved version", prompt.Text);
            Assert.True(saveButton.IsEnabled);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateEditAfterAtoBtoASelectionCannotReplaceCurrentDraftOrStatus()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-late-edit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        DelayedUpdateStore? delayed = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var inner = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var otherLesson = WorkspaceLearningLesson.Create(path.Id, "Other lesson");
            await lessons.CreateLessonAsync(lesson);
            await lessons.CreateLessonAsync(otherLesson);
            var first = WorkspaceLearningExercise.Create(lesson.Id, "A original");
            var second = WorkspaceLearningExercise.Create(lesson.Id, "B original");
            var otherLessonExercise = WorkspaceLearningExercise.Create(otherLesson.Id, "Other lesson original");
            await inner.CreateExerciseAsync(first);
            await inner.CreateExerciseAsync(second);
            await inner.CreateExerciseAsync(otherLessonExercise);
            delayed = new DelayedUpdateStore(inner);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons, exerciseStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 2).ToTask());
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == lesson.Id);
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 2).ToTask());
            await WaitForIdleAsync(vm);
            var list = view.FindControl<ListBox>("LearningExercisesList")!;
            var rowA = vm.Exercises.Single(item => item.Id == first.Id);
            var rowB = vm.Exercises.Single(item => item.Id == second.Id);
            list.SelectedItem = rowA;
            var prompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            var hint = view.FindControl<TextBox>("LearningSelectedExerciseHintInput")!;
            prompt.Text = "Late A write";
            hint.Text = "Late hint";
            var saveButton = view.FindControl<Button>("LearningExerciseEditSaveButton")!;
            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)saveButton.Command!;
            var finished = WaitForCommandFinishAsync(save);
            Click(window, saveButton);
            await delayed.UpdateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            list.SelectedItem = rowB;
            prompt.Text = "Current B draft";
            list.SelectedItem = rowA;
            prompt.Text = "Current A draft";
            hint.Text = "Current A hint";
            Dispatcher.UIThread.RunJobs();
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == otherLesson.Id);
            delayed.ReleaseUpdate.TrySetResult();
            await finished;
            await WaitForIdleAsync(vm);
            if (vm.ExerciseStatus != vm.Copy.ExercisesReady)
                await vm.RefreshExercisesCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 1).ToTask());
            await WaitForIdleAsync(vm);
            view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem = vm.Exercises.Single();
            prompt.Text = "Current other lesson draft";
            hint.Text = "Current other lesson hint";
            var otherLessonStatus = view.FindControl<TextBlock>("LearningExerciseEditStatus")!.Text;

            Dispatcher.UIThread.RunJobs();
            Assert.Equal(otherLesson.Id, vm.SelectedLesson?.Id);
            Assert.Equal(otherLessonExercise.Id, vm.SelectedExercise?.Id);
            Assert.Equal("Current other lesson draft", prompt.Text);
            Assert.Equal("Current other lesson hint", hint.Text);
            Assert.Equal(otherLessonStatus, view.FindControl<TextBlock>("LearningExerciseEditStatus")!.Text);
            Assert.NotEqual("Current A draft", prompt.Text);
            Assert.Equal("Late A write", (await inner.GetExerciseAsync(first.Id))!.Prompt);
            Assert.Equal("B original", (await inner.GetExerciseAsync(second.Id))!.Prompt);
            Assert.Equal("Other lesson original", (await inner.GetExerciseAsync(otherLessonExercise.Id))!.Prompt);
        }
        finally
        {
            delayed?.ReleaseUpdate.TrySetResult();
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingExerciseRowKeepsDraftAndShowsVisibleFailure()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var inner = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var saved = WorkspaceLearningExercise.Create(lesson.Id, "Saved");
            await inner.CreateExerciseAsync(saved);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons,
                exerciseStore: new MissingUpdateStore(inner));
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 1).ToTask());
            await WaitForIdleAsync(vm);
            view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem = vm.Exercises.Single();
            var prompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            var status = view.FindControl<TextBlock>("LearningExerciseEditStatus")!;
            prompt.Text = "Draft remains after missing row";
            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)view
                .FindControl<Button>("LearningExerciseEditSaveButton")!.Command!;
            await save.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.ExerciseEditMissing, status.Text);
            Assert.Equal("Draft remains after missing row", prompt.Text);
            Assert.Equal(saved, await inner.GetExerciseAsync(saved.Id));
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task InvalidSelectedExerciseHelpReprojectsWhenLanguageChanges()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-edit-locale-" + Guid.NewGuid().ToString("N"));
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
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            await exercises.CreateExerciseAsync(WorkspaceLearningExercise.Create(lesson.Id, "Saved"));
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons, exerciseStore: exercises);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 1).ToTask());
            await WaitForIdleAsync(vm);
            view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem = vm.Exercises.Single();
            var prompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            var validation = view.FindControl<TextBlock>("LearningExerciseEditValidation")!;
            var saveButton = view.FindControl<Button>("LearningExerciseEditSaveButton")!;
            prompt.Text = string.Empty;
            Dispatcher.UIThread.RunJobs();
            Assert.False(saveButton.IsEnabled);
            Assert.Equal("The task is required; the task and hint can each contain at most 4000 characters.", validation.Text);

            vm.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.InvalidExercise, validation.Text);
            Assert.Equal(vm.Copy.InvalidExercise, vm.ExerciseEditValidationStatus);
            vm.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("The task is required; the task and hint can each contain at most 4000 characters.", validation.Text);
            Assert.False(saveButton.IsEnabled);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task FailedRefreshKeepsConflictLockedUntilSuccessfulRefreshAndSelection()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-failed-refresh-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var inner = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var original = WorkspaceLearningExercise.Create(lesson.Id, "Original");
            await inner.CreateExerciseAsync(original);
            var store = new ConflictAndFailRefreshStore(inner);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons, exerciseStore: store);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 1).ToTask());
            await WaitForIdleAsync(vm);
            var list = view.FindControl<ListBox>("LearningExercisesList")!;
            list.SelectedItem = vm.Exercises.Single();
            var prompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            prompt.Text = "Unbased draft";
            var saveButton = view.FindControl<Button>("LearningExerciseEditSaveButton")!;
            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)saveButton.Command!;
            var finished = WaitForCommandFinishAsync(save);
            Click(window, saveButton);
            await finished;
            Assert.False(saveButton.IsEnabled);
            Assert.Equal(1, store.UpdateCalls);

            store.FailNextList = true;
            var refresh = (ReactiveCommand<System.Reactive.Unit, LearningExerciseListResult>)view
                .FindControl<Button>("LearningExercisesRefreshButton")!.Command!;
            await refresh.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForIdleAsync(vm);
            Assert.Equal(vm.Copy.ExerciseFailure, vm.ExerciseStatus);
            Assert.Single(vm.Exercises);
            list.SelectedItem = vm.Exercises.Single(item => item.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.False(saveButton.IsEnabled);
            Assert.Equal(vm.Copy.ExerciseEditConflict, vm.ExerciseEditStatus);
            Assert.Equal(1, store.UpdateCalls);

            await refresh.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForIdleAsync(vm);
            Assert.Null(vm.SelectedExercise);
            list.SelectedItem = vm.Exercises.Single(item => item.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.True(saveButton.IsEnabled);
            prompt.Text = "Saved after successful refresh";
            var refreshedSave = WaitForCommandFinishAsync(save);
            Click(window, saveButton);
            await refreshedSave;
            Assert.Equal(2, store.UpdateCalls);
            Assert.Equal("Saved after successful refresh", (await inner.GetExerciseAsync(original.Id))!.Prompt);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task TwoConflictsKeepEachExerciseLockedUntilLessonRefresh()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-two-conflicts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var inner = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var first = WorkspaceLearningExercise.Create(lesson.Id, "Original one");
            var second = WorkspaceLearningExercise.Create(lesson.Id, "Original two");
            await inner.CreateExerciseAsync(first);
            await inner.CreateExerciseAsync(second);
            var store = new ConflictEachExerciseStore(inner);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons, exerciseStore: store);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 2).ToTask());
            await WaitForIdleAsync(vm);

            var list = view.FindControl<ListBox>("LearningExercisesList")!;
            var prompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            var saveButton = view.FindControl<Button>("LearningExerciseEditSaveButton")!;
            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)saveButton.Command!;
            list.SelectedItem = vm.Exercises.Single(item => item.Id == first.Id);
            prompt.Text = "Unbased first draft";
            var firstFinished = WaitForCommandFinishAsync(save);
            Click(window, saveButton);
            await firstFinished;
            Assert.Equal(vm.Copy.ExerciseEditConflict, vm.ExerciseEditStatus);
            Assert.False(saveButton.IsEnabled);
            Assert.Equal(1, store.UpdateCalls);

            await WaitForIdleAsync(vm);
            list.SelectedItem = vm.Exercises.Single(item => item.Id == second.Id);
            prompt.Text = "Unbased second draft";
            var secondFinished = WaitForCommandFinishAsync(save);
            Click(window, saveButton);
            await secondFinished;
            Assert.Equal(vm.Copy.ExerciseEditConflict, vm.ExerciseEditStatus);
            Assert.False(saveButton.IsEnabled);
            Assert.Equal(2, store.UpdateCalls);

            await WaitForIdleAsync(vm);
            list.SelectedItem = vm.Exercises.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.ExerciseEditConflict, vm.ExerciseEditStatus);
            Assert.False(saveButton.IsEnabled);
            Assert.Equal(2, store.UpdateCalls);

            var refresh = (ReactiveCommand<System.Reactive.Unit, LearningExerciseListResult>)view
                .FindControl<Button>("LearningExercisesRefreshButton")!.Command!;
            await refresh.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForIdleAsync(vm);
            Assert.Null(vm.SelectedExercise);
            list.SelectedItem = vm.Exercises.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.True(saveButton.IsEnabled);
            Assert.Equal(2, store.UpdateCalls);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateConflictAndExceptionCannotChangeOtherExerciseEditor()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-late-errors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        DelayedErrorStore? delayed = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var inner = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var first = WorkspaceLearningExercise.Create(lesson.Id, "A original");
            var second = WorkspaceLearningExercise.Create(lesson.Id, "B original");
            await inner.CreateExerciseAsync(first);
            await inner.CreateExerciseAsync(second);
            delayed = new DelayedErrorStore(inner);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons, exerciseStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 2).ToTask());
            await WaitForIdleAsync(vm);
            var list = view.FindControl<ListBox>("LearningExercisesList")!;
            var rowA = vm.Exercises.Single(item => item.Id == first.Id);
            var rowB = vm.Exercises.Single(item => item.Id == second.Id);
            var prompt = view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!;
            var hint = view.FindControl<TextBox>("LearningSelectedExerciseHintInput")!;
            var status = view.FindControl<TextBlock>("LearningExerciseEditStatus")!;
            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)view
                .FindControl<Button>("LearningExerciseEditSaveButton")!.Command!;

            list.SelectedItem = rowA;
            prompt.Text = "First pending draft";
            var conflictFinished = WaitForCommandFinishAsync(save);
            Click(window, view.FindControl<Button>("LearningExerciseEditSaveButton")!);
            await delayed.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            list.SelectedItem = rowB;
            prompt.Text = "Current B draft";
            var beforeConflictStatus = status.Text;
            delayed.ReleaseFirst.TrySetResult();
            await conflictFinished;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Current B draft", prompt.Text);
            Assert.Equal(beforeConflictStatus, status.Text);
            Assert.Equal(second.Id, vm.SelectedExercise?.Id);

            list.SelectedItem = rowA;
            prompt.Text = "Second pending draft";
            var exceptionFinished = WaitForCommandFinishAsync(save);
            Click(window, view.FindControl<Button>("LearningExerciseEditSaveButton")!);
            await delayed.SecondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            list.SelectedItem = rowB;
            prompt.Text = "Current B after exception";
            var beforeExceptionStatus = status.Text;
            delayed.ReleaseSecond.TrySetResult();
            await exceptionFinished;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Current B after exception", prompt.Text);
            Assert.Equal(beforeExceptionStatus, status.Text);
            Assert.Equal(second.Id, vm.SelectedExercise?.Id);
            Assert.Equal("A original", (await inner.GetExerciseAsync(first.Id))!.Prompt);
            Assert.Equal("B original", (await inner.GetExerciseAsync(second.Id))!.Prompt);
        }
        finally
        {
            delayed?.ReleaseFirst.TrySetResult();
            delayed?.ReleaseSecond.TrySetResult();
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DeactivationCancelsPendingEditFeedbackAndStoreWork()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercise-cancel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Window? window = null;
        DelayedCommittedUpdateStore? delayed = null;
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var inner = (IWorkspaceLearningExerciseStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var saved = WorkspaceLearningExercise.Create(lesson.Id, "Saved");
            await inner.CreateExerciseAsync(saved);
            delayed = new DelayedCommittedUpdateStore(inner);
            var vm = new LearningPathsViewModel(workspace, paths, UiLanguage.English, lessonStore: lessons, exerciseStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForStatusAsync(vm, vm.Copy.Ready);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Lessons.Count).FirstAsync(count => count == 1).ToTask());
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(vm.WhenAnyValue(owner => owner.Exercises.Count).FirstAsync(count => count == 1).ToTask());
            await WaitForIdleAsync(vm);
            view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem = vm.Exercises.Single();
            view.FindControl<TextBox>("LearningSelectedExercisePromptInput")!.Text = "Cancelled draft";
            var save = (ReactiveCommand<System.Reactive.Unit, LearningExerciseEditResult>)view
                .FindControl<Button>("LearningExerciseEditSaveButton")!.Command!;
            var operation = save.Execute().ToTask();
            await delayed.UpdateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            window.Close();
            Dispatcher.UIThread.RunJobs();
            delayed.ReleaseUpdate.TrySetResult();
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsActive);
            Assert.Empty(vm.ExerciseEditStatus);
            Assert.Equal("Committed before deactivation", (await inner.GetExerciseAsync(saved.Id))!.Prompt);
        }
        finally
        {
            delayed?.ReleaseUpdate.TrySetResult();
            window?.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static Task WaitForStatusAsync(LearningPathsViewModel vm, string expected) => vm
        .WhenAnyValue(owner => owner.Status).FirstAsync(status => status == expected).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static Task WaitForAsync<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(5));

    private static Task WaitForIdleAsync(LearningPathsViewModel vm) => vm.WhenAnyValue(owner => owner.IsBusy)
        .FirstAsync(isBusy => !isBusy).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static Task WaitForCommandFinishAsync<T>(ReactiveCommand<System.Reactive.Unit, T> command) => command.IsExecuting
        .Where(running => running).SelectMany(_ => command.IsExecuting.Where(running => !running).Take(1))
        .FirstAsync().ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static void Click(Window window, Control target)
    {
        window.Measure(new Size(900, 1800));
        window.Arrange(new Rect(0, 0, 900, 1800));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
        if (ReferenceEquals(window.FocusManager?.GetFocusedElement(), target))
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
    }

    private sealed class ConflictOnceStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        private bool _conflict = true;
        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) => inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default) => inner.ListExercisesAsync(lessonId, cancellationToken);
        public async Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline, string prompt, string? solutionHint, CancellationToken cancellationToken = default)
        {
            if (_conflict)
            {
                _conflict = false;
                var external = await inner.UpdateExerciseAsync(baseline, "External saved version", null, cancellationToken);
                Assert.Equal(LearningExerciseOperationStatus.Completed, external.Status);
                return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Stale, null);
            }
            return await inner.UpdateExerciseAsync(baseline, prompt, solutionHint, cancellationToken);
        }
    }

    private sealed class ConflictEachExerciseStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        private readonly HashSet<string> _conflicted = new(StringComparer.Ordinal);
        public string WorkspaceId => inner.WorkspaceId;
        public int UpdateCalls { get; private set; }
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) => inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default) => inner.ListExercisesAsync(lessonId, cancellationToken);
        public async Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline, string prompt, string? solutionHint, CancellationToken cancellationToken = default)
        {
            UpdateCalls++;
            if (_conflicted.Add(baseline.ExerciseId))
            {
                var external = await inner.UpdateExerciseAsync(baseline, "External saved version", null, cancellationToken);
                Assert.Equal(LearningExerciseOperationStatus.Completed, external.Status);
                return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Stale, null);
            }
            return await inner.UpdateExerciseAsync(baseline, prompt, solutionHint, cancellationToken);
        }
    }

    private sealed class DelayedUpdateStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) => inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default) => inner.ListExercisesAsync(lessonId, cancellationToken);
        public async Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline, string prompt, string? solutionHint, CancellationToken cancellationToken = default)
        {
            UpdateStarted.TrySetResult();
            await ReleaseUpdate.Task;
            return await inner.UpdateExerciseAsync(baseline, prompt, solutionHint, cancellationToken);
        }
        public TaskCompletionSource UpdateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseUpdate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class MissingUpdateStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) => inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default) => inner.ListExercisesAsync(lessonId, cancellationToken);
        public Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline, string prompt, string? solutionHint, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.NotFound, null));
    }

    private sealed class DelayedErrorStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        private int _updates;
        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) => inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default) => inner.ListExercisesAsync(lessonId, cancellationToken);
        public async Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline, string prompt, string? solutionHint, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _updates) == 1)
            {
                FirstStarted.TrySetResult();
                await ReleaseFirst.Task;
                return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Stale, null);
            }
            SecondStarted.TrySetResult();
            await ReleaseSecond.Task;
            throw new InvalidOperationException("synthetic late adapter failure");
        }
        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSecond { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ConflictAndFailRefreshStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        private bool _conflict = true;
        public string WorkspaceId => inner.WorkspaceId;
        public int UpdateCalls { get; private set; }
        public bool FailNextList { get; set; }
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) => inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default)
        {
            if (FailNextList)
            {
                FailNextList = false;
                throw new InvalidOperationException("synthetic refresh failure");
            }
            return inner.ListExercisesAsync(lessonId, cancellationToken);
        }
        public async Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline,
            string prompt, string? solutionHint, CancellationToken cancellationToken = default)
        {
            UpdateCalls++;
            if (_conflict)
            {
                _conflict = false;
                var external = await inner.UpdateExerciseAsync(baseline, "External saved version", null, cancellationToken);
                Assert.Equal(LearningExerciseOperationStatus.Completed, external.Status);
                return new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Stale, null);
            }
            return await inner.UpdateExerciseAsync(baseline, prompt, solutionHint, cancellationToken);
        }
    }

    private sealed class DelayedCommittedUpdateStore(IWorkspaceLearningExerciseStore inner) : IWorkspaceLearningExerciseStore
    {
        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default) => inner.CreateExerciseAsync(exercise, cancellationToken);
        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => inner.GetExerciseAsync(exerciseId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default) => inner.ListExercisesAsync(lessonId, cancellationToken);
        public async Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline, string prompt, string? solutionHint, CancellationToken cancellationToken = default)
        {
            var committed = await inner.UpdateExerciseAsync(baseline, "Committed before deactivation", null, cancellationToken);
            UpdateStarted.TrySetResult();
            await ReleaseUpdate.Task;
            return committed;
        }
        public TaskCompletionSource UpdateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseUpdate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
