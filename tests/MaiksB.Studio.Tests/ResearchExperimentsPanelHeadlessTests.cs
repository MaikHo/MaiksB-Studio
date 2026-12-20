using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class ResearchExperimentsPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task PanelLoadsSelectsAndRendersExperimentDetailsAsText()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new FakeResearchStore(id.Value, [Create(ResearchExperimentKind.Example, "First <question>", "First setup"),
            Create(ResearchExperimentKind.Measurement, "Second question", "Second setup")]);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 700, Height = 500 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Experiments.Count == 2);

        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        Assert.Same(vm.Experiments, list.ItemsSource);
        Assert.Equal("First <question>", vm.SelectedExperiment!.Question);
        Assert.Equal("Example", view.FindControl<TextBlock>("ResearchExperimentKind")!.Text);
        list.SelectedItem = vm.Experiments[1];
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Second question", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
        Assert.Equal("Second setup", view.FindControl<TextBlock>("ResearchExperimentSetup")!.Text);
        Assert.Equal("Measurement", view.FindControl<TextBlock>("ResearchExperimentKind")!.Text);
        Assert.Equal("Measurement", vm.Experiments[1].KindText);
        Assert.Equal(["step one", "step <two>"], vm.SelectedExperiment.ReproductionSteps);
        Assert.Equal(["source:reference"], vm.SelectedExperiment.SourceReferences);
        Assert.Equal("duration", vm.SelectedExperiment.Measures.Single().Name);
        Assert.Equal(1, store.ListCalls);

        vm.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Messung", view.FindControl<TextBlock>("ResearchExperimentKind")!.Text);
        Assert.Equal("Messung", vm.Experiments[1].KindText);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task EmptyListAndForeignCapabilityShowSafeStatesWithoutReadingForeignStore()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var emptyStore = new FakeResearchStore(id.Value, []);
        var emptyVm = new ResearchExperimentsViewModel(id, emptyStore, UiLanguage.English);
        var emptyView = new ResearchExperimentsView { DataContext = emptyVm };
        var emptyWindow = new Window { Content = emptyView, Width = 600, Height = 400 };
        emptyWindow.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => emptyVm.Status == emptyVm.Copy.Empty);
        Assert.Empty(emptyVm.Experiments);
        Assert.Equal("No experiments are saved in this workspace yet.", emptyView.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);

        var foreign = new FakeResearchStore(WorkspaceId.Create().Value, [Create(ResearchExperimentKind.Simulation, "foreign")]);
        var foreignVm = new ResearchExperimentsViewModel(id, foreign, UiLanguage.English);
        var foreignView = new ResearchExperimentsView { DataContext = foreignVm };
        var foreignWindow = new Window { Content = foreignView, Width = 600, Height = 400 };
        foreignWindow.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => foreignVm.Status == foreignVm.Copy.Unavailable);
        Assert.Equal(0, foreign.ListCalls);
        Assert.Empty(foreignVm.Experiments);
        emptyWindow.Close();
        foreignWindow.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ActiveAdapterFailureShowsLocalizedSafeErrorWithoutExceptionDetails()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new ThrowingResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 600, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Status == vm.Copy.UnexpectedFailure);
        var status = view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text!;
        Assert.Equal("Unexpected error while loading experiments.", status);
        Assert.DoesNotContain("adapter secret", status);
        Assert.Empty(vm.Experiments);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateResultFromDeactivatedWorkspaceDoesNotReplaceReactivatedWorkspaceData()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var oldId = WorkspaceId.Create();
        var oldStore = new DelayedResearchStore(oldId.Value);
        var oldVm = new ResearchExperimentsViewModel(oldId, oldStore);
        var oldView = new ResearchExperimentsView { DataContext = oldVm };
        var oldWindow = new Window { Content = oldView, Width = 600, Height = 400 };
        oldWindow.Show();
        Dispatcher.UIThread.RunJobs();
        await oldStore.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        oldWindow.Close();

        var newId = WorkspaceId.Create();
        var newVm = new ResearchExperimentsViewModel(newId,
            new FakeResearchStore(newId.Value, [Create(ResearchExperimentKind.Simulation, "Current workspace") ]));
        var newView = new ResearchExperimentsView { DataContext = newVm };
        var newWindow = new Window { Content = newView, Width = 600, Height = 400 };
        newWindow.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => newVm.Experiments.Count == 1);

        oldStore.Release.TrySetResult([Create(ResearchExperimentKind.Measurement, "Late old workspace")]);
        await oldStore.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await oldVm.RefreshCommand.IsExecuting.FirstAsync(running => !running).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(newVm.Experiments);
        Assert.Equal("Current workspace", newVm.Experiments[0].Experiment.Question);
        Assert.Empty(oldVm.Experiments);
        newWindow.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateFailureAfterDeactivationCannotPublishIntoReactivatedPanel()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var oldId = WorkspaceId.Create();
        var delayed = new DelayedResearchStore(oldId.Value);
        var oldVm = new ResearchExperimentsViewModel(oldId, delayed);
        var oldView = new ResearchExperimentsView { DataContext = oldVm };
        var oldWindow = new Window { Content = oldView, Width = 600, Height = 400 };
        oldWindow.Show();
        Dispatcher.UIThread.RunJobs();
        await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        oldWindow.Close();

        var newId = WorkspaceId.Create();
        var newVm = new ResearchExperimentsViewModel(newId,
            new FakeResearchStore(newId.Value, [Create(ResearchExperimentKind.Example, "Healthy")]), UiLanguage.English);
        var newView = new ResearchExperimentsView { DataContext = newVm };
        var newWindow = new Window { Content = newView, Width = 600, Height = 400 };
        newWindow.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => newVm.Status == newVm.Copy.Ready);
        delayed.ReleaseWithError.TrySetResult(new InvalidOperationException("private adapter detail"));
        await delayed.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await oldVm.RefreshCommand.IsExecuting.FirstAsync(running => !running).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Healthy", newVm.Experiments.Single().Experiment.Question);
        Assert.Equal("Experiments are ready.", newView.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
        Assert.DoesNotContain("private adapter detail", newView.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
        newWindow.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ReplacingDataContextInTheSameVisibleViewActivatesNewWorkspaceAndDiscardsOldResult()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var oldId = WorkspaceId.Create();
        var oldStore = new DelayedResearchStore(oldId.Value);
        var oldVm = new ResearchExperimentsViewModel(oldId, oldStore);
        var view = new ResearchExperimentsView { DataContext = oldVm };
        var window = new Window { Content = view, Width = 600, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await oldStore.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var newId = WorkspaceId.Create();
            var newStore = new FakeResearchStore(newId.Value, [Create(ResearchExperimentKind.Simulation, "Current visible workspace")]);
            var newVm = new ResearchExperimentsViewModel(newId, newStore, UiLanguage.English);
            await Dispatcher.UIThread.InvokeAsync(() => view.DataContext = newVm);

            await WaitForAsync(() => newVm.Experiments.Count == 1);
            Assert.Equal(1, newStore.ListCalls);
            Assert.Equal("Current visible workspace", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);

            oldStore.Release.TrySetResult([Create(ResearchExperimentKind.Measurement, "Late old visible result")]);
            await oldStore.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await oldVm.RefreshCommand.IsExecuting.FirstAsync(running => !running).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Current visible workspace", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
            Assert.DoesNotContain("Late old visible result", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
            Assert.Equal("Experiments are ready.", view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
        }
        finally
        {
            oldStore.Release.TrySetResult([]);
            oldStore.ReleaseWithError.TrySetCanceled();
            window.Close();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ReplacingDataContextInTheSameVisibleViewDoesNotShowOldAdapterFailure()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var oldId = WorkspaceId.Create();
        var oldStore = new DelayedResearchStore(oldId.Value);
        var oldVm = new ResearchExperimentsViewModel(oldId, oldStore);
        var view = new ResearchExperimentsView { DataContext = oldVm };
        var window = new Window { Content = view, Width = 600, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await oldStore.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var newId = WorkspaceId.Create();
            var newVm = new ResearchExperimentsViewModel(newId,
                new FakeResearchStore(newId.Value, [Create(ResearchExperimentKind.Example, "Healthy replacement")]), UiLanguage.English);
            await Dispatcher.UIThread.InvokeAsync(() => view.DataContext = newVm);
            await WaitForAsync(() => newVm.Status == newVm.Copy.Ready);

            oldStore.ReleaseWithError.TrySetResult(new InvalidOperationException("old adapter secret"));
            await oldStore.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await oldVm.RefreshCommand.IsExecuting.FirstAsync(running => !running).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Healthy replacement", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
            Assert.Equal("Experiments are ready.", view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
            Assert.DoesNotContain("old adapter secret", view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
        }
        finally
        {
            oldStore.Release.TrySetResult([]);
            oldStore.ReleaseWithError.TrySetCanceled();
            window.Close();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ViewOpenedWithoutDataContextActivatesViewModelBoundLater()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var view = new ResearchExperimentsView();
        var window = new Window { Content = view, Width = 600, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var id = WorkspaceId.Create();
        var store = new FakeResearchStore(id.Value, [Create(ResearchExperimentKind.Measurement, "Bound after open")]);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        await Dispatcher.UIThread.InvokeAsync(() => view.DataContext = vm);
        try
        {
            await WaitForAsync(() => vm.Experiments.Count == 1);
            Assert.Equal(1, store.ListCalls);
            Assert.Equal("Bound after open", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ReactivationClearsPreviouslyPresentedDetailsBeforeBlockingRefreshCompletes()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new ReopeningResearchStore(id.Value,
            [Create(ResearchExperimentKind.Example, "Previously visible details")]);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 600, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Experiments.Count == 1);
        Assert.Equal("Previously visible details", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);

        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        window.Content = view;
        Dispatcher.UIThread.RunJobs();
        try
        {
            await store.SecondReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(vm.Experiments);
            Assert.Null(vm.SelectedExperiment);
            Assert.Equal("Loading experiments.", view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
            Assert.DoesNotContain("Previously visible details", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
        }
        finally
        {
            store.ReleaseSecondRead.TrySetResult([Create(ResearchExperimentKind.Simulation, "Updated details")]);
            window.Close();
        }
    }

    private static ResearchExperiment Create(ResearchExperimentKind kind, string question, string? setup = null)
    {
        Assert.True(ResearchExperiment.TryCreate(kind, question, setup ?? "synthetic setup", "tool 1", "data 1",
            ["step one", "step <two>"], ["source:reference"], [new ResearchExperimentMeasure("duration", "12", "ms")], out var experiment));
        return experiment!;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("The research experiment panel did not reach the expected state.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class FakeResearchStore(string workspaceId, IReadOnlyList<ResearchExperiment> experiments) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public int ListCalls { get; private set; }
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult(experiments);
        }
    }

    private sealed class DelayedResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<ResearchExperiment>> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Exception> ReleaseWithError { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            try
            {
                var winner = await Task.WhenAny(Release.Task, ReleaseWithError.Task);
                if (winner == Release.Task) return await Release.Task;
                throw await ReleaseWithError.Task;
            }
            finally { Finished.TrySetResult(); }
        }
    }

    private sealed class ThrowingResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<IReadOnlyList<ResearchExperiment>>(new InvalidOperationException("adapter secret"));
    }

    private sealed class ReopeningResearchStore(string workspaceId, IReadOnlyList<ResearchExperiment> firstRead) : IWorkspaceResearchExperimentStore
    {
        private int _listCalls;
        public string WorkspaceId { get; } = workspaceId;
        public TaskCompletionSource SecondReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<ResearchExperiment>> ReleaseSecondRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _listCalls) == 1) return firstRead;
            SecondReadStarted.TrySetResult();
            return await ReleaseSecondRead.Task;
        }
    }
}
