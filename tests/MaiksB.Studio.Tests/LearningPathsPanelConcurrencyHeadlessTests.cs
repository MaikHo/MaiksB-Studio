using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LearningPathsPanelConcurrencyHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedPreRenameListCannotReplaceVisibleRename()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-list-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        DelayedList? delayedRead = null;
        IDisposable? activation = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var inner = (IWorkspaceLearningPathStore)session;
            var original = WorkspaceLearningPath.Create("Original path");
            await inner.CreateLearningPathAsync(original);
            var store = new DelayedListStore(inner);
            var vm = new LearningPathsViewModel(id, store);
            vm.AttachDispatcher(new AvaloniaUiDispatcher());
            var initialReady = vm.WhenAnyValue(owner => owner.Status)
                .FirstAsync(status => status == vm.Copy.Ready).ToTask();
            var view = new LearningPathsView { DataContext = vm };
            activation = vm.Activator.Activate();
            await initialReady.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();

            var list = view.FindControl<ListBox>("LearningPathsList")!;
            var refresh = (ReactiveCommand<Unit, LearningPathListResult>)view.FindControl<Button>("LearningPathsRefreshButton")!.Command!;
            var renameButton = view.FindControl<Button>("LearningPathsRenameButton")!;
            var rename = (ReactiveCommand<Unit, LearningPathWriteResult>)renameButton.Command!;
            var name = view.FindControl<TextBox>("LearningPathsName")!;
            list.SelectedItem = vm.Paths.Single();
            vm.SelectedPath = vm.Paths.Single();
            name.Text = "Renamed path";
            vm.Name = name.Text;
            Dispatcher.UIThread.RunJobs();

            delayedRead = store.DelayNextList();
            var refreshExecution = refresh.Execute().ToTask();
            var capturedSnapshot = await delayedRead.Captured.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Original path", Assert.Single(capturedSnapshot).Name);

            Assert.False(renameButton.IsEnabled);
            Assert.False(await rename.CanExecute.FirstAsync(canExecute => !canExecute).ToTask()
                .WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(store.UpdateStarted.Task.IsCompleted);

            delayedRead.Release.TrySetResult();
            await refreshExecution.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Original path", vm.Paths.Single(path => path.Id == original.Id).Name);
            Assert.True(renameButton.IsEnabled);

            name.Text = "Renamed path";
            vm.Name = name.Text;
            await rename.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await store.UpdateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await vm.WhenAnyValue(owner => owner.IsBusy).FirstAsync(isBusy => !isBusy).ToTask()
                .WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Renamed path", vm.Paths.Single(path => path.Id == original.Id).Name);
            Assert.Equal("Renamed path", (await inner.GetLearningPathAsync(original.Id))!.Name);

            Assert.Equal("Renamed path", vm.Paths.Single(path => path.Id == original.Id).Name);
        }
        finally
        {
            delayedRead?.Release.TrySetResult();
            activation?.Dispose();
            Dispatcher.UIThread.RunJobs();
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WriteCompletedAfterReactivationIsNotReportedAsNewActivationSuccess()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-cycle-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        DelayedUpdateStore? store = null;
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var inner = (IWorkspaceLearningPathStore)session;
            var original = WorkspaceLearningPath.Create("Original path");
            await inner.CreateLearningPathAsync(original);
            store = new DelayedUpdateStore(inner);
            var vm = new LearningPathsViewModel(id, store);
            vm.AttachDispatcher(new AvaloniaUiDispatcher());
            var initialReady = vm.WhenAnyValue(owner => owner.Status)
                .FirstAsync(status => status == vm.Copy.Ready).ToTask();
            var firstView = new LearningPathsView { DataContext = vm };
            var firstActivation = vm.Activator.Activate();
            try
            {
                await initialReady.WaitAsync(TimeSpan.FromSeconds(5));
                Dispatcher.UIThread.RunJobs();

                firstView.FindControl<ListBox>("LearningPathsList")!.SelectedItem = vm.Paths.Single();
                firstView.FindControl<TextBox>("LearningPathsName")!.Text = "Renamed path";
                vm.SelectedPath = vm.Paths.Single();
                vm.Name = "Renamed path";
                Dispatcher.UIThread.RunJobs();
                var rename = (ReactiveCommand<Unit, LearningPathWriteResult>)firstView
                    .FindControl<Button>("LearningPathsRenameButton")!.Command!;
                var renameExecution = rename.Execute().ToTask();
                await store.UpdateStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

                firstActivation.Dispose();
                Assert.False(vm.IsActive);
                var reactivated = vm.WhenAnyValue(owner => owner.IsActive).FirstAsync(active => active).ToTask();
                var newCycleReady = vm.WhenAnyValue(owner => owner.Status)
                    .SkipWhile(status => status != vm.Copy.Loading)
                    .FirstAsync(status => status == vm.Copy.Ready).ToTask();
                using (vm.Activator.Activate())
                {
                    await reactivated.WaitAsync(TimeSpan.FromSeconds(5));
                    store.ReleaseUpdate.TrySetResult();
                    await renameExecution.WaitAsync(TimeSpan.FromSeconds(5));
                    await newCycleReady.WaitAsync(TimeSpan.FromSeconds(5));
                    await vm.WhenAnyValue(owner => owner.IsBusy).FirstAsync(isBusy => !isBusy).ToTask()
                        .WaitAsync(TimeSpan.FromSeconds(5));

                    Assert.NotEqual(vm.Copy.Renamed, vm.Status);
                    Assert.Equal(vm.Copy.Ready, vm.Status);
                    Assert.Equal("Renamed path", (await inner.GetLearningPathAsync(original.Id))!.Name);
                    Assert.Equal("Renamed path", vm.Paths.Single(path => path.Id == original.Id).Name);
                }
            }
            finally
            {
                firstActivation.Dispose();
                store.ReleaseUpdate.TrySetResult();
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class DelayedListStore(IWorkspaceLearningPathStore inner) : IWorkspaceLearningPathStore
    {
        private DelayedList? _nextList;
        public string WorkspaceId => inner.WorkspaceId;
        public TaskCompletionSource UpdateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DelayedList DelayNextList()
        {
            var delayed = new DelayedList();
            if (Interlocked.CompareExchange(ref _nextList, delayed, null) is not null)
                throw new InvalidOperationException("A list delay is already armed.");
            return delayed;
        }

        public Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default) =>
            inner.CreateLearningPathAsync(path, cancellationToken);

        public Task<WorkspaceLearningPath?> GetLearningPathAsync(string pathId, CancellationToken cancellationToken = default) =>
            inner.GetLearningPathAsync(pathId, cancellationToken);

        public async Task<IReadOnlyList<WorkspaceLearningPath>> ListLearningPathsAsync(CancellationToken cancellationToken = default)
        {
            var snapshot = await inner.ListLearningPathsAsync(cancellationToken);
            var delayed = Interlocked.Exchange(ref _nextList, null);
            if (delayed is null) return snapshot;
            delayed.Captured.TrySetResult(snapshot);
            await delayed.Release.Task;
            return snapshot;
        }

        public async Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default)
        {
            UpdateStarted.TrySetResult();
            return await inner.UpdateLearningPathAsync(path, cancellationToken);
        }
    }

    private sealed class DelayedList
    {
        public TaskCompletionSource<IReadOnlyList<WorkspaceLearningPath>> Captured { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class DelayedUpdateStore(IWorkspaceLearningPathStore inner) : IWorkspaceLearningPathStore
    {
        public string WorkspaceId => inner.WorkspaceId;
        public TaskCompletionSource UpdateStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseUpdate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default) =>
            inner.CreateLearningPathAsync(path, cancellationToken);
        public Task<WorkspaceLearningPath?> GetLearningPathAsync(string pathId, CancellationToken cancellationToken = default) =>
            inner.GetLearningPathAsync(pathId, cancellationToken);
        public Task<IReadOnlyList<WorkspaceLearningPath>> ListLearningPathsAsync(CancellationToken cancellationToken = default) =>
            inner.ListLearningPathsAsync(cancellationToken);
        public async Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default)
        {
            UpdateStarted.TrySetResult();
            await ReleaseUpdate.Task;
            return await inner.UpdateLearningPathAsync(path, CancellationToken.None);
        }
    }

}
