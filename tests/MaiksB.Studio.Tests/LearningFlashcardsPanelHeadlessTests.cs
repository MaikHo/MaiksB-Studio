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
public sealed class LearningFlashcardsPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RealPanelLoadsCreatesAndShowsPersistedCardsAfterWorkspaceReopen()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        var windows = new List<Window>();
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
            windows.Add(window);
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
            windows.Add(reopenedWindow);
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
        finally
        {
            CloseWindows(windows);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingOrMismatchedCapabilityIsDisabledAndInvalidValuesStayVisible()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        var windows = new List<Window>();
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
            windows.Add(noCapabilityWindow);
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
            windows.Add(mismatchWindow);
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
            windows.Add(validCapabilityWindow);
            validCapabilityWindow.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => validCapabilityVm.Paths.Count == 1);
            validCapabilityView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = validCapabilityVm.Paths.Single();
            await WaitForAsync(() => validCapabilityVm.Lessons.Count == 1);
            var validLessonList = validCapabilityView.FindControl<ListBox>("LearningLessonsList")!;
            validLessonList.SelectedItem = validCapabilityVm.Lessons.Single();
            var front = validCapabilityView.FindControl<TextBox>("LearningFlashcardFrontInput")!;
            await WaitForAsync(() => front.IsEnabled);
            validLessonList.SelectedItem = null;
            Dispatcher.UIThread.RunJobs();
            Assert.False(front.IsEnabled);
            validLessonList.SelectedItem = validCapabilityVm.Lessons.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.True(front.IsEnabled);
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
        finally
        {
            CloseWindows(windows);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateCreateAcrossLessonAtoBtoADoesNotEraseCurrentDraftOrLeakRows()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        var windows = new List<Window>();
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
            windows.Add(window);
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
            CloseWindows(windows);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task FlashcardRefreshesQueuedBehindAnotherPanelOperationOnlyReadTheFinalSelection()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        var delayed = default(ObservedGateFlashcardStore);
        Window? window = null;
        Task? create = null;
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
            delayed = new ObservedGateFlashcardStore((IWorkspaceLearningFlashcardStore)session);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons, flashcardStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 600, Height = 700 };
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
            front.Text = "Explicit first card";
            back.Text = "Saved once";
            Dispatcher.UIThread.RunJobs();
            var createButton = view.FindControl<Button>("LearningFlashcardCreateButton")!;
            var createCommand = (ReactiveCommand<Unit, LearningFlashcardWriteResult>)createButton.Command!;
            create = createCommand.IsExecuting.SkipWhile(isExecuting => !isExecuting)
                .FirstAsync(isExecuting => !isExecuting).ToTask();
            Click(window, createButton);
            await delayed.CreateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // The create is an actual outstanding operation holding the panel's shared gate.
            // Record only store calls; no elapsed-time inference is used to decide which reads occurred.
            delayed.ClearReads();
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(delayed.ReadLessonIds);
            Assert.Empty(vm.Flashcards);
            front.Text = "Current A draft";
            back.Text = "Must remain";
            Dispatcher.UIThread.RunJobs();

            var refreshesDrained = vm.RefreshFlashcardsCommand.IsExecuting
                .SkipWhile(isExecuting => !isExecuting)
                .FirstAsync(isExecuting => !isExecuting).ToTask();
            delayed.ReleaseCreate.TrySetResult();
            await create.WaitAsync(TimeSpan.FromSeconds(5));
            await refreshesDrained.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => vm.FlashcardStatus == vm.Copy.FlashcardsReady && !vm.IsBusy);

            Assert.Equal(new[] { first.Id }, delayed.ReadLessonIds);
            Assert.Single(await delayed.ListFlashcardsAsync(first.Id));
            Assert.Empty(await delayed.ListFlashcardsAsync(second.Id));
            Assert.Equal("Current A draft", front.Text);
            Assert.Equal("Must remain", back.Text);
            Assert.Equal(1, delayed.CreateCalls);
        }
        finally
        {
            delayed?.ReleaseCreate.TrySetResult();
            if (create is not null)
            {
                try { await create.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception) { }
            }
            window?.Close();
            Dispatcher.UIThread.RunJobs();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SelectedCardEditUpdatesExistingIdentityAndRejectsStaleBaselineUntilRefresh()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        Window? window = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var cards = (IWorkspaceLearningFlashcardStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await lessons.CreateLessonAsync(lesson);
            var original = WorkspaceLearningFlashcard.Create(lesson.Id, "Original front", "Original back");
            var other = WorkspaceLearningFlashcard.Create(lesson.Id, "Other front", "Other back");
            await cards.CreateFlashcardAsync(original);
            await cards.CreateFlashcardAsync(other);

            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons, flashcardStore: cards);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            await WaitForAsync(() => vm.Lessons.Count == 1);
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem = vm.Lessons.Single();
            await WaitForAsync(() => vm.Flashcards.Count == 2 && !vm.IsBusy);
            var list = view.FindControl<ListBox>("LearningFlashcardsList")!;
            var front = view.FindControl<TextBox>("LearningSelectedFlashcardFrontInput")!;
            var back = view.FindControl<TextBox>("LearningSelectedFlashcardBackInput")!;
            var save = view.FindControl<Button>("LearningFlashcardEditSaveButton")!;
            var command = (ReactiveCommand<Unit, LearningFlashcardEditResult>)save.Command!;
            Assert.False(save.IsEnabled);
            list.SelectedItem = vm.Flashcards.Single(card => card.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(original.Front, front.Text);
            Assert.Equal(original.Back, back.Text);
            front.Text = " ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(save.IsEnabled);
            Assert.Contains("Both sides", vm.FlashcardEditValidationStatus, StringComparison.Ordinal);
            front.Text = " Updated 😀 ";
            back.Text = " Updated answer ";
            // An unrelated create draft must never be repurposed as this editor.
            view.FindControl<TextBox>("LearningFlashcardFrontInput")!.Text = "Separate unsaved draft";
            Dispatcher.UIThread.RunJobs();
            Assert.True(save.IsEnabled);
            Assert.Equal(original, (await cards.ListFlashcardsAsync(lesson.Id)).Single(card => card.Id == original.Id));
            var saved = await command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(LearningFlashcardOperationStatus.Completed, saved.Status);
            await WaitForAsync(() => !vm.IsBusy && vm.FlashcardEditStatus == vm.Copy.FlashcardEditSaved);
            Assert.Equal(original.Id, vm.SelectedFlashcard?.Id);
            Assert.Equal(original.CreatedAtUtc, vm.SelectedFlashcard?.CreatedAtUtc);
            Assert.Equal("Updated 😀", front.Text);
            Assert.Equal("Updated answer", back.Text);
            Assert.Equal("Separate unsaved draft", vm.FlashcardFront);
            Assert.Equal(other, (await cards.ListFlashcardsAsync(lesson.Id)).Single(card => card.Id == other.Id));

            var external = await cards.UpdateFlashcardAsync(LearningFlashcardEditBaseline.Capture(id, saved.Flashcard!),
                "External change", "External answer");
            Assert.Equal(LearningFlashcardOperationStatus.Completed, external.Status);
            front.Text = "Stale edit";
            Dispatcher.UIThread.RunJobs();
            Assert.True(save.IsEnabled);
            var conflict = await command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(LearningFlashcardOperationStatus.Stale, conflict.Status);
            await WaitForAsync(() => !vm.IsBusy && vm.FlashcardEditStatus == vm.Copy.FlashcardEditConflict);
            Assert.False(save.IsEnabled);
            vm.Language = UiLanguage.Deutsch;
            Assert.Equal(vm.Copy.FlashcardEditConflict, vm.FlashcardEditStatus);
            list.SelectedItem = vm.Flashcards.Single(card => card.Id == other.Id);
            list.SelectedItem = vm.Flashcards.Single(card => card.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.False(save.IsEnabled);
            Assert.Equal(vm.Copy.FlashcardEditConflict, vm.FlashcardEditStatus);
            await ExecuteListAsync(vm.RefreshFlashcardsCommand);
            await WaitForAsync(() => !vm.IsBusy);
            list.SelectedItem = vm.Flashcards.Single(card => card.Id == original.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("External change", front.Text);
            Assert.Equal("External answer", back.Text);
            Assert.True(save.IsEnabled);
            var reopened = await WorkspaceStore.OpenAsync(root, id);
            var persisted = await ((IWorkspaceLearningFlashcardStore)reopened).ListFlashcardsAsync(lesson.Id);
            Assert.Equal(2, persisted.Count);
            Assert.Equal("External change", persisted.Single(card => card.Id == original.Id).Front);
        }
        finally
        {
            window?.Close();
            Dispatcher.UIThread.RunJobs();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedCardEditCannotPublishToAnotherLesson()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = NewRoot();
        Window? window = null;
        DelayedEditStore? delayed = null;
        Task<LearningFlashcardEditResult>? write = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var paths = (IWorkspaceLearningPathStore)session;
            var lessons = (IWorkspaceLearningLessonStore)session;
            var cards = (IWorkspaceLearningFlashcardStore)session;
            var path = WorkspaceLearningPath.Create("Path");
            await paths.CreateLearningPathAsync(path);
            var first = WorkspaceLearningLesson.Create(path.Id, "A");
            var second = WorkspaceLearningLesson.Create(path.Id, "B");
            await lessons.CreateLessonAsync(first);
            await lessons.CreateLessonAsync(second);
            var cardA = WorkspaceLearningFlashcard.Create(first.Id, "A front", "A back");
            var cardB = WorkspaceLearningFlashcard.Create(second.Id, "B front", "B back");
            await cards.CreateFlashcardAsync(cardA);
            await cards.CreateFlashcardAsync(cardB);
            delayed = new DelayedEditStore(cards);
            var vm = new LearningPathsViewModel(id, paths, UiLanguage.English, lessonStore: lessons, flashcardStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 600, Height = 700 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await WaitForAsync(() => vm.Paths.Count == 1);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            await WaitForAsync(() => vm.Lessons.Count == 2);
            var lessonList = view.FindControl<ListBox>("LearningLessonsList")!;
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == first.Id);
            await WaitForAsync(() => vm.Flashcards.Count == 1 && !vm.IsBusy);
            var cardList = view.FindControl<ListBox>("LearningFlashcardsList")!;
            cardList.SelectedItem = vm.Flashcards.Single();
            view.FindControl<TextBox>("LearningSelectedFlashcardFrontInput")!.Text = "Committed A";
            Dispatcher.UIThread.RunJobs();
            write = vm.SaveFlashcardEditCommand.Execute().ToTask();
            await delayed.EditStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(vm.CanSaveFlashcardEdit);
            lessonList.SelectedItem = vm.Lessons.Single(item => item.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(vm.SelectedFlashcard);
            Assert.Empty(vm.Flashcards);
            delayed.ReleaseEdit.TrySetResult();
            Assert.Equal(LearningFlashcardOperationStatus.Completed,
                (await write.WaitAsync(TimeSpan.FromSeconds(5))).Status);
            await WaitForAsync(() => vm.Flashcards.Count == 1 && !vm.IsBusy);
            Assert.Equal(cardB.Id, vm.Flashcards.Single().Id);
            Assert.Equal(string.Empty, vm.FlashcardEditStatus);
            cardList.SelectedItem = vm.Flashcards.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("B front", vm.FlashcardEditFront);
            Assert.Equal("B back", vm.FlashcardEditBack);
            Assert.Equal("Committed A", (await cards.ListFlashcardsAsync(first.Id)).Single().Front);
            Assert.Equal(cardB, (await cards.ListFlashcardsAsync(second.Id)).Single());
            Assert.Equal(1, delayed.EditCalls);
        }
        finally
        {
            delayed?.ReleaseEdit.TrySetResult();
            if (write is not null)
            {
                try { await write.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception) { }
            }
            window?.Close();
            Dispatcher.UIThread.RunJobs();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private sealed class DelayedEditStore(IWorkspaceLearningFlashcardStore inner) : IWorkspaceLearningFlashcardStore
    {
        public string WorkspaceId => inner.WorkspaceId;
        public TaskCompletionSource EditStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseEdit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int EditCalls { get; private set; }
        public Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default) =>
            inner.CreateFlashcardAsync(flashcard, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId,
            CancellationToken cancellationToken = default) => inner.ListFlashcardsAsync(lessonId, cancellationToken);
        public async Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(LearningFlashcardEditBaseline baseline,
            string front, string back, CancellationToken cancellationToken = default)
        {
            EditCalls++;
            EditStarted.TrySetResult();
            await ReleaseEdit.Task.WaitAsync(cancellationToken);
            return await inner.UpdateFlashcardAsync(baseline, front, back, cancellationToken);
        }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-flashcard-panel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void CloseWindows(IEnumerable<Window> windows)
    {
        foreach (var window in windows)
            if (window.IsVisible) window.Close();
        Dispatcher.UIThread.RunJobs();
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

    private sealed class WrongWorkspaceFlashcardStore(IWorkspaceLearningFlashcardStore inner) : IWorkspaceLearningFlashcardStore
    {
        public string WorkspaceId => Guid.NewGuid().ToString("N");
        public Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default) =>
            inner.CreateFlashcardAsync(flashcard, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId,
            CancellationToken cancellationToken = default) => inner.ListFlashcardsAsync(lessonId, cancellationToken);
        public Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(LearningFlashcardEditBaseline baseline,
            string front, string back, CancellationToken cancellationToken = default) =>
            inner.UpdateFlashcardAsync(baseline, front, back, cancellationToken);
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
        public Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(LearningFlashcardEditBaseline baseline,
            string front, string back, CancellationToken cancellationToken = default) =>
            inner.UpdateFlashcardAsync(baseline, front, back, cancellationToken);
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
        public Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(LearningFlashcardEditBaseline baseline,
            string front, string back, CancellationToken cancellationToken = default) =>
            inner.UpdateFlashcardAsync(baseline, front, back, cancellationToken);
    }

    private sealed class ObservedGateFlashcardStore(IWorkspaceLearningFlashcardStore inner) : IWorkspaceLearningFlashcardStore
    {
        private readonly object _readLock = new();
        private readonly List<string> _readLessonIds = [];
        private int _createCalls;
        public string WorkspaceId => inner.WorkspaceId;
        public TaskCompletionSource CreateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseCreate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> ReadLessonIds { get { lock (_readLock) return _readLessonIds.ToArray(); } }
        public int CreateCalls => Volatile.Read(ref _createCalls);
        public void ClearReads() { lock (_readLock) _readLessonIds.Clear(); }
        public async Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _createCalls);
            await inner.CreateFlashcardAsync(flashcard, cancellationToken);
            CreateStarted.TrySetResult();
            await ReleaseCreate.Task;
        }
        public async Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId,
            CancellationToken cancellationToken = default)
        {
            lock (_readLock) _readLessonIds.Add(lessonId);
            return await inner.ListFlashcardsAsync(lessonId, cancellationToken);
        }
        public Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(LearningFlashcardEditBaseline baseline,
            string front, string back, CancellationToken cancellationToken = default) =>
            inner.UpdateFlashcardAsync(baseline, front, back, cancellationToken);
    }
}
