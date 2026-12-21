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
public sealed class LearningFlashcardsPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RealPanelLoadsCreatesAndShowsPersistedCardsAfterWorkspaceReopen()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var cards = new FailFirstListStore((IWorkspaceLearningFlashcardStore)session);
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons, flashcardStore: cards);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(() => vm.FlashcardStatus == vm.Copy.FlashcardFailure);
            Assert.Empty(vm.Flashcards);
            await ExecuteListAsync((ReactiveCommand<Unit, LearningFlashcardListResult>)
                view.FindControl<Button>("LearningFlashcardsRefreshButton")!.Command!);
            await WaitForAsync(() => vm.FlashcardStatus == vm.Copy.FlashcardsEmpty);

            var front = view.FindControl<TextBox>("LearningFlashcardFrontInput")!;
            var back = view.FindControl<TextBox>("LearningFlashcardBackInput")!;
            var create = view.FindControl<Button>("LearningFlashcardCreateButton")!;
            Assert.False(create.IsEnabled);
            front.Text = " Frage 😀 ";
            back.Text = " Antwort 🧠 ";
            Dispatcher.UIThread.RunJobs();
            Assert.True(create.IsEnabled);
            await ExecuteAsync((ReactiveCommand<Unit, LearningFlashcardWriteResult>)create.Command!);
            await WaitForAsync(() => vm.Flashcards.Count == 1);
            Assert.Equal("Flashcard created.", view.FindControl<TextBlock>("LearningFlashcardsStatus")!.Text);
            Assert.Equal("Frage 😀", vm.Flashcards.Single().Front);
            Assert.Equal("Antwort 🧠", vm.Flashcards.Single().Back);
            Assert.Equal(string.Empty, front.Text);
            Assert.Equal(string.Empty, back.Text);

            window.Close();
            var reopened = await WorkspaceStore.OpenAsync(root, id);
            var reopenedVm = new LearningPathsViewModel(id, (IWorkspaceLearningPathStore)reopened,
                UiLanguage.English, lessonStore: (IWorkspaceLearningLessonStore)reopened,
                flashcardStore: (IWorkspaceLearningFlashcardStore)reopened);
            var reopenedView = new LearningPathsView { DataContext = reopenedVm };
            var reopenedWindow = new Window { Content = reopenedView, Width = 600, Height = 700 };
            reopenedWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => reopenedVm.Paths.Count == 1);
            reopenedView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = reopenedVm.Paths.Single();
            await WaitForAsync(() => reopenedVm.Lessons.Count == 1);
            reopenedView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = reopenedVm.Lessons.Single();
            await WaitForAsync(() => reopenedVm.Flashcards.Count == 1);
            Assert.Equal("Frage 😀", reopenedVm.Flashcards.Single().Front);
            Assert.Equal("Antwort 🧠", reopenedVm.Flashcards.Single().Back);
            reopenedWindow.Close();
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingOrMismatchedCapabilityIsDisabledAndInvalidValuesStayVisible()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);

            var noCapabilityVm = new LearningPathsViewModel(id, paths, lessonStore: lessons);
            var noCapabilityView = new LearningPathsView { DataContext = noCapabilityVm };
            var noCapabilityWindow = new Window { Content = noCapabilityView, Width = 600, Height = 700 };
            noCapabilityWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => noCapabilityVm.Paths.Count == 1);
            noCapabilityView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = noCapabilityVm.Paths.Single();
            await WaitForAsync(() => noCapabilityVm.Lessons.Count == 1);
            noCapabilityView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = noCapabilityVm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.False(noCapabilityView.FindControl<Button>("LearningFlashcardCreateButton")!.IsEnabled);
            Assert.False(noCapabilityView.FindControl<Button>("LearningFlashcardsRefreshButton")!.IsEnabled);
            noCapabilityWindow.Close();

            var mismatched = new WrongWorkspaceFlashcardStore((IWorkspaceLearningFlashcardStore)session);
            var mismatchVm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons, flashcardStore: mismatched);
            var mismatchView = new LearningPathsView { DataContext = mismatchVm };
            var mismatchWindow = new Window { Content = mismatchView, Width = 600, Height = 700 };
            mismatchWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => mismatchVm.Paths.Count == 1);
            mismatchView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = mismatchVm.Paths.Single();
            await WaitForAsync(() => mismatchVm.Lessons.Count == 1);
            mismatchView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = mismatchVm.Lessons.Single();
            Assert.False(mismatchView.FindControl<Button>("LearningFlashcardCreateButton")!.IsEnabled);
            Assert.Equal(mismatchVm.Copy.FlashcardsUnavailable, mismatchVm.FlashcardStatus);
            mismatchWindow.Close();

            var validCapabilityVm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons,
                flashcardStore: (IWorkspaceLearningFlashcardStore)session);
            var validCapabilityView = new LearningPathsView { DataContext = validCapabilityVm };
            var validCapabilityWindow = new Window { Content = validCapabilityView, Width = 600, Height = 700 };
            validCapabilityWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => validCapabilityVm.Paths.Count == 1);
            validCapabilityView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = validCapabilityVm.Paths.Single();
            await WaitForAsync(() => validCapabilityVm.Lessons.Count == 1);
            validCapabilityView.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = validCapabilityVm.Lessons.Single();
            var front = validCapabilityView.FindControl<TextBox>("LearningFlashcardFrontInput")!;
            front.Text = " ";
            validCapabilityView.FindControl<TextBox>("LearningFlashcardBackInput")!.Text = new string('x', WorkspaceLearningFlashcard.MaximumSideLength + 1);
            Dispatcher.UIThread.RunJobs();
            Assert.False(validCapabilityView.FindControl<Button>("LearningFlashcardCreateButton")!.IsEnabled);
            Assert.Equal(" ", front.Text);
            Assert.Equal(WorkspaceLearningFlashcard.MaximumSideLength + 1,
                validCapabilityView.FindControl<TextBox>("LearningFlashcardBackInput")!.Text!.Length);
            Assert.Contains("Both sides", validCapabilityVm.FlashcardValidationStatus, StringComparison.Ordinal);
            validCapabilityVm.Language = UiLanguage.Deutsch;
            Assert.Equal("Karteikarten", validCapabilityVm.Copy.FlashcardsHeading);
            validCapabilityWindow.Close();
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateCreateAcrossLessonAtoBtoADoesNotEraseCurrentDraftOrLeakRows()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        var delayed = default(DelayedCreateStore);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var first = WorkspaceLearningLesson.Create(path.Id, "First");
            var second = WorkspaceLearningLesson.Create(path.Id, "Second");
            await lessons.CreateLessonAsync(first);
            await lessons.CreateLessonAsync(second);
            delayed = new DelayedCreateStore((IWorkspaceLearningFlashcardStore)session);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons, flashcardStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            await WaitForAsync(() => vm.Lessons.Count == 2);
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            await WaitForAsync(() => vm.FlashcardStatus == vm.Copy.FlashcardsEmpty);
            var front = view.FindControl<TextBox>("LearningFlashcardFrontInput")!;
            var back = view.FindControl<TextBox>("LearningFlashcardBackInput")!;
            front.Text = "Saved for first";
            back.Text = "Original back";
            Dispatcher.UIThread.RunJobs();
            var createCommand = (ReactiveCommand<Unit, LearningFlashcardWriteResult>)
                view.FindControl<Button>("LearningFlashcardCreateButton")!.Command!;
            var create = createCommand.Execute().ToTask();
            await delayed.CreateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Flashcards);
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            front.Text = "Current draft";
            back.Text = "Keep this";
            Dispatcher.UIThread.RunJobs();
            delayed.ReleaseCreate.TrySetResult();
            await create.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => vm.Flashcards.Count == 1);
            Assert.Equal("Current draft", vm.FlashcardFront);
            Assert.Equal("Keep this", vm.FlashcardBack);
            Assert.All(vm.Flashcards, card => Assert.Equal(first.Id, card.LessonId));
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Flashcards);
            Assert.Equal(string.Empty, vm.FlashcardFront);
            Assert.Empty(await delayed.ListFlashcardsAsync(second.Id));
            window.Close();
        }
        finally
        {
            delayed?.ReleaseCreate.TrySetResult();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-flashcard-panel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("The flashcard panel did not reach the expected state.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static Task<LearningFlashcardWriteResult> ExecuteAsync(ReactiveCommand<Unit, LearningFlashcardWriteResult> command) =>
        command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
    private static Task<LearningFlashcardListResult> ExecuteListAsync(ReactiveCommand<Unit, LearningFlashcardListResult> command) =>
        command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private sealed class WrongWorkspaceFlashcardStore(IWorkspaceLearningFlashcardStore inner) : IWorkspaceLearningFlashcardStore
    {
        public string WorkspaceId => Guid.NewGuid().ToString("N");
        public Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default) =>
            inner.CreateFlashcardAsync(flashcard, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId,
            CancellationToken cancellationToken = default) => inner.ListFlashcardsAsync(lessonId, cancellationToken);
    }

    private sealed class DelayedCreateStore(IWorkspaceLearningFlashcardStore inner) : IWorkspaceLearningFlashcardStore
    {
        private int _delayNext = 1;
        public string WorkspaceId => inner.WorkspaceId;
        public TaskCompletionSource CreateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseCreate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default)
        {
            await inner.CreateFlashcardAsync(flashcard, cancellationToken);
            if (Interlocked.Exchange(ref _delayNext, 0) != 1) return;
            CreateStarted.TrySetResult();
            await ReleaseCreate.Task;
        }
        public Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId,
            CancellationToken cancellationToken = default) => inner.ListFlashcardsAsync(lessonId, cancellationToken);
    }

    private sealed class FailFirstListStore(IWorkspaceLearningFlashcardStore inner) : IWorkspaceLearningFlashcardStore
    {
        private int _failNext = 1;
        public string WorkspaceId => inner.WorkspaceId;
        public Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default) =>
            inner.CreateFlashcardAsync(flashcard, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId,
            CancellationToken cancellationToken = default) => Interlocked.Exchange(ref _failNext, 0) == 1
                ? Task.FromException<IReadOnlyList<WorkspaceLearningFlashcard>>(new IOException("synthetic store failure"))
                : inner.ListFlashcardsAsync(lessonId, cancellationToken);
    }
}
