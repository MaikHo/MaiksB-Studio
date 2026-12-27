using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LearningDesktopEntryHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ProductionShellComposesManualAttemptCapabilityAndReloadsSavedHistory()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var root = Directory.CreateTempSubdirectory();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.FullName);
            await WaitForAsync(() => shell.HasLearning && shell.CanLeavePanels);
            await shell.ToggleLearningCommand.Execute().ToTask();
            await WaitForAsync(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var panel = shell.Learning!;
            panel.Name = "Practice";
            Assert.Equal(LearningPathOperationStatus.Completed, (await panel.CreateCommand.Execute(Unit.Default).ToTask()).Status);
            await WaitForAsync(() => panel.Paths.Count == 1 && !panel.HasPendingOperation && !panel.IsBusy);
            panel.SelectedPath = panel.Paths.Single();
            await WaitForAsync(() => panel.CanCreateLesson || panel.CanRefreshLessons && !panel.HasPendingOperation);
            panel.LessonTitle = "Lesson";
            await panel.CreateLessonCommand.Execute(Unit.Default).ToTask();
            await WaitForAsync(() => panel.Lessons.Count == 1 && !panel.HasPendingOperation && !panel.IsBusy);
            panel.SelectedLesson = panel.Lessons.Single();
            await WaitForAsync(() => panel.CanRefreshExercises && !panel.HasPendingOperation);
            panel.ExercisePrompt = "Exercise";
            await panel.CreateExerciseCommand.Execute(Unit.Default).ToTask();
            await WaitForAsync(() => panel.Exercises.Count == 1 && !panel.HasPendingOperation && !panel.IsBusy);
            panel.SelectedExercise = panel.Exercises.Single();
            await WaitForAsync(() => panel.CanRecordAttempt);
            var view = Assert.IsType<LearningPathsView>(window.FindControl<ContentControl>("LearningHost")!.Content);
            var correct = view.FindControl<Button>("LearningAttemptCorrectButton")!;
            Assert.True(correct.IsEnabled);
            await ((ReactiveCommand<Unit, Unit>)correct.Command!).Execute(Unit.Default).ToTask();
            await WaitForAsync(() => panel.AttemptHistory.Count == 1 && !panel.HasPendingOperation && !panel.IsBusy);
            Assert.Equal(panel.AttemptCopy.Saved, panel.AttemptStatus);
            await shell.ToggleLearningCommand.Execute().ToTask();
            Assert.Null(shell.Learning);
            await shell.ToggleLearningCommand.Execute().ToTask();
            await WaitForAsync(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var reopened = shell.Learning!;
            Assert.NotSame(panel, reopened);
            reopened.SelectedPath = reopened.Paths.Single();
            await WaitForAsync(() => reopened.Lessons.Count == 1 && !reopened.HasPendingOperation && !reopened.IsBusy);
            reopened.SelectedLesson = reopened.Lessons.Single();
            await WaitForAsync(() => reopened.Exercises.Count == 1 && !reopened.HasPendingOperation && !reopened.IsBusy);
            reopened.SelectedExercise = reopened.Exercises.Single();
            await reopened.RefreshAttemptsCommand.Execute(Unit.Default).ToTask();
            await WaitForAsync(() => reopened.AttemptHistory.Count == 1 && !reopened.HasPendingOperation);
            Assert.Contains(reopened.AttemptCopy.Correct, Assert.Single(reopened.AttemptHistory));
        }
        finally
        {
            window.Close();
            if (shell.Presentation.CaptureOwner().Resources is { } resources) await resources.DisposeAsync();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LearningEntryOpensCurrentWorkspaceAndReopensPersistedPathWithoutCrossWorkspaceDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var a = root.CreateSubdirectory("a").FullName;
        var b = root.CreateSubdirectory("b").FullName;
        var toggle = window.FindControl<Button>("LearningToggle")!;
        var host = window.FindControl<ContentControl>("LearningHost")!;
        try
        {
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Show();
            Assert.False(toggle.IsVisible);
            await shell.Workspace.OpenWorkspaceAsync(a);
            await WaitForAsync(() => toggle.IsVisible && toggle.IsEffectivelyEnabled);
            Assert.Equal("Lernen", toggle.Content);
            Assert.Equal("Lernpfade", Avalonia.Automation.AutomationProperties.GetName(toggle));
            Assert.True(toggle.Focus(NavigationMethod.Tab));
            Assert.True(toggle.TranslatePoint(new Point(toggle.Bounds.Width, 0), window)!.Value.X <= window.MinWidth);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await WaitForAsync(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var first = shell.Learning!;
            var view = Assert.IsType<LearningPathsView>(host.Content);
            Assert.Same(first, view.DataContext);
            Assert.False(shell.IsDocumentOpen);
            Assert.True(first.CanUseLessons && first.CanUseExercises && first.CanUseFlashcards);
            await shell.Workspace.ToggleLanguage.Execute().ToTask();
            Assert.Equal("Learning", toggle.Content);
            Assert.Equal(first.Copy.Heading, Avalonia.Automation.AutomationProperties.GetName(toggle));
            Assert.Equal(first.Copy.Heading, Avalonia.Automation.AutomationProperties.GetName(toggle));

            view.FindControl<TextBox>("LearningPathsName")!.Text = "Only in A";
            await WaitForAsync(() => first.CanCreate);
            var outcome = await first.CreateCommand.Execute(Unit.Default).ToTask();
            Assert.Equal(LearningPathOperationStatus.Completed, outcome.Status);
            await WaitForAsync(() => !first.HasPendingOperation && !first.IsBusy);
            Assert.Equal("Only in A", Assert.Single(first.Paths).Name);
            first.Name = "Unsaved A";

            await shell.Workspace.OpenWorkspaceAsync(b);
            Assert.Null(host.Content);
            Assert.False(first.IsActive);
            Assert.True(shell.IsDocumentOpen);
            await shell.ToggleLearningCommand.Execute().ToTask();
            await WaitForAsync(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var second = shell.Learning!;
            Assert.Empty(second.Paths);
            Assert.Empty(second.Name);
            second.Name = "Unsaved B";

            await shell.Workspace.OpenWorkspaceAsync(a);
            Assert.Null(host.Content);
            Assert.False(second.IsActive);
            await shell.ToggleLearningCommand.Execute().ToTask();
            await WaitForAsync(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var reopened = shell.Learning!;
            Assert.Equal("Only in A", Assert.Single(reopened.Paths).Name);
            Assert.Empty(reopened.Name);
            await shell.ToggleResearchCommand.Execute().ToTask();
            Assert.Null(shell.Learning);
            Assert.Null(host.Content);
            Assert.NotNull(shell.Research);
            Assert.False(shell.IsDocumentOpen);
            await WaitForAsync(() => shell.Research is { CanCreate: true, IsBusy: false, HasPendingOperation: false } && window.FindControl<Button>("ResearchToggle")!.IsEffectivelyEnabled);
            await shell.ToggleResearchCommand.Execute().ToTask();
            Assert.True(shell.IsDocumentOpen);
        }
        finally
        {
            window.Close();
            if (shell.Presentation.CaptureOwner().Resources is { } resources) await resources.DisposeAsync();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task UnsettledLearningWritePreventsPanelSwitchWorkspaceSwitchAndWindowClosure()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var store = new DelayedLearningSession(WorkspaceId.Create().Value);
        var next = Directory.CreateTempSubdirectory();
        Task<LearningPathWriteResult>? pending = null;
        try
        {
            window.Show();
            shell.Presentation.AdoptWorkspace(store, null, []);
            shell.ApplyResearchWorkspace();
            await shell.ToggleLearningCommand.Execute().ToTask();
            await WaitForAsync(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var editor = shell.Learning!;
            editor.Name = "Pending";
            await WaitForAsync(() => editor.CanCreate);
            pending = editor.CreateCommand.Execute(Unit.Default).ToTask();
            await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(editor.HasPendingOperation);
            Assert.False(shell.CanLeavePanels);
            Assert.False(shell.Operations.TryBeginShutdown());
            await WaitForAsync(() => !window.FindControl<Button>("LearningToggle")!.IsEffectivelyEnabled);
            shell.ToggleLearningCommand.Execute(Unit.Default).Subscribe();
            shell.ToggleResearchCommand.Execute(Unit.Default).Subscribe();
            shell.ToggleChatCommand.Execute(Unit.Default).Subscribe();
            shell.ToggleLocalProviderPanelCommand.Execute(Unit.Default).Subscribe();
            shell.ToggleNotesPanelCommand.Execute(Unit.Default).Subscribe();
            Assert.Same(editor, shell.Learning);
            Assert.False(shell.Chat!.IsEnabled || shell.IsLocalProviderPanelOpen || shell.IsNotesPanelOpen);
            await shell.Workspace.OpenWorkspaceAsync(next.FullName);
            Assert.Same(store, shell.Presentation.CaptureOwner().Session);
            window.Close();
            Assert.True(window.IsVisible);
            Assert.Same(editor, shell.Learning);
            store.Release.TrySetResult();
            Assert.Equal(LearningPathOperationStatus.Completed, (await pending.WaitAsync(TimeSpan.FromSeconds(5))).Status);
            await WaitForAsync(() => shell.CanLeavePanels && !editor.IsBusy);
            await shell.ToggleLearningCommand.Execute().ToTask();
            Assert.Null(shell.Learning);
            Assert.False(editor.IsActive);
        }
        finally
        {
            store.Release.TrySetResult();
            if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(5));
            window.Close();
            if (shell.Presentation.CaptureOwner().Resources is { } resources) await resources.DisposeAsync();
            next.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ProductionLearningShellExportsSavedSelectionAndDiscardsLatePickerAfterSelectionChange()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var root = Directory.CreateTempSubdirectory();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var picker = new LearningFilePicker();
        Task? pending = null;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            var session = Assert.IsAssignableFrom<IWorkspaceLearningPathStore>(shell.Presentation.CaptureOwner().Session);
            var first = WorkspaceLearningPath.Create("Saved path");
            var second = WorkspaceLearningPath.Create("Other path");
            await session.CreateLearningPathAsync(first);
            await session.CreateLearningPathAsync(second);
            await WaitForAsync(() => shell.HasLearning && shell.CanLeavePanels);
            await shell.ToggleLearningCommand.Execute().ToTask();
            await WaitForAsync(() => shell.Learning is { IsActive: true, IsBusy: false, HasPendingOperation: false });
            var panel = shell.Learning!;
            var view = Assert.IsType<LearningPathsView>(window.FindControl<ContentControl>("LearningHost")!.Content);
            view.SavePickerFactory = _ => picker;
            var export = view.FindControl<Button>("LearningPathExportButton")!;
            Assert.False(export.IsEnabled);
            panel.SelectedPath = panel.Paths.Single(x => x.Id == first.Id);
            panel.Name = "Unsaved draft";
            await WaitForAsync(() => export.IsEnabled && !panel.HasPendingOperation);
            Assert.Equal(0, picker.Calls);
            Assert.Equal("Lernpfad als JSON exportieren", export.Content);
            async Task Export() => await ((ReactiveCommand<Unit, Unit>)export.Command!).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            await Export();
            await WaitForAsync(() => panel.LearningPathFileExportStatusText == panel.ExportCopy.Cancelled && !panel.HasPendingOperation);
            Assert.Equal(1, picker.Calls);
            picker.Path = Path.Combine(root.FullName, "selected.json");
            await Export();
            await WaitForAsync(() => panel.LearningPathFileExportStatusText == panel.ExportCopy.Exported && !panel.HasPendingOperation);
            var saved = await File.ReadAllTextAsync(picker.Path!);
            Assert.Contains("Saved path", saved);
            Assert.DoesNotContain("Other path", saved);
            Assert.DoesNotContain("Unsaved draft", saved);
            Assert.Equal("Unsaved draft", panel.Name);
            await shell.Workspace.ToggleLanguage.Execute().ToTask();
            Assert.Equal("Export learning path as JSON", export.Content);
            await Export();
            await WaitForAsync(() => panel.LearningPathFileExportStatusText == panel.ExportCopy.Exists && !panel.HasPendingOperation);
            Assert.Equal(saved, await File.ReadAllTextAsync(picker.Path!));
            var late = Path.Combine(root.FullName, "late.json");
            picker.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = Export();
            await WaitForAsync(() => picker.Calls == 4 && panel.HasPendingOperation);
            Assert.False(shell.CanLeavePanels);
            panel.SelectedPath = panel.Paths.Single(x => x.Id == second.Id);
            panel.SelectedPath = panel.Paths.Single(x => x.Id == first.Id);
            picker.Pending.TrySetResult(late);
            await pending;
            await WaitForAsync(() => !panel.HasPendingOperation && !panel.IsBusy);
            Assert.False(File.Exists(late));
            Assert.Empty(panel.LearningPathFileExportStatusText);
            Assert.Equal(saved, await File.ReadAllTextAsync(picker.Path!));
            picker.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = Export();
            await WaitForAsync(() => picker.Calls == 5 && panel.HasPendingOperation);
            await shell.Operations.CancelOperationCommand.Execute().ToTask();
            Assert.True(panel.HasPendingOperation); // The native dialog has not returned yet.
            var cancelled = Path.Combine(root.FullName, "cancelled.json");
            picker.Pending.TrySetResult(cancelled);
            await pending;
            await WaitForAsync(() => panel.LearningPathFileExportStatusText == panel.ExportCopy.Cancelled && !panel.HasPendingOperation);
            Assert.False(File.Exists(cancelled));
            picker.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = Export();
            await WaitForAsync(() => picker.Calls == 6 && panel.HasPendingOperation);
            Assert.True(await session.UpdateLearningPathAsync(first.Rename("Changed while choosing destination")));
            var conflict = Path.Combine(root.FullName, "conflict.json");
            picker.Pending.TrySetResult(conflict);
            await pending;
            await WaitForAsync(() => panel.LearningPathFileExportStatusText == panel.ExportCopy.Conflict && !panel.HasPendingOperation);
            Assert.False(File.Exists(conflict));
            Assert.Equal(saved, await File.ReadAllTextAsync(picker.Path!));
        }
        finally
        {
            picker.Pending?.TrySetResult(null);
            if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(10));
            window.Close();
            if (shell.Presentation.CaptureOwner().Resources is { } resources) await resources.DisposeAsync();
            root.Delete(recursive: true);
        }
    }

    private sealed class LearningFilePicker : MaiksB.Studio.Sources.IConversationJsonSaveFilePicker
    {
        internal int Calls { get; private set; }
        internal string? Path { get; set; }
        internal TaskCompletionSource<string?>? Pending { get; set; }
        public MaiksB.Studio.Sources.FolderPickerOperation PickFileAsync(string title, CancellationToken cancellationToken)
        {
            Calls++;
            return new(Pending?.Task ?? Task.FromResult(Path));
        }
    }

    private sealed class DelayedLearningSession(string id) : IWorkspaceSession, IWorkspaceLearningPathStore
    {
        private WorkspaceLearningPath? _saved;
        public string Id => id;
        public string WorkspaceId => id;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Release.Task; // Simulates a store whose admitted commit cannot be cancelled.
            _saved = path;
        }
        public Task<WorkspaceLearningPath?> GetLearningPathAsync(string pathId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_saved?.Id == pathId ? _saved : null);
        public Task<IReadOnlyList<WorkspaceLearningPath>> ListLearningPathsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WorkspaceLearningPath>>(_saved is null ? [] : [_saved]);
        public Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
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
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("Learning entry did not settle.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }
}
