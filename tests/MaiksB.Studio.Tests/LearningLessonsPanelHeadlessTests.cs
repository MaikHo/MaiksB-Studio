using System.Reactive;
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
public sealed class LearningLessonsPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ViewBindingsReadAndExplicitlyCreateLiteralLessonForSelectedStablePath()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-panel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var workspaceId = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspaceId);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Path A");
            var otherPath = WorkspaceLearningPath.Create("Path B");
            await paths.CreateLearningPathAsync(path);
            await paths.CreateLearningPathAsync(otherPath);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session);
            var seed = WorkspaceLearningLesson.Create(path.Id, "Existing lesson", "**literal** <script>not html</script>");
            await lessons.Inner.CreateLessonAsync(seed);
            lessons.CreateCalls = 0;

            var vm = new LearningPathsViewModel(workspaceId, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 680, Height = 650 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var pathList = view.FindControl<ListBox>("LearningPathsList")!;
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            var lessonTitle = view.FindControl<TextBox>("LearningLessonTitleInput")!;
            var lessonText = view.FindControl<TextBox>("LearningLessonTextInput")!;
            var create = view.FindControl<Button>("LearningLessonCreateButton")!;
            var detail = view.FindControl<TextBlock>("LearningLessonText")!;
            var status = view.FindControl<TextBlock>("LearningLessonsStatus")!;
            await WaitForAsync(() => vm.Paths.Count == 2);
            Assert.Equal(0, lessons.CreateCalls);

            pathList.SelectedItem = vm.Paths.Single(item => item.Id == path.Id);
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            Assert.Equal(path.Id, lessons.LastListedPathId);
            Assert.Same(vm.Lessons, lessonList.ItemsSource);
            Assert.Equal(0, lessons.CreateCalls);
            lessonList.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(seed.Title, view.FindControl<TextBlock>("LearningLessonTitle")!.Text);
            Assert.Equal(seed.Text, detail.Text);
            Assert.Contains("<script>", detail.Text);

            lessonTitle.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(create.IsEnabled);
            Assert.Equal(vm.Copy.InvalidLesson, status.Text);
            Assert.Equal(0, lessons.CreateCalls);

            lessonTitle.Text = "New manual lesson";
            lessonText.Text = "<b>still text</b>\n$command";
            Dispatcher.UIThread.RunJobs();
            Assert.True(create.IsEnabled);
            Assert.Equal(0, lessons.CreateCalls);
            await ExecuteAsync((ReactiveCommand<Unit, LearningLessonWriteResult>)create.Command!);
            await WaitForAsync(() => vm.Lessons.Count == 2);
            Assert.Equal(1, lessons.CreateCalls);
            Assert.Equal(path.Id, lessons.LastCreatedPathId);
            Assert.Equal("New manual lesson", vm.SelectedLesson!.Title);
            Assert.Equal("<b>still text</b>\n$command", detail.Text);
            Assert.Equal("Lesson created.", status.Text);

            pathList.SelectedItem = vm.Paths.Single(item => item.Id == otherPath.Id);
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.LessonStatus == vm.Copy.LessonsEmpty);
            Assert.Empty(vm.Lessons);
            Assert.Null(vm.SelectedLesson);
            Assert.Equal(string.Empty, vm.LessonTitle);
            Assert.Equal(string.Empty, vm.LessonText);
            Assert.Equal(otherPath.Id, lessons.LastListedPathId);
            Assert.Equal(1, lessons.CreateCalls);

            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LessonProgressOnlyShowsCompleteSavedListAfterSuccessfulRead()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-progress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Progress path");
            var other = WorkspaceLearningPath.Create("Other path");
            await paths.CreateLearningPathAsync(path);
            await paths.CreateLearningPathAsync(other);
            var store = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { FailList = true };
            await store.Inner.CreateLessonAsync(WorkspaceLearningLesson.Create(path.Id, "Completed").WithCompletion(true));
            await store.Inner.CreateLessonAsync(WorkspaceLearningLesson.Create(path.Id, "Open"));
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: store);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 1100 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 2 && !vm.IsBusy);
            var progress = view.FindControl<TextBlock>("LearningLessonProgress")!;
            Assert.False(progress.IsVisible);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single(item => item.Id == path.Id);
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => !vm.IsBusy && vm.LessonStatus == vm.Copy.LessonUnexpectedFailure);
            Assert.False(progress.IsVisible);
            Assert.Empty(vm.LessonProgress);

            // A successful write after a failed list is not proof of the complete set.
            vm.LessonTitle = "New after failed read";
            await ExecuteAsync(vm.CreateLessonCommand);
            await WaitForAsync(() => !vm.IsBusy && vm.Lessons.Count == 1);
            Assert.False(progress.IsVisible);
            Assert.Empty(vm.LessonProgress);
            Assert.Equal(3, (await store.Inner.ListLessonsAsync(path.Id)).Count);

            store.FailList = false;
            await vm.RefreshLessonsCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => !vm.IsBusy && vm.HasLessonProgress);
            Assert.Equal("Loaded lessons: 1 of 3 completed.", progress.Text);
            Assert.True(progress.IsVisible);
            vm.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Geladene Lektionen: 1 von 3 abgeschlossen.", progress.Text);

            store.FailList = true;
            await vm.RefreshLessonsCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => !vm.IsBusy && vm.LessonStatus == vm.Copy.LessonUnexpectedFailure);
            Assert.False(progress.IsVisible);
            store.FailList = false;
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single(item => item.Id == other.Id);
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => !vm.IsBusy && vm.HasLessonProgress);
            Assert.Equal("Geladene Lektionen: 0 von 0 abgeschlossen.", progress.Text);
            window.Close();
            Assert.False(vm.HasLessonProgress);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CompletionButtonExplicitlyTogglesSavedStateAndPreservesLessonDrafts()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-completion-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Completion path");
            await paths.CreateLearningPathAsync(path);
            var original = WorkspaceLearningLesson.Create(path.Id, "Saved title", "Saved body");
            await ((IWorkspaceLearningLessonStore)session).CreateLessonAsync(original);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.Deutsch, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 1100 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            var pathList = view.FindControl<ListBox>("LearningPathsList")!;
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            var button = view.FindControl<Button>("LearningLessonCompletionButton")!;
            var visibleStatus = view.FindControl<TextBlock>("LearningLessonCompletionStatus")!;
            var actionStatus = view.FindControl<TextBlock>("LearningLessonCompletionActionStatus")!;
            var progress = view.FindControl<TextBlock>("LearningLessonProgress")!;
            Assert.False(progress.IsVisible);
            Assert.False(button.IsEnabled);
            Assert.Equal(0, lessons.CompletionCalls);

            pathList.SelectedItem = vm.Paths.Single(item => item.Id == path.Id);
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            lessonList.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Status: Offen", visibleStatus.Text);
            await WaitForAsync(() => vm.HasLessonProgress);
            Assert.Equal("Geladene Lektionen: 0 von 1 abgeschlossen.", progress.Text);
            Assert.Equal("Als abgeschlossen markieren", button.Content);
            Assert.True(button.IsEnabled);
            Assert.Equal(0, lessons.CompletionCalls);

            vm.SelectedLessonTitle = "Unsubmitted title draft";
            vm.SelectedLessonText = "Unsubmitted text draft";
            vm.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Status: Open", visibleStatus.Text);
            Assert.Equal("Mark as completed", button.Content);
            var firstClick = WaitForCommandFinish(vm.SetLessonCompletionCommand);
            Assert.True(Click(window, button));
            await firstClick;
            Assert.Equal(1, lessons.CompletionCalls);
            Assert.Equal(original.Id, lessons.LastCompletionLessonId);
            Assert.True(vm.SelectedLesson!.IsCompleted);
            Assert.Equal(vm.Copy.LessonCompletedStatus, visibleStatus.Text);
            Assert.Equal("Loaded lessons: 1 of 1 completed.", progress.Text);
            Assert.Equal(vm.Copy.MarkLessonOpen, button.Content);
            Assert.Equal(vm.Copy.LessonCompletionSaved, actionStatus.Text);
            Assert.Equal("Unsubmitted title draft", vm.SelectedLessonTitle);
            Assert.Equal("Unsubmitted text draft", vm.SelectedLessonText);
            var completed = (await ((IWorkspaceLearningLessonStore)session).GetLessonAsync(original.Id))!;
            Assert.True(completed.IsCompleted);
            Assert.Equal(original.Title, completed.Title);
            Assert.Equal(original.Text, completed.Text);

            window.Close();

            var reopened = await WorkspaceStore.OpenAsync(root, id);
            var reopenedPaths = (IWorkspaceLearningPathStore)reopened;
            var reopenedLessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)reopened);
            var reopenedVm = new LearningPathsViewModel(id, reopenedPaths, UiLanguage.Deutsch, lessonStore: reopenedLessons);
            var reopenedView = new LearningPathsView { DataContext = reopenedVm };
            var reopenedWindow = new Window { Content = reopenedView, Width = 900, Height = 1100 };
            reopenedWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => reopenedVm.Paths.Count == 1);
            reopenedView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = reopenedVm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => reopenedVm.Lessons.Count == 1);
            reopenedView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = reopenedVm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            var reopenedStatus = reopenedView.FindControl<TextBlock>("LearningLessonCompletionStatus")!;
            var reopenedButton = reopenedView.FindControl<Button>("LearningLessonCompletionButton")!;
            Assert.Equal("Status: Abgeschlossen", reopenedStatus.Text);
            await WaitForAsync(() => reopenedVm.HasLessonProgress);
            Assert.Equal("Geladene Lektionen: 1 von 1 abgeschlossen.", reopenedView.FindControl<TextBlock>("LearningLessonProgress")!.Text);
            Assert.Equal("Wieder als offen markieren", reopenedButton.Content);
            reopenedVm.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Status: Completed", reopenedStatus.Text);
            Assert.Equal("Mark as open", reopenedButton.Content);
            var secondClick = WaitForCommandFinish(reopenedVm.SetLessonCompletionCommand);
            Assert.True(Click(reopenedWindow, reopenedButton));
            await secondClick;
            Assert.Equal(1, lessons.CompletionCalls);
            Assert.Equal(1, reopenedLessons.CompletionCalls);
            Assert.False(reopenedVm.SelectedLesson!.IsCompleted);
            Assert.Equal("Loaded lessons: 0 of 1 completed.", reopenedView.FindControl<TextBlock>("LearningLessonProgress")!.Text);
            Assert.Equal(reopenedVm.Copy.LessonOpenStatus, reopenedStatus.Text);
            Assert.Equal(reopenedVm.Copy.MarkLessonCompleted, reopenedButton.Content);
            Assert.Equal(original.Title, reopenedVm.SelectedLesson.Title);
            Assert.Equal(original.Text, reopenedVm.SelectedLesson.Text);
            reopenedWindow.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedCompletionAndFailureCannotPublishIntoAChangedLessonSelection()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-completion-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Completion race path");
            await paths.CreateLearningPathAsync(path);
            var first = WorkspaceLearningLesson.Create(path.Id, "Lesson A", "A body");
            var second = WorkspaceLearningLesson.Create(path.Id, "Lesson B", "B body");
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayCompletion = true };
            await lessons.Inner.CreateLessonAsync(first);
            await lessons.Inner.CreateLessonAsync(second);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 2);
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            var button = view.FindControl<Button>("LearningLessonCompletionButton")!;
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            var delayed = ExecuteAsync((ReactiveCommand<Unit, LearningLessonWriteResult>)button.Command!);
            await lessons.CompletionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.False(button.IsEnabled);
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            lessons.ReleaseCompletion.TrySetResult();
            Assert.Equal(LearningLessonOperationStatus.Completed, (await delayed).Status);
            Assert.Equal(first.Id, vm.SelectedLesson!.Id);
            Assert.True(vm.SelectedLesson.IsCompleted);
            Assert.Equal(vm.Copy.LessonCompletedStatus, view.FindControl<TextBlock>("LearningLessonCompletionStatus")!.Text);
            Assert.Equal(vm.Copy.MarkLessonOpen, button.Content);
            window.Close();

            var failingId = WorkspaceId.Create();
            var failureRoot = Path.Combine(root, "failure");
            Directory.CreateDirectory(failureRoot);
            var failingSession = await WorkspaceStore.OpenAsync(failureRoot, failingId);
            var failingPaths = (IWorkspaceLearningPathStore)failingSession;
            var failingPath = WorkspaceLearningPath.Create("Failure path");
            await failingPaths.CreateLearningPathAsync(failingPath);
            var failingA = WorkspaceLearningLesson.Create(failingPath.Id, "Failure A");
            var failingB = WorkspaceLearningLesson.Create(failingPath.Id, "Failure B");
            var failingStore = new RecordingLessonStore((IWorkspaceLearningLessonStore)failingSession)
            { DelayCompletion = true, FailDelayedCompletion = true };
            await failingStore.Inner.CreateLessonAsync(failingA);
            await failingStore.Inner.CreateLessonAsync(failingB);
            var failingVm = new LearningPathsViewModel(failingId, failingPaths, UiLanguage.English, lessonStore: failingStore);
            var failingView = new LearningPathsView { DataContext = failingVm };
            var failingWindow = new Window { Content = failingView };
            failingWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => failingVm.Paths.Count == 1);
            failingView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = failingVm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => failingVm.Lessons.Count == 2);
            var failingList = failingView.FindControl<ListBox>("LearningLessonsList")!;
            failingList.SelectedItem = failingVm.Lessons.Single(item => item.Id == failingA.Id);
            Dispatcher.UIThread.RunJobs();
            var failed = ExecuteAsync((ReactiveCommand<Unit, LearningLessonWriteResult>)failingView.FindControl<Button>("LearningLessonCompletionButton")!.Command!);
            await failingStore.CompletionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            failingList.SelectedItem = failingVm.Lessons.Single(item => item.Id == failingB.Id);
            Dispatcher.UIThread.RunJobs();
            failingStore.ReleaseCompletion.TrySetResult();
            Assert.Equal(LearningLessonOperationStatus.NotFound, (await failed).Status);
            Assert.Equal(failingB.Id, failingVm.SelectedLesson!.Id);
            Assert.Equal(string.Empty, failingVm.LessonCompletionStatus);
            Assert.Equal(failingVm.Copy.LessonOpenStatus, failingView.FindControl<TextBlock>("LearningLessonCompletionStatus")!.Text);
            failingWindow.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedCompletionAfterReactivationDoesNotRestoreOldDraftsOrMessageAndReloadsSavedState()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-completion-activation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Activation path");
            await paths.CreateLearningPathAsync(path);
            var original = WorkspaceLearningLesson.Create(path.Id, "Stored lesson title", "Stored lesson text");
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayCompletion = true };
            await lessons.Inner.CreateLessonAsync(original);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 1100 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            vm.SelectedLessonTitle = "Old activation title draft";
            vm.SelectedLessonText = "Old activation text draft";
            var button = view.FindControl<Button>("LearningLessonCompletionButton")!;
            var clickFinish = WaitForCommandFinish(vm.SetLessonCompletionCommand);
            Assert.True(Click(window, button));
            await lessons.CompletionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.False(button.IsEnabled);

            window.Content = new Border();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => !vm.IsActive);
            Assert.Equal(string.Empty, vm.LessonCompletionStatus);
            Assert.Equal(string.Empty, vm.SelectedLessonTitle);
            Assert.Equal(string.Empty, vm.SelectedLessonText);

            window.Content = view;
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.IsActive && vm.Paths.Count == 1);
            Assert.Equal(string.Empty, vm.LessonCompletionStatus);
            Assert.Equal(string.Empty, vm.SelectedLessonTitle);
            Assert.Equal(string.Empty, vm.SelectedLessonText);

            lessons.ReleaseCompletion.TrySetResult();
            await lessons.CompletionFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await clickFinish;
            await WaitForAsync(() => vm.SelectedPath?.Id == path.Id && vm.Lessons.Count == 1 &&
                                     vm.LessonStatus == vm.Copy.LessonsReady);
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(original.Id, vm.SelectedLesson!.Id);
            Assert.True(vm.SelectedLesson.IsCompleted);
            Assert.Equal("Stored lesson title", vm.SelectedLessonTitle);
            Assert.Equal("Stored lesson text", vm.SelectedLessonText);
            Assert.Equal(vm.Copy.LessonCompletedStatus, view.FindControl<TextBlock>("LearningLessonCompletionStatus")!.Text);
            Assert.Equal(vm.Copy.MarkLessonOpen, button.Content);
            Assert.Equal(string.Empty, vm.LessonCompletionStatus);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingOrMismatchedLessonCapabilityNeverCallsLessonStore()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-scope-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var pathStore = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Scoped path");
            await pathStore.CreateLearningPathAsync(path);
            var oldCaller = new LearningPathsViewModel(id, pathStore, UiLanguage.English);
            var oldView = new LearningPathsView { DataContext = oldCaller };
            var oldWindow = new Window { Content = oldView };
            oldWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => oldCaller.Paths.Count == 1);
            Assert.False(oldCaller.CanUseLessons);
            Assert.True(oldView.FindControl<Border>("LearningLessonsPanel")?.IsVisible);
            Assert.Equal(oldCaller.Copy.LessonsUnavailable, oldCaller.LessonStatus);
            oldWindow.Close();

            var recorder = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { WorkspaceIdOverride = WorkspaceId.Create().Value };
            var mismatched = new LearningPathsViewModel(id, pathStore, UiLanguage.English, lessonStore: recorder);
            var view = new LearningPathsView { DataContext = mismatched };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => mismatched.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = mismatched.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.False(mismatched.CanUseLessons);
            Assert.Equal(mismatched.Copy.WorkspaceMismatch, mismatched.LessonStatus);
            Assert.Equal(0, recorder.ListCalls);
            Assert.Equal(0, recorder.CreateCalls);
            Assert.Equal(0, recorder.RenameCalls);
            Assert.False(view.FindControl<Button>("LearningLessonRenameButton")!.IsEnabled);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RenameControlWritesOnceOnlyAfterExplicitSelectionAndKeepsLessonText()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-rename-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var pathA = WorkspaceLearningPath.Create("Path A");
            var pathB = WorkspaceLearningPath.Create("Path B");
            await paths.CreateLearningPathAsync(pathA);
            await paths.CreateLearningPathAsync(pathB);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session);
            var originalA = WorkspaceLearningLesson.Create(pathA.Id, "First", "keep this body");
            var originalB = WorkspaceLearningLesson.Create(pathB.Id, "Second", "other body");
            await lessons.Inner.CreateLessonAsync(originalA);
            await lessons.Inner.CreateLessonAsync(originalB);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 2);
            var pathList = view.FindControl<ListBox>("LearningPathsList")!;
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            var title = view.FindControl<TextBox>("LearningSelectedLessonTitleInput")!;
            var rename = view.FindControl<Button>("LearningLessonRenameButton")!;
            Assert.Equal(0, lessons.RenameCalls);
            Assert.False(rename.IsEnabled);

            pathList.SelectedItem = vm.Paths.Single(path => path.Id == pathA.Id);
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            lessonList.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(originalA.Title, title.Text);
            Assert.Equal(0, lessons.RenameCalls);

            title.Text = string.Empty;
            Dispatcher.UIThread.RunJobs();
            Assert.True(title.IsEnabled);
            Assert.False(rename.IsEnabled);
            Assert.Equal(0, lessons.RenameCalls);
            title.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.True(title.IsEnabled);
            Assert.False(rename.IsEnabled);
            Assert.Equal(0, lessons.RenameCalls);

            title.Text = "  Revised title  ";
            Dispatcher.UIThread.RunJobs();
            Assert.True(title.IsEnabled);
            Assert.True(rename.IsEnabled);
            Assert.Equal(0, lessons.RenameCalls);
            await ExecuteAsync((ReactiveCommand<Unit, LearningLessonWriteResult>)rename.Command!);
            Assert.Equal(1, lessons.RenameCalls);
            Assert.Equal(pathA.Id, lessons.LastRenamedPathId);
            Assert.Equal(originalA.Id, lessons.LastRenamedLessonId);
            Assert.Equal("Revised title", (await lessons.Inner.GetLessonAsync(originalA.Id))!.Title);
            Assert.Equal("keep this body", (await lessons.Inner.GetLessonAsync(originalA.Id))!.Text);
            Assert.Equal("Second", (await lessons.Inner.GetLessonAsync(originalB.Id))!.Title);
            Assert.Equal(vm.Copy.LessonRenamed, view.FindControl<TextBlock>("LearningLessonRenameStatus")!.Text);
            Assert.Equal("Revised title", vm.Lessons.Single(lesson => lesson.Id == originalA.Id).Title);
            Assert.Same(vm.Lessons.Single(lesson => lesson.Id == originalA.Id), vm.SelectedLesson);
            Assert.Equal(string.Empty, vm.LessonTextSaveStatus);

            title.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(rename.IsEnabled);
            Assert.Equal(1, lessons.RenameCalls);
            vm.SelectedLessonTitle = new string('x', 121);
            Assert.False(vm.CanRenameLesson);
            Assert.Equal(1, lessons.RenameCalls);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task TextEditorLoadsSavedTextAndWritesOnlyThroughExplicitSaveIncludingEmptyText()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-text-edit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Text path");
            await paths.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session);
            var original = WorkspaceLearningLesson.Create(path.Id, "Keep title", "saved first line\nsaved second line");
            await lessons.Inner.CreateLessonAsync(original);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1 && !vm.IsBusy && vm.CanRefreshLessons);
            var list = view.FindControl<ListBox>("LearningLessonsList")!;
            var editor = view.FindControl<TextBox>("LearningSelectedLessonTextInput")!;
            var save = view.FindControl<Button>("LearningLessonTextSaveButton")!;
            var status = view.FindControl<TextBlock>("LearningLessonTextSaveStatus")!;
            list.SelectedItem = vm.Lessons.Single(lesson => lesson.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(original.Text, editor.Text);
            Assert.True(editor.AcceptsReturn);
            Assert.Equal(WorkspaceLearningLesson.MaximumTextLength, editor.MaxLength);
            Assert.True(save.IsEnabled);
            Assert.Equal("Save text", save.Content);
            Assert.Equal(0, lessons.TextUpdateCalls);

            editor.Text = "updated first line\nupdated second line";
            var titleEditor = view.FindControl<TextBox>("LearningSelectedLessonTitleInput")!;
            titleEditor.Text = "Unsaved title draft";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, lessons.TextUpdateCalls);
            Assert.Equal(original.Text, (await lessons.Inner.GetLessonAsync(original.Id))!.Text);
            await ExecuteAsync((ReactiveCommand<Unit, LearningLessonWriteResult>)save.Command!);
            Assert.Equal(1, lessons.TextUpdateCalls);
            Assert.Equal(path.Id, lessons.LastTextPathId);
            Assert.Equal(original.Id, lessons.LastTextLessonId);
            var saved = (await lessons.Inner.GetLessonAsync(original.Id))!;
            Assert.Equal("updated first line\nupdated second line", saved.Text);
            Assert.Equal("Keep title", saved.Title);
            Assert.Equal(vm.Copy.LessonTextSaved, status.Text);
            Assert.Equal("Unsaved title draft", titleEditor.Text);
            Assert.Equal(string.Empty, vm.LessonRenameStatus);
            Assert.Same(vm.Lessons.Single(lesson => lesson.Id == original.Id), vm.SelectedLesson);
            await WaitForAsync(() => !vm.IsBusy);

            list.SelectedItem = null;
            Dispatcher.UIThread.RunJobs();
            list.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.SelectedLesson is not null);
            editor.Text = string.Empty;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, vm.SelectedLessonText);
            Assert.True(vm.CanSaveSelectedLessonText, $"active={vm.IsActive}; busy={vm.IsBusy}; path={vm.SelectedPath?.Id}; lesson={vm.SelectedLesson?.Id}; canUse={vm.CanUseLessons}; canEdit={vm.CanEditSelectedLessonText}");
            vm.Language = UiLanguage.Deutsch;
            Assert.Equal("Text speichern", save.Content);
            Assert.True(save.IsEnabled);
            Assert.Equal(1, lessons.TextUpdateCalls);
            await ExecuteAsync((ReactiveCommand<Unit, LearningLessonWriteResult>)save.Command!);
            Assert.Equal(2, lessons.TextUpdateCalls);
            Assert.Null((await lessons.Inner.GetLessonAsync(original.Id))!.Text);
            Assert.Equal("Keep title", (await lessons.Inner.GetLessonAsync(original.Id))!.Title);
            Assert.Equal("Lektionstext gespeichert.", status.Text);
            vm.SelectedLessonText = new string('x', WorkspaceLearningLesson.MaximumTextLength + 1);
            Assert.False(vm.CanSaveSelectedLessonText);
            Assert.False(save.IsEnabled);
            Assert.Equal(2, lessons.TextUpdateCalls);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MismatchedWorkspaceBlocksExplicitTextSave()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-text-scope-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Bound path");
            await paths.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { WorkspaceIdOverride = WorkspaceId.Create().Value };
            var seed = WorkspaceLearningLesson.Create(path.Id, "Existing title", "unchanged");
            await lessons.Inner.CreateLessonAsync(seed);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.CanUseLessons);
            vm.SelectedLesson = seed;
            Assert.False(view.FindControl<TextBox>("LearningSelectedLessonTextInput")!.IsEnabled);
            Assert.False(view.FindControl<Button>("LearningLessonTextSaveButton")!.IsEnabled);
            Assert.Equal(0, lessons.TextUpdateCalls);
            Assert.Equal("unchanged", (await lessons.Inner.GetLessonAsync(seed.Id))!.Text);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedTextSaveUpdatesOnlyOriginalRowAfterAnotherSamePathLessonIsSelected()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-text-selection-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Shared path");
            await paths.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayTextUpdate = true };
            var first = WorkspaceLearningLesson.Create(path.Id, "Lesson A", "body A");
            var second = WorkspaceLearningLesson.Create(path.Id, "Lesson B", "body B");
            await lessons.Inner.CreateLessonAsync(first);
            await lessons.Inner.CreateLessonAsync(second);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 2);
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            var editor = view.FindControl<TextBox>("LearningSelectedLessonTextInput")!;
            var status = view.FindControl<TextBlock>("LearningLessonTextSaveStatus")!;
            lessonList.SelectedItem = vm.Lessons.Single(lesson => lesson.Id == first.Id);
            editor.Text = "saved A body";
            Dispatcher.UIThread.RunJobs();
            var execution = vm.SaveLessonTextCommand.Execute().ToTask();
            await lessons.TextUpdateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            lessonList.SelectedItem = vm.Lessons.Single(lesson => lesson.Id == second.Id);
            editor.Text = "Unsaved B draft";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, vm.LessonTextSaveStatus);
            lessons.ReleaseTextUpdate.TrySetResult();
            var result = await execution.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(LearningLessonOperationStatus.Completed, result.Status);
            Assert.Equal("saved A body", vm.Lessons.Single(lesson => lesson.Id == first.Id).Text);
            Assert.Equal("body B", vm.Lessons.Single(lesson => lesson.Id == second.Id).Text);
            Assert.Equal(second.Id, vm.SelectedLesson!.Id);
            Assert.Equal("Unsaved B draft", editor.Text);
            Assert.Equal(string.Empty, status.Text);
            Assert.Equal("Lesson A", vm.Lessons.Single(lesson => lesson.Id == first.Id).Title);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedTextSaveKeepsExplicitlyEmptySelectionAndOtherDrafts()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-text-empty-selection-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Selection path");
            await paths.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayTextUpdate = true };
            var first = WorkspaceLearningLesson.Create(path.Id, "Lesson A", "body A");
            await lessons.Inner.CreateLessonAsync(first);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            lessonList.SelectedItem = vm.Lessons.Single();
            var editor = view.FindControl<TextBox>("LearningSelectedLessonTextInput")!;
            editor.Text = "saved body";
            Dispatcher.UIThread.RunJobs();
            var execution = vm.SaveLessonTextCommand.Execute().ToTask();
            await lessons.TextUpdateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            lessonList.SelectedItem = null;
            Dispatcher.UIThread.RunJobs();
            vm.SelectedLessonTitle = "Untouched title draft";
            vm.SelectedLessonText = "Untouched text draft";
            lessons.ReleaseTextUpdate.TrySetResult();
            Assert.Equal(LearningLessonOperationStatus.Completed, (await execution.WaitAsync(TimeSpan.FromSeconds(5))).Status);
            Assert.Null(vm.SelectedLesson);
            Assert.Null(lessonList.SelectedItem);
            Assert.Equal("Untouched title draft", vm.SelectedLessonTitle);
            Assert.Equal("Untouched text draft", vm.SelectedLessonText);
            Assert.Equal(string.Empty, vm.LessonRenameStatus);
            Assert.Equal(string.Empty, vm.LessonTextSaveStatus);
            Assert.Equal("saved body", vm.Lessons.Single().Text);
            Assert.Equal("saved body", (await lessons.Inner.GetLessonAsync(first.Id))!.Text);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedTextSaveCannotPublishAfterPanelReactivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-text-reactivate-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayTextUpdate = true };
            var seed = WorkspaceLearningLesson.Create(path.Id, "Lesson", "persisted body");
            await lessons.Inner.CreateLessonAsync(seed);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var firstView = new LearningPathsView { DataContext = vm };
            var firstWindow = new Window { Content = firstView };
            firstWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            firstView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            firstView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            firstView.FindControl<TextBox>("LearningSelectedLessonTextInput")!.Text = "late saved body";
            Dispatcher.UIThread.RunJobs();
            var execution = vm.SaveLessonTextCommand.Execute().ToTask();
            await lessons.TextUpdateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            firstWindow.Close();

            var reopenedView = new LearningPathsView { DataContext = vm };
            var reopenedWindow = new Window { Content = reopenedView };
            reopenedWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.IsActive);
            lessons.ReleaseTextUpdate.TrySetResult();
            await execution.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => vm.Paths.Count == 1 && vm.Lessons.Count == 1);
            reopenedView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            reopenedView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("late saved body", reopenedView.FindControl<TextBox>("LearningSelectedLessonTextInput")!.Text);
            Assert.Equal(string.Empty, reopenedView.FindControl<TextBlock>("LearningLessonTextSaveStatus")!.Text);
            Assert.Equal(1, lessons.TextUpdateCalls);
            reopenedWindow.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedRenameCannotPublishIntoAChangedLessonSelection()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-rename-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var firstPath = WorkspaceLearningPath.Create("First path");
            var secondPath = WorkspaceLearningPath.Create("Second path");
            await paths.CreateLearningPathAsync(firstPath);
            await paths.CreateLearningPathAsync(secondPath);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session);
            var firstLesson = WorkspaceLearningLesson.Create(firstPath.Id, "First lesson", "first body");
            var secondLesson = WorkspaceLearningLesson.Create(secondPath.Id, "Second lesson", "second body");
            await lessons.Inner.CreateLessonAsync(firstLesson);
            await lessons.Inner.CreateLessonAsync(secondLesson);
            lessons.DelayRename = true;
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 2);
            var pathList = view.FindControl<ListBox>("LearningPathsList")!;
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            pathList.SelectedItem = vm.Paths.Single(path => path.Id == firstPath.Id);
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            lessonList.SelectedItem = vm.Lessons.Single();
            var title = view.FindControl<TextBox>("LearningSelectedLessonTitleInput")!;
            title.Text = "Late first title";
            Dispatcher.UIThread.RunJobs();
            var rename = (ReactiveCommand<Unit, LearningLessonWriteResult>)view.FindControl<Button>("LearningLessonRenameButton")!.Command!;
            var execution = rename.Execute().ToTask();
            await lessons.RenameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            pathList.SelectedItem = vm.Paths.Single(path => path.Id == secondPath.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Lessons);
            Assert.Null(vm.SelectedLesson);
            Assert.Equal(string.Empty, title.Text);
            Assert.Equal(string.Empty, view.FindControl<TextBlock>("LearningLessonRenameStatus")!.Text);

            lessons.ReleaseRename.TrySetResult();
            await execution.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => vm.Lessons.Count == 1 && vm.Lessons.Single().Id == secondLesson.Id);
            lessonList.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(secondLesson.Id, vm.SelectedLesson!.Id);
            Assert.Equal("Second lesson", title.Text);
            Assert.Equal(string.Empty, view.FindControl<TextBlock>("LearningLessonRenameStatus")!.Text);
            Assert.Equal("Late first title", (await lessons.Inner.GetLessonAsync(firstLesson.Id))!.Title);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedRenameKeepsSamePathLessonListCurrentWithoutReplacingOtherDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-same-path-rename-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Shared path");
            await paths.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayRename = true };
            var first = WorkspaceLearningLesson.Create(path.Id, "Lesson A", "body A");
            var second = WorkspaceLearningLesson.Create(path.Id, "Lesson B", "body B");
            await lessons.Inner.CreateLessonAsync(first);
            await lessons.Inner.CreateLessonAsync(second);

            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 2);
            var listCalls = lessons.ListCalls;
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            var title = view.FindControl<TextBox>("LearningSelectedLessonTitleInput")!;
            lessonList.SelectedItem = vm.Lessons.Single(lesson => lesson.Id == first.Id);
            title.Text = "Renamed A";
            Dispatcher.UIThread.RunJobs();

            var rename = (ReactiveCommand<Unit, LearningLessonWriteResult>)view.FindControl<Button>("LearningLessonRenameButton")!.Command!;
            var execution = rename.Execute().ToTask();
            await lessons.RenameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            lessonList.SelectedItem = vm.Lessons.Single(lesson => lesson.Id == second.Id);
            vm.SelectedLessonTitle = "Unsaved B draft";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(second.Id, vm.SelectedLesson!.Id);

            lessons.ReleaseRename.TrySetResult();
            var result = await execution.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(LearningLessonOperationStatus.Completed, result.Status);
            Assert.Equal("Renamed A", vm.Lessons.Single(lesson => lesson.Id == first.Id).Title);
            Assert.Equal("Lesson B", vm.Lessons.Single(lesson => lesson.Id == second.Id).Title);
            Assert.Equal(second.Id, vm.SelectedLesson!.Id);
            Assert.Equal("Unsaved B draft", vm.SelectedLessonTitle);
            Assert.Equal(string.Empty, vm.LessonRenameStatus);
            Assert.Equal(listCalls, lessons.ListCalls);

            lessonList.SelectedItem = vm.Lessons.Single(lesson => lesson.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Renamed A", title.Text);
            Assert.Equal("body A", vm.SelectedLessonContent);
            Assert.Equal(listCalls, lessons.ListCalls);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedRenameFailureCannotPublishAfterReactivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-reactivate-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayRename = true, FailDelayedRename = true };
            var original = WorkspaceLearningLesson.Create(path.Id, "Original title", "unchanged");
            await lessons.Inner.CreateLessonAsync(original);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons);
            var firstView = new LearningPathsView { DataContext = vm };
            var firstWindow = new Window { Content = firstView };
            firstWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            firstView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            firstView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            firstView.FindControl<TextBox>("LearningSelectedLessonTitleInput")!.Text = "Stale failure title";
            Dispatcher.UIThread.RunJobs();
            var rename = (ReactiveCommand<Unit, LearningLessonWriteResult>)firstView.FindControl<Button>("LearningLessonRenameButton")!.Command!;
            var execution = rename.Execute().ToTask();
            await lessons.RenameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            firstWindow.Close();
            var newView = new LearningPathsView { DataContext = vm };
            var newWindow = new Window { Content = newView };
            newWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.IsActive);
            lessons.ReleaseRename.TrySetResult();
            await execution.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => vm.Paths.Count == 1 && vm.Lessons.Count == 1);
            newView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            newView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Original title", newView.FindControl<TextBox>("LearningSelectedLessonTitleInput")!.Text);
            Assert.Equal(string.Empty, newView.FindControl<TextBlock>("LearningLessonRenameStatus")!.Text);
            newWindow.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DeactivationClearsLessonsAndReactivationRefreshesCurrentPath()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-reactivate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var pathStore = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Reactivated path");
            await pathStore.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session);
            await lessons.Inner.CreateLessonAsync(WorkspaceLearningLesson.Create(path.Id, "One", "old body"));
            var vm = new LearningPathsViewModel(id, pathStore, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);

            window.Close();
            Assert.Empty(vm.Lessons);
            Assert.Null(vm.SelectedLesson);
            Assert.Equal(string.Empty, vm.LessonTitle);
            Assert.Equal(string.Empty, vm.LessonText);
            Assert.Equal(vm.Copy.LessonsInactive, vm.LessonStatus);

            var reopenedView = new LearningPathsView { DataContext = vm };
            var reopenedWindow = new Window { Content = reopenedView };
            reopenedWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            reopenedView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            Assert.Equal("old body", vm.Lessons.Single().Text);
            Assert.True(vm.IsActive);
            reopenedWindow.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task PathSwitchDiscardsDelayedLessonListAndLoadsOnlyTheCurrentPath()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-late-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var pathStore = (IWorkspaceLearningPathStore)session;
            var first = WorkspaceLearningPath.Create("Delayed path");
            var second = WorkspaceLearningPath.Create("Current path");
            var third = WorkspaceLearningPath.Create("Latest path");
            await pathStore.CreateLearningPathAsync(first);
            await pathStore.CreateLearningPathAsync(second);
            await pathStore.CreateLearningPathAsync(third);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayFirstList = true };
            await lessons.Inner.CreateLessonAsync(WorkspaceLearningLesson.Create(first.Id, "Old lesson", "must not reappear"));
            await lessons.Inner.CreateLessonAsync(WorkspaceLearningLesson.Create(second.Id, "Current lesson", "current content"));
            await lessons.Inner.CreateLessonAsync(WorkspaceLearningLesson.Create(third.Id, "Latest lesson", "latest content"));
            var vm = new LearningPathsViewModel(id, pathStore, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 3);
            var list = view.FindControl<ListBox>("LearningPathsList")!;
            list.SelectedItem = vm.Paths.Single(path => path.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            await lessons.FirstListStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            list.SelectedItem = vm.Paths.Single(path => path.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            list.SelectedItem = vm.Paths.Single(path => path.Id == third.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Lessons);
            Assert.Null(vm.SelectedLesson);
            Assert.Equal(string.Empty, vm.LessonTitle);
            Assert.Equal(string.Empty, vm.LessonText);
            lessons.ReleaseFirstList.TrySetResult();
            await WaitForAsync(() => vm.Lessons.Count == 1 && vm.Lessons.Single().PathId == third.Id);
            Assert.Equal("Latest lesson", vm.Lessons.Single().Title);
            Assert.DoesNotContain(vm.Lessons, item => item.Title == "Old lesson");
            Assert.DoesNotContain(vm.Lessons, item => item.Title == "Current lesson");
            Assert.Equal(third.Id, lessons.LastListedPathId);
            Assert.Equal(2, lessons.ListCalls);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RapidCreateCommandInvocationsProduceExactlyOneWrite()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-double-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var pathStore = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Double path");
            await pathStore.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session) { DelayWrites = true };
            var vm = new LearningPathsViewModel(id, pathStore, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.LessonStatus == vm.Copy.LessonsEmpty);
            view.FindControl<TextBox>("LearningLessonTitleInput")!.Text = "Exactly once";
            Dispatcher.UIThread.RunJobs();
            var command = (ReactiveCommand<Unit, LearningLessonWriteResult>)view.FindControl<Button>("LearningLessonCreateButton")!.Command!;
            command.Execute().Subscribe();
            await lessons.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            command.Execute().Subscribe();
            lessons.ReleaseWrites.TrySetResult();
            await WaitForAsync(() => !vm.IsBusy);
            try { await WaitForAsync(() => vm.Lessons.Count == 1); }
            catch (TimeoutException) { throw new InvalidOperationException($"busy={vm.IsBusy}; count={vm.Lessons.Count}; writes={lessons.CreateCalls}; status={vm.LessonStatus}; selected={vm.SelectedPath?.Id}"); }
            Assert.Equal(1, lessons.CreateCalls);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RejectedCreateDoesNotStrandAdmissionGuardForNextValidCommand()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lesson-admission-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var pathStore = (IWorkspaceLearningPathStore)session;
            var path = WorkspaceLearningPath.Create("Admission path");
            await pathStore.CreateLearningPathAsync(path);
            var lessons = new RecordingLessonStore((IWorkspaceLearningLessonStore)session);
            var vm = new LearningPathsViewModel(id, pathStore, UiLanguage.English, lessonStore: lessons);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            // The empty-list result is published before the shared operation gate is released.
            // Admission is only expected after the initial read has actually settled.
            await WaitForAsync(() => vm.LessonStatus == vm.Copy.LessonsEmpty && !vm.IsBusy && !vm.HasPendingOperation);
            vm.LessonTitle = "Retry after rejection";
            var command = vm.CreateLessonCommand;
            Assert.True(await command.CanExecute.FirstAsync().ToTask());

            using (command.IsExecuting.Where(isExecuting => isExecuting).Take(1).Subscribe(_ =>
                   lessons.WorkspaceIdOverride = WorkspaceId.Create().Value))
            {
                var rejected = await ExecuteAsync(command);
                Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch, rejected.Status);
            }
            Assert.Equal(0, lessons.CreateCalls);

            lessons.WorkspaceIdOverride = null;
            vm.LessonTitle = "Retry after rejection";
            Assert.True(await command.CanExecute.FirstAsync().ToTask());
            var accepted = await ExecuteAsync(command);
            Assert.Equal(LearningLessonOperationStatus.Completed, accepted.Status);
            Assert.Equal(1, lessons.CreateCalls);
            Assert.Single(vm.Lessons);
            Assert.Equal(path.Id, lessons.LastCreatedPathId);
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static Task<LearningLessonWriteResult> ExecuteAsync(ReactiveCommand<Unit, LearningLessonWriteResult> command) =>
        command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static Task WaitForCommandFinish<T>(ReactiveCommand<Unit, T> command) => command.IsExecuting
        .Where(running => running)
        .SelectMany(_ => command.IsExecuting.Where(running => !running).Take(1))
        .FirstAsync().ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static bool Click(Window window, Control target)
    {
        window.Measure(new Size(900, 1100));
        window.Arrange(new Rect(0, 0, 900, 1100));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
        var keyboardActivated = ReferenceEquals(window.FocusManager?.GetFocusedElement(), target);
        if (keyboardActivated)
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
        return keyboardActivated;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("The learning-lesson panel did not reach the expected state.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class RecordingLessonStore : IWorkspaceLearningLessonStore
    {
        private readonly IWorkspaceLearningLessonStore _inner;
        public RecordingLessonStore(IWorkspaceLearningLessonStore inner) => _inner = inner;
        public IWorkspaceLearningLessonStore Inner => _inner;
        public string? WorkspaceIdOverride { get; set; }
        public string WorkspaceId => WorkspaceIdOverride ?? _inner.WorkspaceId;
        public int CreateCalls { get; set; }
        public int RenameCalls { get; private set; }
        public int TextUpdateCalls { get; private set; }
        public int CompletionCalls { get; private set; }
        public string? LastCompletionLessonId { get; private set; }
        public string? LastRenamedPathId { get; private set; }
        public string? LastRenamedLessonId { get; private set; }
        public string? LastTextPathId { get; private set; }
        public string? LastTextLessonId { get; private set; }
        public int ListCalls { get; private set; }
        public string? LastCreatedPathId { get; private set; }
        public string? LastListedPathId { get; private set; }
        public bool DelayWrites { get; set; }
        public bool DelayRename { get; set; }
        public bool DelayTextUpdate { get; set; }
        public bool DelayCompletion { get; set; }
        public bool FailDelayedCompletion { get; set; }
        public bool FailDelayedRename { get; set; }
        public bool DelayFirstList { get; set; }
        public bool FailList { get; set; }
        private int _listCalls;
        public TaskCompletionSource FirstListStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseWrites { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource RenameStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseRename { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource TextUpdateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseTextUpdate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CompletionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CompletionFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default)
        {
            CreateCalls++;
            LastCreatedPathId = lesson.PathId;
            if (DelayWrites) { WriteStarted.TrySetResult(); await ReleaseWrites.Task; }
            await _inner.CreateLessonAsync(lesson, cancellationToken);
        }
        public Task<WorkspaceLearningLesson?> UpdateLessonTitleAsync(string pathId, string lessonId, string title,
            CancellationToken cancellationToken = default)
        {
            RenameCalls++;
            LastRenamedPathId = pathId;
            LastRenamedLessonId = lessonId;
            if (!DelayRename) return _inner.UpdateLessonTitleAsync(pathId, lessonId, title, cancellationToken);
            return DelayedRenameAsync(pathId, lessonId, title);
        }
        public Task<WorkspaceLearningLesson?> UpdateLessonTextAsync(string pathId, string lessonId, string? text,
            CancellationToken cancellationToken = default)
        {
            TextUpdateCalls++;
            LastTextPathId = pathId;
            LastTextLessonId = lessonId;
            return DelayTextUpdate
                ? DelayedTextUpdateAsync(pathId, lessonId, text)
                : _inner.UpdateLessonTextAsync(pathId, lessonId, text, cancellationToken);
        }
        public Task<WorkspaceLearningLesson?> UpdateLessonCompletionAsync(string pathId, string lessonId,
            bool isCompleted, CancellationToken cancellationToken = default)
        {
            CompletionCalls++;
            LastCompletionLessonId = lessonId;
            return DelayCompletion
                ? DelayedCompletionAsync(pathId, lessonId, isCompleted)
                : _inner.UpdateLessonCompletionAsync(pathId, lessonId, isCompleted, cancellationToken);
        }
        private async Task<WorkspaceLearningLesson?> DelayedCompletionAsync(string pathId, string lessonId,
            bool isCompleted)
        {
            CompletionStarted.TrySetResult();
            await ReleaseCompletion.Task;
            if (FailDelayedCompletion) throw new InvalidOperationException("Synthetic delayed completion failure.");
            var updated = await _inner.UpdateLessonCompletionAsync(pathId, lessonId, isCompleted, CancellationToken.None);
            CompletionFinished.TrySetResult();
            return updated;
        }
        private async Task<WorkspaceLearningLesson?> DelayedTextUpdateAsync(string pathId, string lessonId, string? text)
        {
            TextUpdateStarted.TrySetResult();
            await ReleaseTextUpdate.Task;
            return await _inner.UpdateLessonTextAsync(pathId, lessonId, text, CancellationToken.None);
        }
        private async Task<WorkspaceLearningLesson?> DelayedRenameAsync(string pathId, string lessonId, string title)
        {
            RenameStarted.TrySetResult();
            await ReleaseRename.Task;
            if (FailDelayedRename) throw new InvalidOperationException("Synthetic delayed rename failure.");
            return await _inner.UpdateLessonTitleAsync(pathId, lessonId, title, CancellationToken.None);
        }
        public Task<WorkspaceLearningLesson?> GetLessonAsync(string lessonId, CancellationToken cancellationToken = default) => _inner.GetLessonAsync(lessonId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningLesson>> ListLessonsAsync(string pathId, CancellationToken cancellationToken = default)
        {
            ListCalls++;
            LastListedPathId = pathId;
            if (FailList) throw new InvalidOperationException("Synthetic lesson-list failure.");
            if (DelayFirstList && Interlocked.Increment(ref _listCalls) == 1)
                return ListFirstAsync(pathId, cancellationToken);
            return _inner.ListLessonsAsync(pathId, cancellationToken);
        }
        private async Task<IReadOnlyList<WorkspaceLearningLesson>> ListFirstAsync(string pathId, CancellationToken cancellationToken)
        {
            FirstListStarted.TrySetResult();
            await ReleaseFirstList.Task;
            return await _inner.ListLessonsAsync(pathId, cancellationToken);
        }
    }
}
