using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Persistence;
using System.Collections.Specialized;

namespace MaiksB.Studio.Tests;

[CollectionDefinition("Avalonia headless", DisableParallelization = true)]
public sealed class AvaloniaHeadlessCollection { }

/// <summary>Checks that the Avalonia window loads under the headless platform.</summary>
[Collection("Avalonia headless")]
public sealed class WorkspaceWindowSmokeTests
{
    private static readonly object AvaloniaSetupLock = new();
    private static bool _avaloniaReady;

    private static void SetupHeadless()
    {
        lock (AvaloniaSetupLock)
        {
            if (_avaloniaReady) return;
            AppBuilder.Configure<App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions())
                .UseReactiveUI()
                .SetupWithoutStarting();
            _avaloniaReady = true;
        }
    }

    /// <summary>Checks automatic activation, deactivation, and state refresh through real headless windows.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WindowLoadsAndShowsEmptyWorkspace()
    {
        SetupHeadless();

        var markdownView = Assert.IsType<StackPanel>(SafeMarkdownView.Create("# Safe heading\n\nVisible [label](https://example.invalid)\n\n<img src=\"https://example.invalid/pixel\">\n\n```mermaid\ngraph TD\n```"));
        var rendered = markdownView.Children.OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToArray();
        Assert.Contains(rendered, text => text.Contains("Safe heading", StringComparison.Ordinal));
        Assert.Contains(rendered, text => text.Contains("Visible label", StringComparison.Ordinal));
        Assert.Contains(rendered, text => text.Contains("graph TD", StringComparison.Ordinal));
        Assert.DoesNotContain(rendered, text => text.Contains("https://", StringComparison.Ordinal));
        Assert.DoesNotContain(rendered, text => text.Contains("<img", StringComparison.OrdinalIgnoreCase));
        Assert.All(markdownView.Children, child => Assert.IsType<TextBlock>(child));

        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var viewModel = window.ViewModel!;
        var activationCount = 0;
        var deactivationCount = 0;
        using var activated = viewModel.Activator.Activated.Subscribe(_ => activationCount++);
        using var deactivated = viewModel.Activator.Deactivated.Subscribe(_ => deactivationCount++);

        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(1, activationCount);
        Assert.Equal(0, deactivationCount);
        Assert.Equal("Maik’s B-Studio", window.Title);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", window.FindControl<TextBlock>("EmptyStateTitle")?.Text);

        window.FindControl<Button>("LanguageButton")!.Command!.Execute(null);
        Assert.Equal("No workspace is open yet", window.FindControl<TextBlock>("EmptyStateTitle")?.Text);
        Assert.Equal("Select Markdown folder", window.FindControl<Button>("ImportButton")?.Content is TextBlock pickerLabel ? pickerLabel.Text : null);
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(source);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "synthetic");
            await viewModel.ImportFolderAsync(source);
            Assert.Equal("Scan complete: 1 Markdown files.", window.FindControl<TextBlock>("ScanSummary")?.Text);
        }
        finally { Directory.Delete(source, recursive: true); }
        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(1, activationCount);
        Assert.Equal(1, deactivationCount);
        var copyAtDeactivation = viewModel.Copy;
        viewModel.Language = UiLanguage.Deutsch;
        Assert.Same(copyAtDeactivation, viewModel.Copy);

        var secondWindow = new MainWindow(viewModel);
        secondWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(2, activationCount);
        Assert.Equal(1, deactivationCount);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", secondWindow.FindControl<TextBlock>("EmptyStateTitle")?.Text);

        secondWindow.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(2, deactivationCount);

        using var pickerSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(pickerSource.Path, "selected.md"), "synthetic");
        var picker = new ControlledFolderPicker(pickerSource.Path);
        MainWindow? pickerWindow = null;
        var cancelNextScannedEntry = false;
        var progress = new InlineProgress(_ =>
        {
            if (!cancelNextScannedEntry) return;
            cancelNextScannedEntry = false;
            pickerWindow!.CancelImport();
        });
        var pickerViewModel = new WorkspaceViewModel(new MarkdownSourceScanner(), progress);
        pickerWindow = new MainWindow(pickerViewModel, picker);
        pickerWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await pickerWindow.BeginImportAsync();
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);

        picker.WaitForCancellation = true;
        var activeImport = pickerWindow.BeginImportAsync();
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(pickerWindow.FindControl<Button>("ImportButton")!.IsEnabled);
        Assert.True(pickerWindow.FindControl<Button>("CancelImportButton")!.IsEnabled);
        await pickerWindow.BeginImportAsync();
        Assert.Equal(2, picker.CallCount);
        pickerWindow.CancelImport();
        await activeImport;
        Assert.Equal(ScanStatus.Cancelled, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        Assert.Equal("Scan abgebrochen. Bestehende Einträge bleiben erhalten.", pickerViewModel.ScanSummary);
        pickerViewModel.Language = UiLanguage.English;
        Assert.Equal("Scan cancelled. Existing entries are kept.", pickerViewModel.ScanSummary);
        Assert.True(pickerWindow.FindControl<Button>("ImportButton")!.IsEnabled);
        Assert.False(pickerWindow.FindControl<Button>("CancelImportButton")!.IsEnabled);
        picker.WaitForCancellation = false;
        cancelNextScannedEntry = true;
        await pickerWindow.BeginImportAsync();
        Assert.Equal(ScanStatus.Cancelled, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        picker.Failure = new InvalidOperationException("synthetic picker failure");
        await pickerWindow.BeginImportAsync();
        Assert.Equal(ScanStatus.Failed, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        pickerWindow.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var closePicker = new ControlledFolderPicker(null) { WaitForCancellation = true };
        var closeViewModel = new WorkspaceViewModel();
        var closeWindow = new MainWindow(closeViewModel, closePicker);
        closeWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var closingImport = closeWindow.BeginImportAsync();
        await closePicker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        closeWindow.Close();
        await closingImport;
        Assert.Equal(ScanStatus.Cancelled, closeViewModel.Scan?.Status);

        using var workspaceFolder = new TemporaryDirectory();
        using var sourceFolder = new TemporaryDirectory();
        var notePath = Path.Combine(sourceFolder.Path, "same-name.md");
        await File.WriteAllTextAsync(notePath, "offline crimson notebook");
        var explorerViewModel = new WorkspaceViewModel();
        var explorerWindow = new MainWindow(explorerViewModel, new SequenceFolderPicker(workspaceFolder.Path, sourceFolder.Path));
        explorerWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.NotNull(explorerWindow.FindControl<Button>("OpenWorkspaceButton"));
        Assert.NotNull(explorerWindow.FindControl<Button>("SearchButton"));
        Assert.NotNull(explorerWindow.FindControl<Button>("RevokeButton"));
        await explorerWindow.BeginWorkspaceOpenAsync();
        Assert.True(explorerViewModel.IsWorkspaceOpen);
        await explorerWindow.BeginImportAsync();
        Assert.Single(explorerViewModel.Sources);
        explorerViewModel.SearchQuery = "crimson notebook";
        await explorerViewModel.SearchAsync();
        var firstHit = Assert.Single(explorerViewModel.SearchHits);
        explorerViewModel.SelectedHit = firstHit;
        Assert.True(await explorerViewModel.OpenSelectedHitAsync());
        Assert.Contains("offline crimson notebook", Assert.IsType<StackPanel>(explorerViewModel.MarkdownPreview).Children.OfType<TextBlock>().Single().Text);
        await File.WriteAllTextAsync(notePath, "offline amber notebook");
        Assert.False(await explorerViewModel.OpenSelectedHitAsync());
        explorerViewModel.SearchQuery = "amber notebook";
        await explorerViewModel.SearchAsync();
        Assert.Single(explorerViewModel.SearchHits);
        explorerViewModel.SelectedSource = Assert.Single(explorerViewModel.Sources);
        await explorerViewModel.ReindexAsync();
        await explorerViewModel.RevokeSelectedSourceAsync();
        Assert.Empty(explorerViewModel.Sources);
        Assert.Empty(explorerViewModel.SearchHits);
        Assert.Null(explorerViewModel.SelectedDocument);
        Assert.Null(explorerViewModel.MarkdownPreview);
        explorerWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorerViewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RevocationClearsVisibleContentAndDelayedSearchCannotCrossWorkspaceSwitch()
    {
        SetupHeadless();

        using var workspace = new TemporaryDirectory();
        using var nextWorkspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        using var liveSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "private.md"), "private phrase revoked");
        await File.WriteAllTextAsync(Path.Combine(liveSource.Path, "live.md"), "delayed phrase allowed");
        var viewModel = new WorkspaceViewModel();
        var window = new MainWindow(viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var wrongThreadMutation = false;
        viewModel.PropertyChanged += (_, _) => wrongThreadMutation |= !Dispatcher.UIThread.CheckAccess();
        viewModel.SearchHits.CollectionChanged += (_, _) => wrongThreadMutation |= !Dispatcher.UIThread.CheckAccess();
        viewModel.Sources.CollectionChanged += (_, _) => wrongThreadMutation |= !Dispatcher.UIThread.CheckAccess();

        await viewModel.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        viewModel.SearchQuery = "private phrase";
        await viewModel.SearchAsync();
        var revokedHit = Assert.Single(viewModel.SearchHits);
        viewModel.SelectedHit = revokedHit;
        Assert.True(await viewModel.OpenSelectedHitAsync());
        viewModel.SelectedSource = Assert.Single(viewModel.Sources);

        var cleanupObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldSearchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldSearch = new TaskCompletionSource<IReadOnlyList<WorkspaceStore.SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var searchCalls = 0;
        viewModel.SearchOperationOverride = async (_, _, _, _) =>
        {
            if (Interlocked.Increment(ref searchCalls) == 1)
            {
                oldSearchEntered.TrySetResult();
                return await releaseOldSearch.Task;
            }
            return Array.Empty<WorkspaceStore.SearchHit>();
        };
        var openEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOpen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.OpenHitBeforeCommitOverride = async _ =>
        {
            openEntered.TrySetResult();
            await releaseOpen.Task;
        };
        var oldSearch = viewModel.SearchAsync();
        var oldOpen = viewModel.OpenSelectedHitAsync();
        await Task.WhenAll(oldSearchEntered.Task, openEntered.Task).WaitAsync(TimeSpan.FromSeconds(3));
        viewModel.RevokedSourceCleanupOverride = async (_, _, _) =>
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Assert.Empty(viewModel.SearchHits);
                Assert.Null(viewModel.SelectedHit);
                Assert.Null(viewModel.SelectedDocument);
                Assert.Null(viewModel.MarkdownPreview);
                Assert.Empty(viewModel.Sources);
            });
            cleanupObserved.TrySetResult();
            throw new OperationCanceledException("Synthetic interrupted derived-index cleanup.");
        };
        await viewModel.RevokeSelectedSourceAsync();
        await cleanupObserved.Task.WaitAsync(TimeSpan.FromSeconds(3));
        releaseOldSearch.TrySetResult(new[] { revokedHit });
        releaseOpen.TrySetResult();
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(await oldOpen.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Empty(viewModel.SearchHits);
        Assert.Null(viewModel.SelectedDocument);
        viewModel.SearchOperationOverride = null;
        viewModel.OpenHitBeforeCommitOverride = null;

        await viewModel.ImportFolderAsync(liveSource.Path);
        viewModel.SearchQuery = "delayed phrase";
        await viewModel.SearchAsync();
        var delayedHit = Assert.Single(viewModel.SearchHits);
        var searchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSearch = new TaskCompletionSource<IReadOnlyList<WorkspaceStore.SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.SearchOperationOverride = async (_, _, _, _) =>
        {
            searchEntered.TrySetResult();
            return await releaseSearch.Task;
        };
        var staleWorkspaceSearch = viewModel.SearchAsync();
        await searchEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModel.OpenWorkspaceAsync(nextWorkspace.Path);
        releaseSearch.TrySetResult(new[] { delayedHit });
        await staleWorkspaceSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(nextWorkspace.Path, viewModel.WorkspacePath);
        Assert.Empty(viewModel.SearchHits);
        Assert.False(wrongThreadMutation);

        window.Close();
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task UnavailableSavedSourceDoesNotBlockWorkspaceOrOtherSourceAndStorageCannotBeImported()
    {
        SetupHeadless();

        using var workspace = new TemporaryDirectory();
        using var allowed = new TemporaryDirectory();
        using var missingParent = new TemporaryDirectory();
        var missing = Path.Combine(missingParent.Path, "will-disappear");
        Directory.CreateDirectory(missing);
        await File.WriteAllTextAsync(Path.Combine(missing, "cached.md"), "cached missingtoken content");
        await File.WriteAllTextAsync(Path.Combine(allowed.Path, "allowed.md"), "accessible source token");
        var viewModel = new WorkspaceViewModel();
        var window = new MainWindow(viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.OpenWorkspaceAsync(workspace.Path);

        await viewModel.ImportFolderAsync(workspace.Path);
        Assert.Equal(ScanStatus.Excluded, viewModel.Scan?.Status);
        Assert.Empty(viewModel.Sources);

        var id = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var store = await WorkspaceStore.OpenAsync(workspace.Path, id);
        var missingId = Guid.NewGuid().ToString("N");
        var allowedId = Guid.NewGuid().ToString("N");
        var overlappingId = Guid.NewGuid().ToString("N");
        await store.GrantSourceAsync(missingId, missing);
        await store.GrantSourceAsync(allowedId, allowed.Path);
        await store.IndexCompleteSourceAsync(missingId, await new MarkdownSourceScanner().ScanAsync(missing));
        var allowedScan = await new MarkdownSourceScanner().ScanAsync(allowed.Path);
        await store.IndexCompleteSourceAsync(allowedId, allowedScan);
        Directory.Delete(missing, recursive: true);
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "accidental.md"), "workspace storage token");
        await store.GrantSourceAsync(overlappingId, workspace.Path);
        await store.IndexCompleteSourceAsync(overlappingId, await new MarkdownSourceScanner().ScanAsync(workspace.Path));

        await viewModel.OpenWorkspaceAsync(workspace.Path);
        Assert.True(viewModel.IsWorkspaceOpen);
        if (!OperatingSystem.IsWindows())
        {
            var workspaceAlias = Path.Combine(missingParent.Path, "workspace-link");
            Directory.CreateSymbolicLink(workspaceAlias, workspace.Path);
            await Assert.ThrowsAsync<IOException>(() => viewModel.OpenWorkspaceAsync(workspaceAlias));
            Assert.Equal(workspace.Path, viewModel.WorkspacePath);
        }
        Assert.Equal(2, viewModel.Sources.Count);
        Assert.DoesNotContain(viewModel.Sources, grant => string.Equals(grant.Root, workspace.Path, StringComparison.Ordinal));
        Assert.DoesNotContain((await store.GetEnabledSourcesAsync()).Select(grant => grant.SourceId), sourceId => sourceId == overlappingId);
        viewModel.SearchQuery = "accessible token";
        await viewModel.SearchAsync();
        Assert.Equal(allowedId, Assert.Single(viewModel.SearchHits).SourceId);
        viewModel.SearchQuery = "missingtoken";
        await viewModel.SearchAsync();
        Assert.Empty(viewModel.SearchHits);
        viewModel.SelectedSource = viewModel.Sources.Single(grant => grant.SourceId == missingId);
        await viewModel.ReindexAsync();
        Assert.Equal(ScanStatus.Unreachable, viewModel.Scan?.Status);
        viewModel.SearchQuery = "workspace storage token";
        await viewModel.SearchAsync();
        Assert.Empty(viewModel.SearchHits);

        window.Close();
        await viewModel.DisposeSourceWatchersAsync();
    }

    private sealed class ControlledFolderPicker(string? folder) : IMarkdownFolderPicker
    {
        public int CallCount { get; private set; }
        public bool WaitForCancellation { get; set; }
        public Exception? Failure { get; set; }
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CalledAgain { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken)
        {
            CallCount++;
            Called.TrySetResult();
            if (CallCount > 1) CalledAgain.TrySetResult();
            if (Failure is not null) throw Failure;
            if (WaitForCancellation) await Task.Delay(Timeout.Infinite, cancellationToken);
            return folder;
        }
    }

    private sealed class SequenceFolderPicker(params string[] folders) : IMarkdownFolderPicker
    {
        private int _next;
        public Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken) => Task.FromResult<string?>(folders[_next++]);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class InlineProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
