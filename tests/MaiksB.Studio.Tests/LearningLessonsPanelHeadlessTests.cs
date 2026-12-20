using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
            window.Close();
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
            await WaitForAsync(() => vm.LessonStatus == vm.Copy.LessonsEmpty);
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
        public int ListCalls { get; private set; }
        public string? LastCreatedPathId { get; private set; }
        public string? LastListedPathId { get; private set; }
        public bool DelayWrites { get; set; }
        public bool DelayFirstList { get; set; }
        private int _listCalls;
        public TaskCompletionSource FirstListStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseWrites { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default)
        {
            CreateCalls++;
            LastCreatedPathId = lesson.PathId;
            if (DelayWrites) { WriteStarted.TrySetResult(); await ReleaseWrites.Task; }
            await _inner.CreateLessonAsync(lesson, cancellationToken);
        }
        public Task<WorkspaceLearningLesson?> UpdateLessonTitleAsync(string pathId, string lessonId, string title,
            CancellationToken cancellationToken = default) => _inner.UpdateLessonTitleAsync(pathId, lessonId, title, cancellationToken);
        public Task<WorkspaceLearningLesson?> GetLessonAsync(string lessonId, CancellationToken cancellationToken = default) => _inner.GetLessonAsync(lessonId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningLesson>> ListLessonsAsync(string pathId, CancellationToken cancellationToken = default)
        {
            ListCalls++;
            LastListedPathId = pathId;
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
