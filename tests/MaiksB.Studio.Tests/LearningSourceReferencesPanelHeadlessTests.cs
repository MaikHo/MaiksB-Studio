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
public sealed class LearningSourceReferencesPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite","Headless")]
    public async Task FourExplicitTargetButtonsSaveAndReadSeparateLiteralReferences()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root.FullName,id);
            var path = WorkspaceLearningPath.Create("Path");
            var lesson = WorkspaceLearningLesson.Create(path.Id,"Lesson");
            var exercise = WorkspaceLearningExercise.Create(lesson.Id,"Exercise");
            var card = WorkspaceLearningFlashcard.Create(lesson.Id,"Front","Back");
            await session.CreateLearningPathAsync(path);
            await session.CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(exercise);
            await ((IWorkspaceLearningFlashcardStore)session).CreateFlashcardAsync(card);
            var vm = new LearningPathsViewModel(id,session,UiLanguage.English,lessonStore:session,exerciseStore:session,
                flashcardStore:session,referenceStore:session);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view,Width=900,Height=1800 };
            window.Show();
            await WaitForAsync(() => vm.Paths.Count==1 && !vm.IsBusy && !vm.HasPendingOperation);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem=vm.Paths.Single();
            await WaitForAsync(() => vm.Lessons.Count==1 && !vm.IsBusy && !vm.HasPendingOperation);
            view.FindControl<ListBox>("LearningLessonsList")!.SelectedItem=vm.Lessons.Single();
            await WaitForAsync(() => vm.Exercises.Count==1 && vm.Flashcards.Count==1 && !vm.IsBusy && !vm.HasPendingOperation);
            view.FindControl<ListBox>("LearningExercisesList")!.SelectedItem=vm.Exercises.Single();
            view.FindControl<ListBox>("LearningFlashcardsList")!.SelectedItem=vm.Flashcards.Single();
            Dispatcher.UIThread.RunJobs();
            var input=view.FindControl<TextBox>("LearningReferenceInput")!;
            var save=view.FindControl<Button>("LearningSaveReferences")!;
            Assert.False(save.IsEnabled);
            foreach(var pair in new[]{("LearningLoadPathReferences","Path citation"),("LearningLoadLessonReferences","Lesson citation"),
                ("LearningLoadExerciseReferences","Exercise citation"),("LearningLoadFlashcardReferences","Card citation")})
            {
                await InvokeAsync(view.FindControl<Button>(pair.Item1)!);
                await WaitForAsync(() => vm.CanEditReferences && !vm.IsBusy && !vm.HasPendingOperation);
                Assert.Empty(input.Text!);
                input.Text=pair.Item2+"\nhttps://example.invalid";
                Dispatcher.UIThread.RunJobs();
                await InvokeAsync(save);
                await WaitForAsync(() => vm.ReferenceStatus==vm.ReferenceCopy.Saved && !vm.IsBusy && !vm.HasPendingOperation);
            }
            await InvokeAsync(view.FindControl<Button>("LearningLoadPathReferences")!);
            await WaitForAsync(() => vm.CanEditReferences && !vm.HasPendingOperation);
            Assert.Equal("Path citation\nhttps://example.invalid",input.Text);
            vm.Language=UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Quellenreferenzen speichern",save.Content);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem=null;
            Dispatcher.UIThread.RunJobs();
            Assert.False(save.IsEnabled);
            Assert.Empty(input.Text!);
        }
        finally { window?.Close();root.Delete(recursive:true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateReadAcrossPathAtoBtoADoesNotRestoreOldEditor()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        DelayedReadStore? delayed = null;
        Task? pending = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root.FullName, id);
            var first = WorkspaceLearningPath.Create("First");
            var second = WorkspaceLearningPath.Create("Second");
            await session.CreateLearningPathAsync(first);
            await session.CreateLearningPathAsync(second);
            Assert.True(LearningSourceOwner.TryCreate(LearningSourceOwnerKind.Path, first.Id, null, first.Id, out var owner));
            var store = (IWorkspaceLearningSourceReferenceStore)session;
            var baseline = (await store.ReadAsync(owner!)).Snapshot!;
            Assert.Equal(LearningSourceReferenceStatus.Completed,
                (await new LearningSourceReferenceOperations().SaveAsync(id, store, baseline, ["Old citation"])).Status);
            delayed = new DelayedReadStore(store);
            var vm = new LearningPathsViewModel(id, session, UiLanguage.English, referenceStore: delayed);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1000 };
            window.Show();
            await WaitForAsync(() => vm.Paths.Count == 2 && !vm.IsBusy && !vm.HasPendingOperation);
            var list = view.FindControl<ListBox>("LearningPathsList")!;
            list.SelectedItem = vm.Paths.Single(p => p.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            var load = view.FindControl<Button>("LearningLoadPathReferences")!;
            Assert.True(load.IsEnabled);
            pending = ((ReactiveCommand<Unit, Unit>)load.Command!).Execute().ToTask();
            await delayed.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            list.SelectedItem = vm.Paths.Single(p => p.Id == second.Id);
            Dispatcher.UIThread.RunJobs();
            list.SelectedItem = vm.Paths.Single(p => p.Id == first.Id);
            Dispatcher.UIThread.RunJobs();
            delayed.ReleaseRead.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => !vm.IsBusy && !vm.HasPendingOperation);
            Assert.Empty(vm.ReferenceText);
            Assert.False(vm.CanEditReferences);
            Assert.False(view.FindControl<Button>("LearningSaveReferences")!.IsEnabled);
            await InvokeAsync(load);
            await WaitForAsync(() => vm.CanEditReferences && !vm.HasPendingOperation);
            Assert.Equal("Old citation", vm.ReferenceText);
            Assert.Equal(2, delayed.ReadCount);
        }
        finally
        {
            delayed?.ReleaseRead.TrySetResult();
            if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(5));
            window?.Close();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ForeignWorkspaceReferenceCapabilityIsNeverCalled()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root.FullName, id);
            await session.CreateLearningPathAsync(WorkspaceLearningPath.Create("Path"));
            var other = await WorkspaceStore.OpenAsync(root.FullName, WorkspaceId.Create());
            var foreign = new DelayedReadStore(other);
            var vm = new LearningPathsViewModel(id, session, UiLanguage.English, referenceStore: foreign);
            var view = new LearningPathsView { DataContext = vm };
            window = new Window { Content = view, Width = 900, Height = 1000 };
            window.Show();
            await WaitForAsync(() => vm.Paths.Count == 1 && !vm.IsBusy && !vm.HasPendingOperation);
            view.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.False(view.FindControl<Button>("LearningLoadPathReferences")!.IsEnabled);
            Assert.False(vm.CanSaveReferences);
            Assert.Equal(vm.ReferenceCopy.Unavailable, vm.ReferenceStatus);
            Assert.Equal(0, foreign.ReadCount);
        }
        finally { window?.Close(); root.Delete(recursive: true); }
    }

    private sealed class DelayedReadStore(IWorkspaceLearningSourceReferenceStore store) : IWorkspaceLearningSourceReferenceStore
    {
        internal TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _readCount;
        internal int ReadCount => Volatile.Read(ref _readCount);
        public string WorkspaceId => store.WorkspaceId;
        public async Task<LearningSourceReferenceResult> ReadAsync(LearningSourceOwner owner, CancellationToken token = default)
        {
            if (Interlocked.Increment(ref _readCount) == 1)
            {
                ReadStarted.TrySetResult();
                // Simulate an adapter that can return a response even after the selection has changed.
                await ReleaseRead.Task;
            }
            return await store.ReadAsync(owner, token);
        }
        public Task<LearningSourceReferenceResult> SaveAsync(WorkspaceLearningSourceReferences expected,
            WorkspaceLearningSourceReferences replacement, CancellationToken token = default)
            => store.SaveAsync(expected, replacement, token);
    }

    private static async Task InvokeAsync(Button b)
    {
        Assert.True(b.IsEnabled);
        await ((ReactiveCommand<Unit,Unit>)b.Command!).Execute(Unit.Default).ToTask().WaitAsync(TimeSpan.FromSeconds(10));
    }
    private static async Task WaitForAsync(Func<bool> condition)
    {
        var until=DateTime.UtcNow.AddSeconds(10);
        while(!condition())
        {
            if(DateTime.UtcNow>=until) throw new TimeoutException("Reference editor did not settle.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }
}
