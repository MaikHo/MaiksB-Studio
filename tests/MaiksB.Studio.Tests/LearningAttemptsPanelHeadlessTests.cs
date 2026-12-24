using System.Globalization;
using System.Reactive;
using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LearningAttemptsPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ExplicitAttemptControlsPersistOnlySelectedExerciseAndReopenWithLocalizedHistory()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root.FullName, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var exercises = (IWorkspaceLearningExerciseStore)session;
            var attempts = (IWorkspaceLearningExerciseAttemptStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var first = WorkspaceLearningExercise.Create(lesson.Id, "First");
            var second = WorkspaceLearningExercise.Create(lesson.Id, "Second");
            await paths.CreateLearningPathAsync(path);
            await lessons.CreateLessonAsync(lesson);
            await exercises.CreateExerciseAsync(first);
            await exercises.CreateExerciseAsync(second);

            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons,
                exerciseStore: exercises, attemptStore: attempts);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1800 };
            window.Show();
            await SelectAsync(view, vm, first.Id);
            var correct = view.FindControl<Button>("LearningAttemptCorrectButton")!;
            var incorrect = view.FindControl<Button>("LearningAttemptIncorrectButton")!;
            var unanswered = view.FindControl<Button>("LearningAttemptUnansweredButton")!;
            var input = view.FindControl<TextBox>("LearningNextReviewInput")!;
            Assert.True(correct.IsEnabled);
            Assert.Empty((await attempts.ListAsync(lesson.Id, first.Id)).Attempts);
            input.Text = "not-a-date";
            Dispatcher.UIThread.RunJobs();
            Assert.False(correct.IsEnabled);
            Assert.NotEmpty(vm.AttemptValidation);
            Assert.Empty((await attempts.ListAsync(lesson.Id, first.Id)).Attempts);
            var review = DateTimeOffset.UtcNow.AddDays(2).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            input.Text = review;
            Dispatcher.UIThread.RunJobs();
            Assert.True(correct.IsEnabled);
            await RunButtonAsync(correct);
            await WaitForAsync(() => !vm.IsBusy && !vm.HasPendingOperation && vm.AttemptHistory.Count == 1);
            Assert.Equal(vm.AttemptCopy.Saved, vm.AttemptStatus);
            Assert.Contains("Correct", Assert.Single(vm.AttemptHistory));
            Assert.Contains(review, Assert.Single(vm.AttemptHistory));
            var stored = Assert.Single((await attempts.ListAsync(lesson.Id, first.Id)).Attempts);
            Assert.Equal(LearningExerciseAttemptOutcome.Correct, stored.Outcome);
            Assert.Equal(review, stored.NextReviewAtUtc!.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            Assert.Empty((await attempts.ListAsync(lesson.Id, second.Id)).Attempts);

            // Selecting a different saved row clears old history and review draft.
            view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem = vm.Exercises.Single(row => row.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.AttemptHistory);
            Assert.Empty(vm.NextReviewUtcText);
            await RunButtonAsync(incorrect);
            await WaitForAsync(() => !vm.IsBusy && !vm.HasPendingOperation && vm.AttemptHistory.Count == 1);
            await RunButtonAsync(unanswered);
            await WaitForAsync(() => !vm.IsBusy && !vm.HasPendingOperation && vm.AttemptHistory.Count == 2);
            var secondAttempts = (await attempts.ListAsync(lesson.Id, second.Id)).Attempts;
            Assert.Equal(new[] { LearningExerciseAttemptOutcome.Incorrect, LearningExerciseAttemptOutcome.Unanswered },
                secondAttempts.Select(row => row.Outcome));
            Assert.All(secondAttempts, row => Assert.Null(row.NextReviewAtUtc));
            window.Close();
            window = null;

            // Reopen the real SQLite database, explicitly reload first history, and switch language.
            var reopened = await WorkspaceStore.OpenAsync(root.FullName, id);
            var fresh = new LearningPathsViewModel(id, (IWorkspaceLearningPathStore)reopened, UiLanguage.English,
                lessonStore: (IWorkspaceLearningLessonStore)reopened, exerciseStore: (IWorkspaceLearningExerciseStore)reopened,
                attemptStore: (IWorkspaceLearningExerciseAttemptStore)reopened);
            var freshView = new LearningPathsView { DataContext = fresh };
            window = new Window { Content = freshView, Width = 900, Height = 1800 };
            window.Show();
            await SelectAsync(freshView, fresh, first.Id);
            await RunButtonAsync(freshView.FindControl<Button>("LearningAttemptsRefreshButton")!);
            await WaitForAsync(() => !fresh.IsBusy && !fresh.HasPendingOperation && fresh.AttemptHistory.Count == 1);
            fresh.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Richtig", Assert.Single(fresh.AttemptHistory));
            Assert.Equal("Richtig", freshView.FindControl<Button>("LearningAttemptCorrectButton")!.Content);
            Assert.Equal(stored, Assert.Single((await ((IWorkspaceLearningExerciseAttemptStore)reopened)
                .ListAsync(lesson.Id, first.Id)).Attempts));
        }
        finally
        {
            window?.Close();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedHistoryForOldSelectionCannotPublishAfterSwitch()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        var delayed = new DelayedAttemptStore();
        Task<Unit>? pending = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root.FullName, id);
            var path = WorkspaceLearningPath.Create("Path");
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var a = WorkspaceLearningExercise.Create(lesson.Id, "A");
            var b = WorkspaceLearningExercise.Create(lesson.Id, "B");
            await session.CreateLearningPathAsync(path);
            await session.CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(a);
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(b);
            delayed.WorkspaceId = id.Value;
            var oldAttempt = WorkspaceLearningExerciseAttempt.Create(id, a, LearningExerciseAttemptOutcome.Correct, DateTimeOffset.UtcNow);
            var vm = new LearningPathsViewModel(id, session, UiLanguage.English, lessonStore: session,
                exerciseStore: session, attemptStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view };
            window.Show();
            await SelectAsync(view, vm, a.Id);
            pending = vm.RefreshAttemptsCommand.Execute(Unit.Default).ToTask();
            await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem = vm.Exercises.Single(row => row.Id == b.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(b.Id, vm.SelectedExercise?.Id);
            delayed.Reply.SetResult(new(LearningExerciseAttemptWriteStatus.Completed, [oldAttempt]));
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(vm.AttemptHistory);
            Assert.Empty(vm.NextReviewUtcText);
            Assert.NotEqual(vm.AttemptCopy.Ready, vm.AttemptStatus);
            Assert.Equal(0, delayed.Writes);
        }
        finally
        {
            delayed.Reply.TrySetResult(new(LearningExerciseAttemptWriteStatus.Completed, []));
            if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(5));
            window?.Close();
            root.Delete(recursive: true);
        }
    }

    private sealed class DelayedAttemptStore : IWorkspaceLearningExerciseAttemptStore
    {
        public string WorkspaceId { get; set; } = string.Empty;
        public int Writes { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<LearningExerciseAttemptListResult> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<LearningExerciseAttemptListResult> ListAsync(string lessonId, string exerciseId,
            CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return Reply.Task;
        }
        public Task<LearningExerciseAttemptWriteResult> CreateAsync(WorkspaceLearningExerciseAttempt attempt,
            CancellationToken cancellationToken = default)
        {
            Writes++;
            return Task.FromResult(new LearningExerciseAttemptWriteResult(LearningExerciseAttemptWriteStatus.Completed, attempt));
        }
    }

    private static async Task SelectAsync(LearningPathsView view, LearningPathsViewModel vm, string exerciseId)
    {
        await WaitForAsync(() => vm.Paths.Count == 1 && !vm.IsBusy && !vm.HasPendingOperation);
        view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
        await WaitForAsync(() => vm.Lessons.Count == 1 && !vm.IsBusy && !vm.HasPendingOperation);
        view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
        await WaitForAsync(() => vm.Exercises.Count == 2 && !vm.IsBusy && !vm.HasPendingOperation);
        view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem = vm.Exercises.Single(row => row.Id == exerciseId);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task RunButtonAsync(Button button)
    {
        Assert.True(button.IsEnabled);
        var command = Assert.IsType<ReactiveCommand<Unit, Unit>>(button.Command);
        await command.Execute(Unit.Default).ToTask().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("Learning attempt panel did not settle.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }
}
