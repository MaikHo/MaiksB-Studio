using Microsoft.Extensions.DependencyInjection;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class ResearchDesktopLifecycleHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ClosingAndReopeningResearchMustNotBypassAnUnsettledCreate()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var store = new DelayedResearchSession(WorkspaceId.Create().Value);
        var toggle = window.FindControl<Button>("ResearchToggle")!;
        var next = Directory.CreateTempSubdirectory();
        Task? startedCommand = null;
        try
        {
            window.Show();
            shell.Presentation.AdoptWorkspace(store, null, []);
            shell.ApplyResearchWorkspace();
            Click(window, toggle);
            await WaitForAsync(() => shell.Research?.CanCreate == true);
            var old = shell.Research!;
            EnterValidDraft(old);
            var view = Assert.IsType<ResearchExperimentsView>(window.FindControl<ContentControl>("ResearchHost")!.Content);
            startedCommand = WaitForCommandFinish(old.CreateCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentCreateButton")!);
            await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(store.Finished.Task.IsCompleted);
            Assert.True(old.IsBusy);
            await WaitForAsync(() => !toggle.IsEffectivelyEnabled);
            Click(window, toggle);
            Assert.Same(old, shell.Research);
            // Direct command calls must also respect the admission boundary.
            shell.ToggleResearchCommand.Execute(Unit.Default).Subscribe();
            Assert.Same(old, shell.Research);
            await shell.Workspace.OpenWorkspaceAsync(next.FullName);
            Assert.Same(store, shell.Presentation.CaptureOwner().Session);
            Assert.Same(old, shell.Research);
            window.Close();
            Assert.True(window.IsVisible);
            Assert.Same(old, shell.Research);
            Assert.False(store.Finished.Task.IsCompleted);
            store.Release.TrySetResult();
            await startedCommand.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForAsync(() => toggle.IsEffectivelyEnabled && !old.IsBusy);
            Click(window, toggle);
            Assert.Null(shell.Research);
            Click(window, toggle);
            await WaitForAsync(() => shell.Research?.CanCreate == true);
            Assert.NotSame(old, shell.Research);
        }
        finally
        {
            store.Release.TrySetResult();
            if (startedCommand is not null) await startedCommand.WaitAsync(TimeSpan.FromSeconds(5));
            window.Close();
            next.Delete(recursive: true);
        }
    }

    private sealed class DelayedResearchSession(string id) : DelayedCreateResearchStore(id), IWorkspaceSession
    {
        public string Id => WorkspaceId;
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit, IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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

    private static void EnterValidDraft(ResearchExperimentsViewModel vm)
    {
        vm.NewKind = ResearchExperimentKind.Measurement;
        vm.NewQuestion = "Q";
        vm.NewSetup = "setup";
        vm.NewSoftwareVersion = "tool";
        vm.NewDataVersion = "data";
        vm.NewReproductionSteps = "step";
        vm.NewSourceReferences = "reference";
        vm.NewMeasureName = "measure";
        vm.NewMeasureValue = "1";
    }

    private static Task WaitForCommandFinish<T>(ReactiveCommand<Unit, T> command) => command.IsExecuting
        .Where(running => running).SelectMany(_ => command.IsExecuting.Where(running => !running).Take(1))
        .FirstAsync().ToTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static void Click(Window window, Control target)
    {
        window.Measure(new Size(900, 1400));
        window.Arrange(new Rect(0, 0, 900, 1400));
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

    private class DelayedCreateResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public int CreateCalls { get; private set; }
        public int ListCalls { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Exception> ReleaseWithError { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default)
        {
            CreateCalls++;
            Started.TrySetResult();
            try
            {
                var winner = await Task.WhenAny(Release.Task, ReleaseWithError.Task);
                if (winner == ReleaseWithError.Task) throw await ReleaseWithError.Task;
                await Release.Task;
            }
            finally { Finished.TrySetResult(); }
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ResearchExperiment?>(null);
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        { ListCalls++; return Task.FromResult<IReadOnlyList<ResearchExperiment>>([]); }
    }

}
