using System.Reactive;
using System.Reactive.Threading.Tasks;
using System.Reactive.Linq;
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
public sealed class LearningPathsPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task BoundPanelListsCreatesSelectsRenamesValidatesAndStaysInItsWorkspace()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-panel-" + Guid.NewGuid().ToString("N"));
        var firstRoot = Path.Combine(root, "first");
        var secondRoot = Path.Combine(root, "second");
        Directory.CreateDirectory(firstRoot);
        Directory.CreateDirectory(secondRoot);
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(firstRoot, firstId);
            var second = await WorkspaceStore.OpenAsync(secondRoot, secondId);
            var firstPaths = (IWorkspaceLearningPathStore)first;
            var secondPaths = (IWorkspaceLearningPathStore)second;
            var seed = WorkspaceLearningPath.Create("Existing path");
            await firstPaths.CreateLearningPathAsync(seed);
            var vm = new LearningPathsViewModel(firstId, firstPaths, UiLanguage.English);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var list = view.FindControl<ListBox>("LearningPathsList")!;
            var name = view.FindControl<TextBox>("LearningPathsName")!;
            var create = view.FindControl<Button>("LearningPathsCreateButton")!;
            var rename = view.FindControl<Button>("LearningPathsRenameButton")!;
            var status = view.FindControl<TextBlock>("LearningPathsStatus")!;
            await WaitForAsync(() => vm.Paths.Count == 1);
            Assert.Same(vm.Paths, list.ItemsSource);
            Assert.Equal("Existing path", Assert.IsType<WorkspaceLearningPath>(Assert.Single(vm.Paths)).Name);

            list.SelectedItem = vm.Paths.Single();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(seed.Id, vm.SelectedPath!.Id);
            Assert.Equal(seed.Name, name.Text);

            name.Text = "New path";
            Dispatcher.UIThread.RunJobs();
            Assert.True(create.IsEnabled);
            await ExecuteAsync((ReactiveCommand<Unit, LearningPathWriteResult>)create.Command!);
            await WaitForAsync(() => vm.Paths.Count == 2);
            Assert.Contains(vm.Paths, path => path.Name == "New path");
            Assert.Contains("created", status.Text!, StringComparison.OrdinalIgnoreCase);

            list.SelectedItem = vm.Paths.Single(path => path.Id == seed.Id);
            Dispatcher.UIThread.RunJobs();
            name.Text = "Renamed path";
            Dispatcher.UIThread.RunJobs();
            Assert.True(rename.IsEnabled);
            await ExecuteAsync((ReactiveCommand<Unit, LearningPathWriteResult>)rename.Command!);
            await WaitForAsync(() => vm.Paths.Single(path => path.Id == seed.Id).Name == "Renamed path");
            Assert.Equal("Renamed path", name.Text);
            Assert.Equal("Renamed path", (await firstPaths.GetLearningPathAsync(seed.Id))!.Name);
            Assert.Empty(await secondPaths.ListLearningPathsAsync());

            name.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("   ", vm.Name);
            Assert.False(create.Command!.CanExecute(null));
            Assert.False(rename.Command!.CanExecute(null));
            name.Text = new string('x', WorkspaceLearningPath.MaximumNameLength + 1);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(WorkspaceLearningPath.MaximumNameLength + 1, name.Text!.Length);
            Assert.False(create.IsEnabled);
            Assert.False(rename.IsEnabled);
            Assert.Equal("Renamed path", (await firstPaths.GetLearningPathAsync(seed.Id))!.Name);
            Assert.Equal("Learning paths", vm.Copy.Heading);
            vm.Language = UiLanguage.Deutsch;
            Assert.Equal("Lernpfade", vm.Copy.Heading);
            Assert.Equal("Lernpfad umbenannt.", status.Text);

            window.Close();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ClosingPanelPreventsLateListResultFromBecomingVisible()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-late-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var inner = (IWorkspaceLearningPathStore)session;
            await inner.CreateLearningPathAsync(WorkspaceLearningPath.Create("Late path"));
            var delayed = new DelayedListStore(inner);
            var vm = new LearningPathsViewModel(id, delayed);
            var view = new LearningPathsView { DataContext = vm };
            var window = new Window { Content = view, Width = 500, Height = 400 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await delayed.ListStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            window.Close();
            delayed.ReleaseList.TrySetResult();
            await delayed.ListFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await vm.RefreshCommand.IsExecuting.FirstAsync(isExecuting => !isExecuting).ToTask()
                .WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsActive);
            Assert.Empty(vm.Paths);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Task<LearningPathWriteResult> ExecuteAsync(ReactiveCommand<Unit, LearningPathWriteResult> command) =>
        command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("The learning-path panel did not reach the expected state.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class DelayedListStore(IWorkspaceLearningPathStore inner) : IWorkspaceLearningPathStore
    {
        public string WorkspaceId => inner.WorkspaceId;
        public TaskCompletionSource ListStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ListFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default) => inner.CreateLearningPathAsync(path, cancellationToken);
        public Task<WorkspaceLearningPath?> GetLearningPathAsync(string pathId, CancellationToken cancellationToken = default) => inner.GetLearningPathAsync(pathId, cancellationToken);
        public async Task<IReadOnlyList<WorkspaceLearningPath>> ListLearningPathsAsync(CancellationToken cancellationToken = default)
        {
            ListStarted.TrySetResult();
            await ReleaseList.Task;
            var result = await inner.ListLearningPathsAsync(CancellationToken.None);
            ListFinished.TrySetResult();
            return result;
        }
        public Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default) => inner.UpdateLearningPathAsync(path, cancellationToken);
    }
}
