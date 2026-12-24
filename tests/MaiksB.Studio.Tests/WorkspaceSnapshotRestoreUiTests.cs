using System.Reactive.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Xunit;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class WorkspaceSnapshotRestoreUiTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Suite", "Headless")]
    public async Task RestorePickerCancellationDoesNotInvokeCore(bool cancelSnapshot)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryRoot();
        var restorer = new CountingRestorer();
        var picker = new ControlledRestorePicker(cancelSnapshot ? null : Path.Combine(root.Path, "unused.sqlite"),
            cancelSnapshot ? Path.Combine(root.Path, "unused-parent") : null);
        var modules = WorkspaceViewModelFixture.Create(snapshotRestorer: restorer);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        var view = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        view.RestorePickerFactory = _ => picker;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            OpenRestoreFlyout(view);
            modules.Workspace.RestoreWorkspaceFolderName = "cancelled-restore";

            await modules.Workspace.RestoreWorkspaceSnapshotCommand.Execute().ToTask()
                .WaitAsync(TimeSpan.FromSeconds(10));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

            Assert.Equal(0, restorer.CallCount);
            Assert.Equal(1, picker.SnapshotCalls);
            Assert.Equal(cancelSnapshot ? 0 : 1, picker.ParentCalls);
            Assert.Equal("Wiederherstellung abgebrochen.", view.FindControl<TextBlock>("WorkspaceRestoreStatus")!.Text);
            Assert.False(Directory.Exists(Path.Combine(root.Path, "cancelled-restore")));
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            modules.Workspace.Operations.Deactivate();
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Integration")]
    public async Task RestoreRejectsIncompatibleSnapshotAndPreservesExistingTarget()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryRoot();
        var snapshot = Path.Combine(root.Path, "synthetic-invalid.sqlite");
        var invalidBytes = System.Text.Encoding.UTF8.GetBytes("synthetic invalid workspace snapshot");
        await File.WriteAllBytesAsync(snapshot, invalidBytes);
        var target = Path.Combine(root.Path, "invalid-target");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        var view = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        var picker = new ControlledRestorePicker(snapshot, root.Path);
        view.RestorePickerFactory = _ => picker;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            OpenRestoreFlyout(view);
            modules.Workspace.RestoreWorkspaceFolderName = "invalid-target";
            await modules.Workspace.RestoreWorkspaceSnapshotCommand.Execute().ToTask()
                .WaitAsync(TimeSpan.FromSeconds(15));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

            Assert.Equal("Das Backup ist ungültig oder nicht kompatibel.",
                view.FindControl<TextBlock>("WorkspaceRestoreStatus")!.Text);
            Assert.False(Directory.Exists(target));
            Assert.Equal(invalidBytes, await File.ReadAllBytesAsync(snapshot));

            var sourceWorkspaceRoot = Path.Combine(root.Path, "source-workspace");
            var sourceId = WorkspaceId.Create();
            var sourceSession = await WorkspaceStore.OpenAsync(sourceWorkspaceRoot, sourceId);
            var validSnapshot = Path.Combine(root.Path, "synthetic-valid.sqlite");
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(sourceId, (IWorkspaceSnapshotStore)sourceSession,
                    validSnapshot)).Status);
            var existingTarget = Path.Combine(root.Path, "existing-target");
            Directory.CreateDirectory(existingTarget);
            var sentinel = Path.Combine(existingTarget, "sentinel.txt");
            var sentinelBytes = System.Text.Encoding.UTF8.GetBytes("keep this synthetic target unchanged");
            await File.WriteAllBytesAsync(sentinel, sentinelBytes);

            picker.SnapshotPath = validSnapshot;
            picker.ParentPath = root.Path;
            modules.Workspace.RestoreWorkspaceFolderName = "existing-target";
            modules.Workspace.Language = UiLanguage.English;
            await modules.Workspace.RestoreWorkspaceSnapshotCommand.Execute().ToTask()
                .WaitAsync(TimeSpan.FromSeconds(15));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

            Assert.Equal("The destination folder already exists and was left unchanged.",
                view.FindControl<TextBlock>("WorkspaceRestoreStatus")!.Text);
            Assert.Equal(sentinelBytes, await File.ReadAllBytesAsync(sentinel));
            Assert.Equal("Name for the new workspace folder", modules.Workspace.RestoreWorkspaceFolderNameLabel);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            modules.Workspace.Operations.Deactivate();
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Integration")]
    public async Task RestoreCreatesDetachedWorkspaceThatReopensAndIndexesOnlyAFreshGrant()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryRoot();
        var sourceWorkspaceRoot = Path.Combine(root.Path, "live-workspace");
        Directory.CreateDirectory(sourceWorkspaceRoot);
        var oldSourceRoot = Path.Combine(root.Path, "old-source");
        Directory.CreateDirectory(oldSourceRoot);
        await File.WriteAllTextAsync(Path.Combine(oldSourceRoot, "old.md"), "synthetic old source");
        var snapshotPath = Path.Combine(root.Path, "chosen-snapshot.sqlite");
        var destinationParent = Path.Combine(root.Path, "destination-parent");
        Directory.CreateDirectory(destinationParent);
        var targetRoot = Path.Combine(destinationParent, "restored-workspace");

        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        var view = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        var picker = new ControlledRestorePicker(snapshotPath, destinationParent);
        view.RestorePickerFactory = _ => picker;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            OpenRestoreFlyout(view);
            await modules.Workspace.OpenWorkspaceAsync(sourceWorkspaceRoot);
            var liveOwner = modules.Workspace.Presentation.CaptureOwner();
            var liveSession = Assert.IsAssignableFrom<IWorkspaceSession>(liveOwner.Session);
            var oldWorkspaceId = WorkspaceId.Parse(liveSession.Id);
            var oldSourceId = Guid.NewGuid().ToString("N");
            await liveSession.GrantSourceAsync(oldWorkspaceId.Value, oldSourceId, oldSourceRoot, CancellationToken.None);
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(oldWorkspaceId, liveSession.SnapshotStore,
                    snapshotPath)).Status);
            var snapshotBytes = await File.ReadAllBytesAsync(snapshotPath);

            modules.Workspace.RestoreWorkspaceFolderName = "restored-workspace";
            await modules.Workspace.RestoreWorkspaceSnapshotCommand.Execute().ToTask()
                .WaitAsync(TimeSpan.FromSeconds(20));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

            Assert.True(Directory.Exists(targetRoot));
            Assert.Same(liveSession, modules.Workspace.Presentation.CaptureOwner().Session);
            Assert.Equal(Path.GetFullPath(sourceWorkspaceRoot), modules.Workspace.WorkspacePath);
            Assert.Equal("Backup wiederhergestellt. Öffne den neuen Workspace anschließend ausdrücklich.",
                view.FindControl<TextBlock>("WorkspaceRestoreStatus")!.Text);
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath));

            await modules.Workspace.OpenWorkspaceAsync(targetRoot);
            var restoredSession = Assert.IsAssignableFrom<IWorkspaceSession>(
                modules.Workspace.Presentation.CaptureOwner().Session);
            Assert.True(WorkspaceId.TryParse(restoredSession.Id, out var restoredId));
            Assert.NotEqual(oldWorkspaceId, restoredId);
            var oldGrant = Assert.Single(await restoredSession.GetSourceGrantsAsync(restoredId.Value, CancellationToken.None));
            Assert.Equal(oldSourceId, oldGrant.SourceId);
            Assert.False(oldGrant.IsEnabled);
            Assert.Empty(await restoredSession.GetIndexedSourceIdsAsync(restoredId.Value, CancellationToken.None));

            var freshSourceRoot = Path.Combine(root.Path, "fresh-source");
            Directory.CreateDirectory(freshSourceRoot);
            await File.WriteAllTextAsync(Path.Combine(freshSourceRoot, "fresh.md"), "fresh authorized restore marker");
            var freshSourceId = Guid.NewGuid().ToString("N");
            await restoredSession.GrantSourceAsync(restoredId.Value, freshSourceId, freshSourceRoot, CancellationToken.None);
            var freshGrant = Assert.Single(await restoredSession.GetSourceGrantsAsync(restoredId.Value, CancellationToken.None),
                grant => grant.IsEnabled);
            var reconciled = await new ReconcileSource(new MarkdownSourceScanner()).ExecuteAsync(
                restoredSession, restoredId.Value, freshGrant, CancellationToken.None);
            Assert.Equal(SourceReconciliationDisposition.Indexed, reconciled.Disposition);
            Assert.Equal([freshSourceId], await restoredSession.GetIndexedSourceIdsAsync(restoredId.Value, CancellationToken.None));
            Assert.Equal("fresh.md", Assert.Single(await restoredSession.SearchAsync(restoredId.Value,
                "fresh authorized restore marker", 10, [freshSourceId], CancellationToken.None)).RelativePath);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            modules.Workspace.Operations.Deactivate();
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private sealed class ControlledRestorePicker(string? snapshotPath, string? parentPath) : IWorkspaceSnapshotRestorePicker
    {
        public string? SnapshotPath { get; set; } = snapshotPath;
        public string? ParentPath { get; set; } = parentPath;
        public int SnapshotCalls { get; private set; }
        public int ParentCalls { get; private set; }

        public FolderPickerOperation PickSnapshotFileAsync(string title, CancellationToken cancellationToken)
        {
            SnapshotCalls++;
            return new FolderPickerOperation(Task.FromResult(SnapshotPath));
        }

        public FolderPickerOperation PickTargetParentFolderAsync(string title, CancellationToken cancellationToken)
        {
            ParentCalls++;
            return new FolderPickerOperation(Task.FromResult(ParentPath));
        }
    }

    private static void OpenRestoreFlyout(WorkspaceView view)
    {
        var toggle = view.FindControl<Button>("WorkspaceBackupRestoreToggle")!;
        Assert.IsType<Flyout>(toggle.Flyout).ShowAt(toggle);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private sealed class CountingRestorer : IWorkspaceSnapshotRestorer
    {
        public int CallCount { get; private set; }
        public Task<WorkspaceRestoreResult> RestoreAsync(string snapshotPath, string targetRoot,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new WorkspaceRestoreResult(WorkspaceRestoreStatus.Restored, WorkspaceId.Create()));
        }
    }

    private sealed class TemporaryRoot : IDisposable
    {
        // macOS may expose its temporary directory through /var, which is a system symlink.
        // Use the canonical temporary root, like the existing Core restore fixture.
        public string Path { get; } = System.IO.Path.Combine(
            OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp") ? "/private/tmp" : System.IO.Path.GetTempPath(),
            "maiksb-snapshot-restore-ui-" + Guid.NewGuid().ToString("N"));

        public TemporaryRoot() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}
