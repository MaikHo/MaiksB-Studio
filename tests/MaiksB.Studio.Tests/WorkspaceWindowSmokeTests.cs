using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.ReactiveUI;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Core;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Views;
using MaiksB.Studio.Core.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.Persistence;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Reactive.Threading.Tasks;
using System.Reactive;
using ReactiveUI;
using System.Reactive.Linq;
using System.Reflection;
using Microsoft.Data.Sqlite;
using System.ComponentModel;

namespace MaiksB.Studio.Tests;

[CollectionDefinition("Avalonia headless", DisableParallelization = true)]
public sealed class AvaloniaHeadlessCollection { }

/// <summary>Checks that the Avalonia window loads under the headless platform.</summary>
[Collection("Avalonia headless")]
public sealed class WorkspaceWindowSmokeTests
{
    private static readonly object AvaloniaSetupLock = new();
    private static bool _avaloniaReady;

    private static bool CanExecute(System.Windows.Input.ICommand command) => command.CanExecute(Unit.Default);

    private static Task WaitForCanExecute(System.Windows.Input.ICommand command, bool expected)
    {
        var canExecute = command switch
        {
            ReactiveCommand<Unit, Unit> unitCommand => unitCommand.CanExecute,
            ReactiveCommand<SearchHit, Unit> hitCommand => hitCommand.CanExecute,
            _ => throw new InvalidOperationException("Unexpected command type in headless fixture.")
        };
        return canExecute.FirstAsync(value => value == expected).ToTask().WaitAsync(TimeSpan.FromSeconds(3));
    }

    private static Task<Unit> ExecuteBoundCommand(System.Windows.Input.ICommand command, SearchHit? hit = null) => command switch
    {
        ReactiveCommand<Unit, Unit> unitCommand => unitCommand.Execute().ToTask(),
        ReactiveCommand<SearchHit, Unit> hitCommand when hit is not null => hitCommand.Execute(hit).ToTask(),
        _ => throw new InvalidOperationException("A search hit is required by this headless command.")
    };

    private static Button FindSearchButton(MainWindow window) =>
        window.FindControl<SearchView>("SearchInputView")!.FindControl<Button>("SearchButton")!;

    private static Button FindOpenWorkspaceButton(MainWindow window) =>
        window.FindControl<WorkspaceView>("WorkspaceSelectionView")!.FindControl<Button>("OpenWorkspaceButton")!;

    private static Task<Unit> ExecuteSearch(WorkspaceExplorerViewModel viewModel)
    {
        if (!viewModel.Operations.IsActive) viewModel.ActivateOperations();
        return ExecuteBoundCommand(viewModel.Search.SearchCommand);
    }

    private static void ExecuteBoundCommandDetached(System.Windows.Input.ICommand command)
    {
        void Execute() => ((ReactiveCommand<Unit, Unit>)command).Execute().Subscribe();
        if (Dispatcher.UIThread.CheckAccess()) Execute();
        else Dispatcher.UIThread.InvokeAsync(Execute).GetAwaiter().GetResult();
    }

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

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ImportPreviewCompletingAfterWorkspaceChangeIsDiscarded()
    {
        SetupHeadless();
        using var source = new TemporaryDirectory();
        using var workspace = new TemporaryDirectory();
        var scanner = new BlockingMarkdownScanner();
        var viewModelModules = WorkspaceViewModelFixture.Create(importMarkdownSource: new ImportMarkdownSource(scanner));
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;

        var importing = viewModel.ImportFolderAsync(source.Path);
        await scanner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        scanner.Release.TrySetResult(new MarkdownScanResult(ScanStatus.Complete,
            [new("note.md", "synthetic")], SourcePath: System.IO.Path.GetFullPath(source.Path)));
        await importing;

        Assert.True(viewModel.IsWorkspaceOpen);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);
        Assert.DoesNotContain(source.Path, viewModel.ExplorerStatus, StringComparison.Ordinal);
        viewModel.DisposeSourceWatchers();
    }

    /// <summary>A successful workspace handoff invalidates the previous explorer error in the visible shell.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SuccessfulWorkspaceSwitchClearsPreviousExplorerError()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        var picker = new ControlledFolderPicker(workspace.Path)
        {
            Failure = new IOException("/private/synthetic-picker-error")
        };
        var modules = WorkspaceViewModelFixture.Create();
        var explorer = modules.Explorer;
        var workspaceViewModel = modules.Workspace;
        var window = new MainWindow(workspaceViewModel, explorer, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        await ExecuteBoundCommand(window.FindControl<Button>("ImportButton")!.Command!);
        Assert.Equal(WorkspaceExplorerViewModel.ExplorerOperationError.Expected, explorer.OperationError);
        var errorMessage = window.FindControl<TextBlock>("OperationErrorMessage");
        Assert.True(errorMessage?.IsVisible);
        Assert.Equal(explorer.Copy.ScanFailed, errorMessage!.Text);

        picker.Failure = null;
        await workspaceViewModel.OpenWorkspaceAsync(workspace.Path);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Null(explorer.OperationError);
        Assert.False(explorer.HasOperationError);
        Assert.Empty(explorer.OperationErrorMessage);
        Assert.False(errorMessage.IsVisible);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorer.DisposeSourceWatchersAsync();
    }

    /// <summary>Workspace errors stay safe and localized, then clear when a newer Explorer operation starts.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WorkspacePickerErrorTracksLanguageAndClearsOnNextExplorerOperation()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "synthetic content");
        var picker = new ControlledFolderPicker(workspace.Path)
        {
            Failure = new IOException("/private/synthetic-workspace-error")
        };
        var modules = WorkspaceViewModelFixture.Create();
        var explorer = modules.Explorer;
        var workspaceViewModel = modules.Workspace;
        var window = new MainWindow(workspaceViewModel, explorer, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        await ExecuteBoundCommand(FindOpenWorkspaceButton(window).Command!);
        var status = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!.FindControl<TextBlock>("WorkspaceStatus")!;
        Assert.Equal(WorkspaceViewModel.WorkspaceOperationError.Expected, workspaceViewModel.OperationError);
        Assert.Equal("Scan fehlgeschlagen. Bestehende Einträge bleiben erhalten.", status.Text);
        Assert.DoesNotContain("private", status.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic", status.Text, StringComparison.OrdinalIgnoreCase);

        ExecuteBoundCommandDetached(window.FindControl<Button>("LanguageButton")!.Command!);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Scan failed. Existing entries are kept.", status.Text);

        picker.Failure = null;
        picker.Folder = source.Path;
        var throwOnStatusNotification = true;
        workspaceViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(workspaceViewModel.Status) && throwOnStatusNotification)
            {
                throwOnStatusNotification = false;
                throw new InvalidOperationException("Synthetic status observer failure.");
            }
        };
        var busyOperationEntered = false;
        var busyObserverFailureReported = false;
        await explorer.Operations.RunAsync((_, _) =>
        {
            busyOperationEntered = true;
            return Task.CompletedTask;
        }, CancellationToken.None,
            (error, _, _) => busyObserverFailureReported = error is InvalidOperationException);
        Assert.True(busyObserverFailureReported);
        Assert.False(busyOperationEntered);
        Assert.False(explorer.Operations.IsBusy);
        Assert.Equal(1, picker.CallCount);

        await ExecuteBoundCommand(window.FindControl<Button>("ImportButton")!.Command!);

        Assert.Null(workspaceViewModel.OperationError);
        Assert.Empty(workspaceViewModel.Status);
        Assert.Equal(ScanStatus.Complete, explorer.Scan?.Status);
        Assert.Equal(2, picker.CallCount);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorer.DisposeSourceWatchersAsync();
    }

    /// <summary>A throwing error-status observer cannot interrupt workspace-bound projection reset.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ThrowingErrorStatusObserverCannotRetainPreviousWorkspaceProjection()
    {
        SetupHeadless();
        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var sourceA = new TemporaryDirectory();
        using var sourceB = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(sourceA.Path, "a.md"), "workspace A marker phrase");
        await File.WriteAllTextAsync(Path.Combine(sourceB.Path, "b.md"), "workspace B marker phrase");

        var workspaceBId = WorkspaceId.Create();
        var sourceBId = WorkspaceId.Create().Value;
        var workspaceBStore = await WorkspaceStore.OpenAsync(workspaceB.Path, workspaceBId);
        await ((ISourceGrantStore)workspaceBStore).GrantSourceAsync(workspaceBId.Value, sourceBId, sourceB.Path, CancellationToken.None);
        var scanB = await new MarkdownSourceScanner().ScanAsync(sourceB.Path);
        Assert.Equal(ScanStatus.Complete, scanB.Status);
        await ((ISourceIndexer)workspaceBStore).IndexCompleteSourceAsync(workspaceBId.Value, sourceBId, scanB, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(workspaceB.Path, ".maiksb-workspace-id"), workspaceBId.Value);

        var picker = new ControlledFolderPicker(sourceA.Path);
        var modules = WorkspaceViewModelFixture.Create(openHitScanner: new FailingOpenHitScanner());
        var explorer = modules.Explorer;
        var workspaceViewModel = modules.Workspace;
        var window = new MainWindow(workspaceViewModel, explorer, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await workspaceViewModel.OpenWorkspaceAsync(workspaceA.Path);
        await explorer.ImportFolderAsync(sourceA.Path);
        Assert.NotNull(explorer.SelectedDocument);
        Assert.Equal(ScanStatus.Complete, explorer.Scan?.Status);

        explorer.Search.SearchQuery = "workspace A marker phrase";
        await ExecuteSearch(explorer);
        var hitA = Assert.Single(explorer.Search.Results);
        explorer.Search.SelectedHit = hitA;

        Assert.False(await explorer.OpenSelectedHitAsync(hitA));
        Assert.Equal(WorkspaceExplorerViewModel.ExplorerOperationError.Expected, explorer.OperationError);
        Assert.NotNull(explorer.SelectedDocument);
        Assert.Equal(ScanStatus.Complete, explorer.Scan?.Status);
        Assert.Single(explorer.Search.Results);

        var observedErrorNotification = false;
        PropertyChangedEventHandler observer = (_, args) =>
        {
            if (args.PropertyName != nameof(explorer.OperationErrorMessage) || observedErrorNotification) return;
            observedErrorNotification = true;
            throw new InvalidOperationException("Synthetic status observer failure.");
        };
        explorer.PropertyChanged += observer;

        await Assert.ThrowsAsync<InvalidOperationException>(() => workspaceViewModel.OpenWorkspaceAsync(workspaceB.Path));
        explorer.PropertyChanged -= observer;

        Assert.True(observedErrorNotification);
        Assert.Equal(Path.GetFullPath(workspaceB.Path), workspaceViewModel.WorkspacePath);
        Assert.True(workspaceViewModel.IsWorkspaceOpen);
        Assert.Equal(workspaceViewModel.WorkspacePath, explorer.WorkspacePath);
        Assert.Null(explorer.SelectedDocument);
        Assert.Null(explorer.Scan);
        Assert.Null(explorer.LastCompleteScan);
        Assert.Null(explorer.SelectedSource);
        Assert.Empty(explorer.Search.Results);
        Assert.Null(explorer.Search.SelectedHit);
        Assert.Equal(sourceBId, Assert.Single(explorer.Sources).SourceId);
        Assert.Null(explorer.OperationError);

        explorer.Search.SearchQuery = "workspace B marker phrase";
        await ExecuteSearch(explorer);
        var hitB = Assert.Single(explorer.Search.Results);
        Assert.Equal(sourceBId, hitB.SourceId);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorer.DisposeSourceWatchersAsync();
    }

    /// <summary>Checks the production provider graph, constructor boundaries, and bindings on its loaded XAML instance.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CompositionRootResolvesWindowAndViewModelWithExpectedLifetimes()
    {
        SetupHeadless();

        var viewModelConstructors = typeof(WorkspaceViewModel).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var viewModelConstructor = Assert.Single(viewModelConstructors);
        Assert.Equal(new[] { typeof(OpenWorkspace), typeof(WorkspacePresentationContext),
            typeof(WorkspaceOperationLifecycle), typeof(IUiDispatcher), typeof(Action<WorkspaceOpenPresentation>) },
            viewModelConstructor.GetParameters().Select(parameter => parameter.ParameterType));
        var windowConstructor = Assert.Single(typeof(MainWindow).GetConstructors());
        Assert.Equal(new[] { typeof(WorkspaceViewModel), typeof(WorkspaceExplorerViewModel) },
            windowConstructor.GetParameters().Select(parameter => parameter.ParameterType));

        using var services = DesktopServices.CreateProvider();
        var scanner = services.GetRequiredService<MarkdownSourceScanner>();
        var search = services.GetRequiredService<MaiksB.Studio.Core.Search.SearchDocuments>();
        var openSearchHit = services.GetRequiredService<OpenSearchHit>();
        var storeFactory = services.GetRequiredService<IWorkspaceSessionFactory>();
        Assert.Same(scanner, services.GetRequiredService<MarkdownSourceScanner>());
        Assert.Same(search, services.GetRequiredService<MaiksB.Studio.Core.Search.SearchDocuments>());
        Assert.Same(openSearchHit, services.GetRequiredService<OpenSearchHit>());
        Assert.Same(storeFactory, services.GetRequiredService<IWorkspaceSessionFactory>());

        var window = services.GetRequiredService<MainWindow>();
        var viewModel = Assert.IsType<WorkspaceExplorerViewModel>(window.ViewModel);
        var workspaceViewModel = Assert.IsType<WorkspaceViewModel>(window.FindControl<WorkspaceView>("WorkspaceSelectionView")!.ViewModel);
        Assert.Same(viewModel, window.DataContext);
        var secondWindow = services.GetRequiredService<MainWindow>();
        Assert.NotSame(window, secondWindow);
        Assert.NotSame(workspaceViewModel, secondWindow.FindControl<WorkspaceView>("WorkspaceSelectionView")!.ViewModel);

        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Maik’s B-Studio", window.Title);
        Assert.Same(viewModel.Search.SearchCommand, FindSearchButton(window).Command);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", window.FindControl<TextBlock>("EmptyStateTitle")!.Text);
        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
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
        var viewModelWorkspace = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!.ViewModel!;
        var markdownPresenter = window.FindControl<MarkdownDocumentPresenter>("MarkdownPreview");
        Assert.NotNull(markdownPresenter);
        Assert.Null(markdownPresenter.Content);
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
        Assert.Equal("Arbeitsbereich öffnen", Assert.IsType<TextBlock>(FindOpenWorkspaceButton(window).Content).Text);

        var searchView = window.FindControl<SearchView>("SearchInputView");
        Assert.NotNull(searchView);
        Assert.Same(viewModel.Search, searchView.DataContext);
        var searchBox = searchView.FindControl<TextBox>("SearchBox");
        Assert.NotNull(searchBox);
        searchBox.Text = "typed from modular view";
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("typed from modular view", viewModel.Search.SearchQuery);
        Assert.Same(viewModel.Search.SearchCommand, FindSearchButton(window).Command);
        window.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var searchResultsContent = window.FindControl<ContentControl>("SearchResultsContent");
        Assert.NotNull(searchResultsContent);
        Assert.Same(viewModel.Search, searchResultsContent.Content);

        window.FindControl<Button>("LanguageButton")!.Command!.Execute(null);
        Assert.Equal("No workspace is open yet", window.FindControl<TextBlock>("EmptyStateTitle")?.Text);
        Assert.Equal("Open workspace", Assert.IsType<TextBlock>(FindOpenWorkspaceButton(window).Content).Text);
        Assert.Equal("Search", FindSearchButton(window).Content is TextBlock searchLabel ? searchLabel.Text : null);
        Assert.Equal("Select Markdown folder", window.FindControl<Button>("ImportButton")?.Content is TextBlock pickerLabel ? pickerLabel.Text : null);
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(source);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "synthetic");
            await viewModel.ImportFolderAsync(source);
            Assert.Equal("Scan complete: 1 Markdown files.", window.FindControl<TextBlock>("ScanSummary")?.Text);
            Assert.NotNull(viewModel.SelectedDocument);
            Assert.IsType<StackPanel>(markdownPresenter.Content);
        }
        finally { Directory.Delete(source, recursive: true); }
        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(1, activationCount);
        Assert.Equal(1, deactivationCount);
        var copyAtDeactivation = viewModel.Copy;
        viewModel.Language = UiLanguage.Deutsch;
        Assert.Same(copyAtDeactivation, viewModel.Copy);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModel);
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
        System.Windows.Input.ICommand? cancelCommand = null;
        var cancelNextScannedEntry = false;
        Exception? cancelCallbackError = null;
        var progress = new InlineProgress(_ =>
        {
            if (!cancelNextScannedEntry) return;
            cancelNextScannedEntry = false;
            try { ExecuteBoundCommandDetached(cancelCommand!); }
            catch (Exception error) { cancelCallbackError = error; }
        });
        var pickerViewModelModules = WorkspaceViewModelFixture.Create(progress, new MarkdownSourceScanner());
        var pickerViewModel = pickerViewModelModules.Explorer;
        var pickerViewModelWorkspace = pickerViewModelModules.Workspace;
        pickerWindow = new MainWindow(pickerViewModelWorkspace, pickerViewModel, picker);
        pickerWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        cancelCommand = pickerWindow.FindControl<Button>("CancelImportButton")!.Command;
        await ExecuteBoundCommand(pickerWindow.FindControl<Button>("ImportButton")!.Command!);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);

        picker.WaitForCancellation = true;
        var activeImport = ExecuteBoundCommand(pickerWindow.FindControl<Button>("ImportButton")!.Command!);
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.False(CanExecute(pickerWindow.FindControl<Button>("ImportButton")!.Command!));
        Assert.True(CanExecute(pickerWindow.FindControl<Button>("CancelImportButton")!.Command!));
        await ExecuteBoundCommand(pickerWindow.FindControl<Button>("ImportButton")!.Command!);
        Assert.Equal(2, picker.CallCount);
        ExecuteBoundCommandDetached(pickerWindow.FindControl<Button>("CancelImportButton")!.Command!);
        await activeImport;
        await WaitForCanExecute(pickerWindow.FindControl<Button>("ImportButton")!.Command!, true);
        Assert.Equal(ScanStatus.Cancelled, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        Assert.Equal("Scan abgebrochen. Bestehende Einträge bleiben erhalten.", pickerViewModel.ScanSummary);
        pickerViewModel.Language = UiLanguage.English;
        Assert.Equal("Scan cancelled. Existing entries are kept.", pickerViewModel.ScanSummary);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.True(CanExecute(pickerWindow.FindControl<Button>("ImportButton")!.Command!));
        Assert.False(pickerViewModel.Operations.IsBusy);
        picker.WaitForCancellation = false;
        cancelNextScannedEntry = true;
        await ExecuteBoundCommand(pickerWindow.FindControl<Button>("ImportButton")!.Command!);
        Assert.Null(cancelCallbackError);
        Assert.Equal(ScanStatus.Cancelled, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        picker.Failure = new InvalidOperationException("synthetic picker failure");
        await ExecuteBoundCommand(pickerWindow.FindControl<Button>("ImportButton")!.Command!);
        Assert.Equal(ScanStatus.Failed, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        pickerWindow.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var closePicker = new ControlledFolderPicker(null) { WaitForCancellation = true };
        var closeViewModelModules = WorkspaceViewModelFixture.Create();
        var closeViewModel = closeViewModelModules.Explorer;
        var closeViewModelWorkspace = closeViewModelModules.Workspace;
        var closeWindow = new MainWindow(closeViewModelWorkspace, closeViewModel, closePicker);
        closeWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var closingImport = ExecuteBoundCommand(closeWindow.FindControl<Button>("ImportButton")!.Command!);
        await closePicker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        closeWindow.Close();
        await closingImport;
        Assert.Null(closeViewModel.Scan);

        using var workspaceFolder = new TemporaryDirectory();
        using var sourceFolder = new TemporaryDirectory();
        var notePath = Path.Combine(sourceFolder.Path, "same-name.md");
        await File.WriteAllTextAsync(notePath, "offline crimson notebook");
        var explorerViewModelModules = WorkspaceViewModelFixture.Create();
        var explorerViewModel = explorerViewModelModules.Explorer;
        var explorerViewModelWorkspace = explorerViewModelModules.Workspace;
        var explorerWindow = new MainWindow(explorerViewModelWorkspace, explorerViewModel, new SequenceFolderPicker(workspaceFolder.Path, sourceFolder.Path));
        explorerWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var sourceList = explorerWindow.FindControl<ListBox>("SourceListBox")!;
        Assert.Same(explorerViewModelWorkspace.OpenWorkspaceCommand, FindOpenWorkspaceButton(explorerWindow).Command);
        Assert.NotNull(FindOpenWorkspaceButton(explorerWindow));
        Assert.NotNull(FindSearchButton(explorerWindow));
        Assert.NotNull(explorerWindow.FindControl<Button>("RevokeButton"));
        await ExecuteBoundCommand(FindOpenWorkspaceButton(explorerWindow).Command!);
        Assert.True(explorerViewModel.IsWorkspaceOpen);
        Assert.Equal(Path.GetFullPath(workspaceFolder.Path), explorerViewModelWorkspace.WorkspacePath);
        Assert.Equal(Path.GetFileName(Path.GetFullPath(workspaceFolder.Path)), explorerViewModelWorkspace.WorkspaceHeader);
        await ExecuteBoundCommand(explorerWindow.FindControl<Button>("ImportButton")!.Command!);
        var importedGrant = Assert.Single(explorerViewModel.Sources);
        Assert.Equal(importedGrant.SourceId, Assert.Single(sourceList.Items.Cast<SourceGrant>()).SourceId);
        explorerViewModel.Search.SearchQuery = "crimson notebook";
        await ExecuteBoundCommand(FindSearchButton(explorerWindow).Command!);
        var firstHit = Assert.Single(explorerViewModel.Search.Results);
        explorerViewModel.Search.SelectedHit = firstHit;
        await WaitForCanExecute(explorerWindow.FindControl<Button>("OpenResultButton")!.Command!, true);
        await ExecuteBoundCommand(explorerWindow.FindControl<Button>("OpenResultButton")!.Command!, firstHit);
        Assert.NotNull(explorerViewModel.SelectedDocument);
        var explorerMarkdownPresenter = explorerWindow.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
        Assert.Contains("offline crimson notebook", Assert.IsType<StackPanel>(explorerMarkdownPresenter.Content).Children.OfType<TextBlock>().Single().Text);
        await File.WriteAllTextAsync(notePath, "offline amber notebook");
        await ExecuteBoundCommand(explorerWindow.FindControl<Button>("OpenResultButton")!.Command!, firstHit);
        Assert.Equal(explorerViewModel.Copy.IndexRefreshed, explorerViewModel.ExplorerStatus);
        explorerViewModel.Search.SearchQuery = "amber notebook";
        await ExecuteBoundCommand(FindSearchButton(explorerWindow).Command!);
        Assert.Single(explorerViewModel.Search.Results);
        explorerViewModel.SelectedSource = Assert.Single(explorerViewModel.Sources);
        await WaitForCanExecute(explorerWindow.FindControl<Button>("ReindexButton")!.Command!, true);
        await ExecuteBoundCommand(explorerWindow.FindControl<Button>("ReindexButton")!.Command!);
        await WaitForCanExecute(explorerWindow.FindControl<Button>("RevokeButton")!.Command!, true);
        await ExecuteBoundCommand(explorerWindow.FindControl<Button>("RevokeButton")!.Command!);
        Assert.Empty(explorerViewModel.Sources);
        Assert.Empty(sourceList.Items);
        Assert.Empty(explorerViewModel.Search.Results);
        Assert.Null(explorerViewModel.SelectedDocument);
        Assert.Null(explorerMarkdownPresenter.Content);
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
        var revocationScanner = new RevocationBarrierScanner();
        var delayedOpenScanner = new DelayedOpenHitScanner(new MarkdownSourceScanner());
        var resourcesFactory = new DrainBarrierWorkspaceResourcesFactory(new WorkspaceResourcesFactory(revocationScanner));
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(scanner: revocationScanner, resourcesFactory: resourcesFactory,
            openHitScanner: delayedOpenScanner, sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var wrongThreadMutation = false;
        viewModel.PropertyChanged += (_, _) => wrongThreadMutation |= !Dispatcher.UIThread.CheckAccess();
        viewModel.Search.Results.CollectionChanged += (_, _) => wrongThreadMutation |= !Dispatcher.UIThread.CheckAccess();

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        viewModel.Search.SearchQuery = "private phrase";
        await ExecuteSearch(viewModel);
        var revokedHit = Assert.Single(viewModel.Search.Results);
        viewModel.Search.SelectedHit = revokedHit;
        Assert.True(await viewModel.OpenSelectedHitAsync(viewModel.Search.SelectedHit!));
        viewModel.SelectedSource = Assert.Single(viewModel.Sources);

        var oldSearchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldSearch = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var searchCalls = 0;
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, _) =>
        {
            if (Interlocked.Increment(ref searchCalls) == 1)
            {
                oldSearchEntered.TrySetResult();
                return await releaseOldSearch.Task;
            }
            return Array.Empty<SearchHit>();
        });
        delayedOpenScanner.BlockNextScan();
        var oldSearch = ExecuteSearch(viewModel);
        var oldOpen = viewModel.OpenSelectedHitAsync(viewModel.Search.SelectedHit!);
        await Task.WhenAll(oldSearchEntered.Task, delayedOpenScanner.ScanEntered.Task).WaitAsync(TimeSpan.FromSeconds(3));
        revocationScanner.BlockNextScan();
        var inFlightReindex = viewModel.ReindexAsync();
        await revocationScanner.ScanStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var revoke = viewModel.RevokeSelectedSourceAsync();
        await resourcesFactory.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Assert.Empty(viewModel.Search.Results);
            Assert.Null(viewModel.Search.SelectedHit);
            Assert.Null(viewModel.SelectedDocument);
            Assert.Null(window.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!.Content);
            Assert.Empty(viewModel.Sources);
        });
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var indexPath = Path.Combine(workspace.Path, workspaceId.Value, "index.sqlite");
        Assert.Equal(1, await CountSourceIndexRowsAsync(indexPath, revokedHit.SourceId));
        revocationScanner.ReleaseScan.TrySetResult();
        await revocationScanner.ScanReleased.Task.WaitAsync(TimeSpan.FromSeconds(3));
        resourcesFactory.ReleaseDrain.TrySetResult();
        await revoke.WaitAsync(TimeSpan.FromSeconds(3));
        try { await inFlightReindex.WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) { }
        releaseOldSearch.TrySetResult(new[] { revokedHit });
        delayedOpenScanner.ReleaseScan.TrySetResult();
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(await oldOpen.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Empty(viewModel.Search.Results);
        Assert.Null(viewModel.SelectedDocument);
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, revokedHit.SourceId));
        viewModel.Search.SearchQuery = "private phrase";
        await ExecuteSearch(viewModel);
        Assert.Empty(viewModel.Search.Results);
        sessionFactory.SearchIndex = null;

        await viewModel.ImportFolderAsync(liveSource.Path);
        viewModel.Search.SearchQuery = "delayed phrase";
        await ExecuteSearch(viewModel);
        var delayedHit = Assert.Single(viewModel.Search.Results);
        var searchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSearch = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, _) =>
        {
            searchEntered.TrySetResult();
            return await releaseSearch.Task;
        });
        var staleWorkspaceSearch = ExecuteSearch(viewModel);
        await searchEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(nextWorkspace.Path);
        releaseSearch.TrySetResult(new[] { delayedHit });
        await staleWorkspaceSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(nextWorkspace.Path, viewModel.WorkspacePath);
        Assert.Empty(viewModel.Search.Results);
        Assert.False(wrongThreadMutation);

        window.Close();
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SearchStatusStaysVisibleAndCategorizedWhileMarkdownTabRemainsSelected()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "synthetic query result");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var tabs = window.FindControl<TabControl>("WorkspaceTabs")!;
        var status = window.FindControl<SearchView>("SearchInputView")!.FindControl<TextBlock>("SearchStatus")!;
        tabs.SelectedIndex = 0;
        await ExecuteSearch(viewModel);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(viewModel.Copy.WorkspaceClosed, status.Text);

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        await ExecuteSearch(viewModel);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var success = string.Format(viewModel.Copy.SearchResults, 1);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(success, viewModel.Search.Status);
        Assert.Equal(success, status.Text);
        Assert.Null(viewModel.Search.OperationError);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store,
            (_, _, _, _) => throw new MaiksB.Studio.Core.Search.SearchWorkspaceMismatchException());
        await ExecuteSearch(viewModel);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModel.Search.Status);
        Assert.Equal(viewModel.Search.Status, status.Text);
        Assert.Equal(SearchViewModel.SearchOperationError.Expected, viewModel.Search.OperationError);

        sessionFactory.SearchIndex = null;
        await ExecuteSearch(viewModel);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(success, status.Text);
        Assert.Null(viewModel.Search.OperationError);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store,
            (_, _, _, _) => throw new IOException("synthetic search adapter failure"));
        await ExecuteSearch(viewModel);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(viewModel.Copy.ScanFailed, status.Text);
        Assert.Equal(SearchViewModel.SearchOperationError.Unexpected, viewModel.Search.OperationError);
        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void SearchResultsViewBindsItemsAndSelectionToSearchViewModel()
    {
        SetupHeadless();
        var viewModelModules = WorkspaceViewModelFixture.Create(uiDispatcher: new InlineTestUiDispatcher());
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var view = new SearchResultsView { DataContext = viewModel.Search };
        var window = new Window { Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var hit = new SearchHit("synthetic-workspace", "synthetic-source", "note.md", "revision", "synthetic preview");
        viewModel.Search.Results.Add(hit);
        var resultsList = view.FindControl<ListBox>("SearchResultList");
        Assert.NotNull(resultsList);
        Assert.Same(viewModel.Search.Results, resultsList.ItemsSource);
        resultsList.SelectedItem = hit;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(hit, viewModel.Search.SelectedHit);

        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task OpeningSecondDocumentPublishesOnlyTheHitPreview()
    {
        SetupHeadless();

        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "a-first.md"), "first synthetic document");
        await File.WriteAllTextAsync(Path.Combine(source.Path, "z-target.md"), "target synthetic needle");
        var openScanner = new OrderedSearchHitScanner(source.Path,
            new MarkdownDocument("a-first.md", "first synthetic document"),
            new MarkdownDocument("z-target.md", "target synthetic needle"));
        var viewModelModules = WorkspaceViewModelFixture.Create(openHitScanner: openScanner);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        viewModel.Search.SearchQuery = "target synthetic needle";
        await ExecuteSearch(viewModel);
        var hit = Assert.Single(viewModel.Search.Results);
        Assert.Equal("z-target.md", hit.RelativePath);
        viewModel.Search.SelectedHit = hit;
        viewModel.SelectedDocument = null;

        var selectedDocumentNotifications = new List<MarkdownDocument?>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.SelectedDocument))
                selectedDocumentNotifications.Add(viewModel.SelectedDocument);
        };

        Assert.True(await viewModel.OpenSelectedHitAsync(viewModel.Search.SelectedHit!));

        Assert.Equal(new MarkdownDocument("z-target.md", "target synthetic needle"), Assert.Single(selectedDocumentNotifications));
        Assert.Equal("z-target.md", viewModel.SelectedDocument?.RelativePath);
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        Assert.Same(viewModel.Scan, viewModel.LastCompleteScan);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ReadOnlyHitOpenDoesNotClearPendingIndexFromFailedSameSourceReimport()
    {
        SetupHeadless();

        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "existing sqlite revision remains searchable");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModel.Sources);
        viewModel.Search.SearchQuery = "existing sqlite revision";
        await ExecuteSearch(viewModel);
        var hit = Assert.Single(viewModel.Search.Results);
        viewModel.Search.SelectedHit = hit;

        sessionFactory.SourceIndexer = _ => new ExpectedFailingSourceIndexer();
        await viewModel.ImportFolderAsync(source.Path);
        Assert.Equal(grant.SourceId, Assert.Single(viewModel.Sources).SourceId);
        Assert.Equal(viewModel.Copy.IndexPending, viewModel.ScanSummary);
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "existing sqlite revision", 10,
            [grant.SourceId], CancellationToken.None));

        // The failed importer is a one-scenario fake; let reconciliation use the real indexer.
        sessionFactory.SourceIndexer = null;
        Assert.True(await viewModel.OpenSelectedHitAsync(viewModel.Search.SelectedHit!));

        Assert.Equal(viewModel.Copy.IndexPending, viewModel.ScanSummary);
        Assert.Equal("note.md", viewModel.SelectedDocument?.RelativePath);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "existing sqlite revision", 10,
            [grant.SourceId], CancellationToken.None));

        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "confirmed reconciliation revision");
        Assert.False(await viewModel.OpenSelectedHitAsync(viewModel.Search.SelectedHit!));

        Assert.Equal(viewModel.Copy.IndexRefreshed, viewModel.ExplorerStatus);
        Assert.NotEqual(viewModel.Copy.IndexPending, viewModel.ScanSummary);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "confirmed reconciliation revision", 10,
            [grant.SourceId], CancellationToken.None));
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedOpenHitAfterWorkspaceSwitchCannotPublishOldDocumentOrScan()
    {
        SetupHeadless();

        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "workspace A open hit marker");
        var delayedScanner = new DelayedOpenHitScanner(new MarkdownSourceScanner());
        var viewModelModules = WorkspaceViewModelFixture.Create(openHitScanner: delayedScanner);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path);
        await viewModel.ImportFolderAsync(source.Path);
        viewModel.Search.SearchQuery = "workspace A open hit";
        await ExecuteSearch(viewModel);
        viewModel.Search.SelectedHit = Assert.Single(viewModel.Search.Results);
        delayedScanner.BlockNextScan();

        var openingOldHit = viewModel.OpenSelectedHitAsync(viewModel.Search.SelectedHit!);
        await delayedScanner.ScanEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceB.Path);
        Assert.Equal(Path.GetFullPath(workspaceB.Path), viewModel.WorkspacePath);
        Assert.Null(viewModel.SelectedDocument);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);
        delayedScanner.ReleaseScan.TrySetResult();

        Assert.False(await openingOldHit.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(Path.GetFullPath(workspaceB.Path), viewModel.WorkspacePath);
        Assert.Null(viewModel.SelectedDocument);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);
        Assert.Empty(viewModel.Search.Results);
        Assert.DoesNotContain("workspace A open hit marker", viewModel.ExplorerStatus, StringComparison.Ordinal);

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ReopenedWorkspaceOffersRetryForDisabledGrantCleanup()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "pending.md"), "persisted pending cleanup");
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspace.Path, CancellationToken.None);
        var workspaceId = identity.Id;
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        var sourceId = Guid.NewGuid().ToString("N");
        await store.GrantSourceAsync(sourceId, source.Path);
        await store.IndexCompleteSourceAsync(sourceId, await new MarkdownSourceScanner().ScanAsync(source.Path));
        await store.DisableSourceAsync(sourceId);

        var viewModelModules = WorkspaceViewModelFixture.Create();
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

        Assert.True(viewModel.HasPendingRevocationCleanup);
        Assert.Contains(viewModel.PendingRevocationCleanup, grant => grant.SourceId == sourceId && !grant.IsEnabled);
        var retryButton = window.FindControl<Button>("RetryRevocationCleanupButton")!;
        Assert.True(retryButton.IsVisible);
        await ExecuteBoundCommand(retryButton.Command!);

        Assert.False(viewModel.HasPendingRevocationCleanup);
        Assert.False(retryButton.IsVisible);
        Assert.Equal("Quelle widerrufen; Indexbereinigung abgeschlossen.", viewModel.ExplorerStatus);
        var indexPath = Path.Combine(workspace.Path, workspaceId.Value, "index.sqlite");
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, sourceId));

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        Assert.False(viewModel.HasPendingRevocationCleanup);
        Assert.Empty(viewModel.PendingRevocationCleanup);

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RetryContinuesPastAnUnconfirmedCandidateAndReopenShowsOnlyRealResidualRows()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var sourceA = new TemporaryDirectory();
        using var sourceB = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(sourceA.Path, "a.md"), "first cleanup candidate");
        await File.WriteAllTextAsync(Path.Combine(sourceB.Path, "b.md"), "second cleanup candidate");
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspace.Path, CancellationToken.None);
        var store = await WorkspaceStore.OpenAsync(workspace.Path, identity.Id);
        const string sourceIdA = "a0000000000000000000000000000000";
        const string sourceIdB = "b0000000000000000000000000000000";
        await store.GrantSourceAsync(sourceIdA, sourceA.Path);
        await store.GrantSourceAsync(sourceIdB, sourceB.Path);
        await store.IndexCompleteSourceAsync(sourceIdA, await new MarkdownSourceScanner().ScanAsync(sourceA.Path));
        await store.IndexCompleteSourceAsync(sourceIdB, await new MarkdownSourceScanner().ScanAsync(sourceB.Path));
        await store.DisableSourceAsync(sourceIdA);
        await store.DisableSourceAsync(sourceIdB);
        var resourcesFactory = new FailOneDrainResourcesFactory(new WorkspaceResourcesFactory(new MarkdownSourceScanner()), sourceIdA);
        var viewModelModules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        Assert.Equal(2, viewModel.PendingRevocationCleanup.Count);
        Assert.True(viewModel.HasPendingRevocationCleanup);
        var indexPath = Path.Combine(workspace.Path, identity.Id.Value, "index.sqlite");
        var retryButton = window.FindControl<Button>("RetryRevocationCleanupButton")!;
        await ExecuteBoundCommand(retryButton.Command!);

        Assert.Equal(sourceIdA, Assert.Single(viewModel.PendingRevocationCleanup).SourceId);
        Assert.True(await CountSourceIndexRowsAsync(indexPath, sourceIdA) > 0);
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, sourceIdB));

        await ExecuteBoundCommand(retryButton.Command!);
        Assert.False(viewModel.HasPendingRevocationCleanup);
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, sourceIdA));
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        Assert.Empty(viewModel.PendingRevocationCleanup);
        Assert.False(viewModel.HasPendingRevocationCleanup);

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    /// <summary>Executes the command installed on the XAML button and checks shared operation state.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task BoundCommandsSerializeWorkAndReportSafeUnexpectedFailures()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "synthetic search text");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, cancellationToken) =>
        {
            entered.TrySetResult();
            return await release.Task.WaitAsync(cancellationToken);
        });
        var searchButton = FindSearchButton(window);
        Assert.Same(viewModel.Search.SearchCommand, searchButton.Command);
        var searching = ExecuteBoundCommand(searchButton.Command!);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.True(viewModel.Operations.IsBusy);
        Assert.False(CanExecute(searchButton.Command!));
        Assert.False(CanExecute(window.FindControl<Button>("ReindexButton")!.Command!));
        Assert.True(CanExecute(window.FindControl<Button>("CancelImportButton")!.Command!));
        await ExecuteBoundCommand(window.FindControl<Button>("ReindexButton")!.Command!);
        Assert.True(viewModel.Operations.IsBusy);

        release.TrySetResult(Array.Empty<SearchHit>());
        await searching.WaitAsync(TimeSpan.FromSeconds(3));
        await WaitForCanExecute(searchButton.Command!, true);
        Assert.False(viewModel.Operations.IsBusy);

        var cancelEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelRelease = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, cancellationToken) =>
        {
            cancelEntered.TrySetResult();
            return await cancelRelease.Task.WaitAsync(cancellationToken);
        });
        var cancellableSearch = ExecuteBoundCommand(searchButton.Command!);
        await cancelEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(viewModel.Operations.IsBusy);
        ExecuteBoundCommandDetached(window.FindControl<Button>("CancelImportButton")!.Command!);
        await cancellableSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(viewModel.Operations.IsBusy);
        await WaitForCanExecute(searchButton.Command!, true);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store,
            (_, _, _, _) => throw new MaiksB.Studio.Core.Search.SearchWorkspaceMismatchException());
        await ExecuteBoundCommand(searchButton.Command!);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModel.Search.Status);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => throw new InvalidOperationException("/private/path/secret.md"));
        await ExecuteBoundCommand(searchButton.Command!);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModel.Search.Status);
        Assert.DoesNotContain("secret.md", viewModel.Search.Status, StringComparison.Ordinal);
        Assert.False(viewModel.Operations.IsBusy);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => Task.FromResult<IReadOnlyList<SearchHit>>(Array.Empty<SearchHit>()));
        await ExecuteBoundCommand(searchButton.Command!);
        Assert.Null(viewModel.OperationError);
        Assert.False(viewModel.Operations.IsBusy);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    /// <summary>Contain synchronous cancellation-callback failures for both Cancel and window deactivation.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CancellationCallbackFailureIsContainedAndReportedSafely()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "search.md"), "synthetic searchable text");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, token) =>
        {
            using var throwingRegistration = token.Register(() => throw new InvalidOperationException("/private/path/callback-secret"));
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Array.Empty<SearchHit>();
        });
        var operation = ExecuteBoundCommand(FindSearchButton(window).Command!);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await ExecuteBoundCommand(window.FindControl<Button>("CancelImportButton")!.Command!);
        await operation.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(WorkspaceExplorerViewModel.ExplorerOperationError.Unexpected, viewModel.OperationError);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModel.OperationErrorMessage);
        Assert.DoesNotContain("callback-secret", viewModel.ExplorerStatus, StringComparison.Ordinal);
        Assert.False(viewModel.Operations.IsBusy);

        var closeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, token) =>
        {
            using var throwingRegistration = token.Register(() => throw new InvalidOperationException("/private/path/close-secret"));
            closeEntered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Array.Empty<SearchHit>();
        });
        var closingOperation = ExecuteBoundCommand(FindSearchButton(window).Command!);
        await closeEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Null(Record.Exception(window.Close));
        await closingOperation.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(viewModel.Operations.IsBusy);
    }

    /// <summary>Prevents a failed operation from the previous window activation replacing newer command state.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task OldOperationFailureAfterReactivationCannotReplaceNewState()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "search.md"), "synthetic searchable text");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModel);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWithError = new TaskCompletionSource<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, _) =>
        {
            entered.TrySetResult();
            return await releaseWithError.Task;
        });
        var oldSearch = ExecuteBoundCommand(FindSearchButton(firstWindow).Command!);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        firstWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModel);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => Task.FromResult<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(Array.Empty<MaiksB.Studio.Core.Search.SearchHit>()));
        await ExecuteBoundCommand(FindSearchButton(secondWindow).Command!);
        var currentStatus = viewModel.ExplorerStatus;
        Assert.Null(viewModel.OperationError);
        Assert.False(viewModel.Operations.IsBusy);

        releaseWithError.TrySetException(new IOException("/private/path/old-secret.md"));
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Null(viewModel.OperationError);
        Assert.Equal(currentStatus, viewModel.ExplorerStatus);
        Assert.False(viewModel.Operations.IsBusy);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    /// <summary>Discards a non-cooperative success produced by an earlier window activation.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task OldOperationSuccessAfterReactivationCannotReplaceNewResults()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "current.md"), "synthetic searchable text");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModel);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModel.Sources);
        var workspaceId = (await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim();
        var currentHit = new MaiksB.Studio.Core.Search.SearchHit(workspaceId, grant.SourceId, "current.md", "revision-current", "new result");

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, _) =>
        {
            entered.TrySetResult();
            return await release.Task;
        });
        var oldSearch = ExecuteBoundCommand(FindSearchButton(firstWindow).Command!);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        firstWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModel);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => Task.FromResult<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(new[] { currentHit }));
        await ExecuteBoundCommand(FindSearchButton(secondWindow).Command!);
        Assert.Same(currentHit, Assert.Single(viewModel.Search.Results));
        var currentStatus = viewModel.ExplorerStatus;

        release.TrySetResult(Array.Empty<MaiksB.Studio.Core.Search.SearchHit>());
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(currentHit, Assert.Single(viewModel.Search.Results));
        Assert.Equal(currentStatus, viewModel.ExplorerStatus);
        Assert.False(viewModel.Operations.IsBusy);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    /// <summary>A queued cancellation callback remains attached to the operation active when it was requested.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task QueuedCancelAfterReactivationCannotCancelNewOperation()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "current.md"), "synthetic searchable text");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModel);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModel.Sources);
        var workspaceId = (await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim();
        var newHit = new MaiksB.Studio.Core.Search.SearchHit(workspaceId, grant.SourceId, "current.md", "revision-current", "new result");

        var oldEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldRelease = new TaskCompletionSource<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, _) =>
        {
            oldEntered.TrySetResult();
            return await oldRelease.Task;
        });
        var oldSearch = ExecuteBoundCommand(FindSearchButton(firstWindow).Command!);
        await oldEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        var secondWindow = new MainWindow(viewModelWorkspace, viewModel);
        Task<Unit>? newSearch = null;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var cancelQueued = new ManualResetEventSlim();
            try
            {
                Task.Run(() =>
                {
                    typeof(WorkspaceOperationLifecycle).GetMethod("CancelOperation", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(viewModel.Operations, null);
                    cancelQueued.Set();
                }).Wait(TimeSpan.FromSeconds(3));
                Assert.True(cancelQueued.IsSet);
            }
            finally { cancelQueued.Dispose(); }

            firstWindow.Close();
            viewModel.ActivateOperations();
            sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => Task.FromResult<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(new[] { newHit }));
            newSearch = ExecuteBoundCommand(FindSearchButton(secondWindow).Command!);
        });

        await newSearch!.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(newHit, Assert.Single(viewModel.Search.Results));
        oldRelease.TrySetResult(Array.Empty<MaiksB.Studio.Core.Search.SearchHit>());
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(newHit, Assert.Single(viewModel.Search.Results));
        Assert.False(viewModel.Operations.IsBusy);
        viewModel.DeactivateOperations();
        await viewModel.DisposeSourceWatchersAsync();
    }

    /// <summary>A search result already queued for UI dispatch is rejected after its activation ends.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task QueuedSearchResultAfterReactivationCannotReplaceNewResults()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "current.md"), "synthetic searchable text");
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModel.Sources);
        var workspaceId = (await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim();
        var oldHit = new MaiksB.Studio.Core.Search.SearchHit(workspaceId, grant.SourceId, "current.md", "old", "stale result");
        var currentHit = new MaiksB.Studio.Core.Search.SearchHit(workspaceId, grant.SourceId, "current.md", "current", "current result");
        var queued = uiDispatcher.PauseNextInvoke();
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, _) =>
        {
            await Task.Run(() => { });
            return new[] { oldHit };
        });
        var oldSearch = ExecuteBoundCommand(FindSearchButton(window).Command!);
        await queued.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        viewModel.DeactivateOperations();
        viewModel.ActivateOperations();
        viewModel.Search.Results.Clear();
        viewModel.Search.Results.Add(currentHit);
        queued.Release.TrySetResult();

        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(currentHit, Assert.Single(viewModel.Search.Results));
        viewModel.DeactivateOperations();
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    /// <summary>Discards a picker result that arrives after window deactivation and permits a later activation.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LatePickerSelectionAfterDeactivationIsIgnoredAndReactivationWorks()
    {
        SetupHeadless();
        using var lateSource = new TemporaryDirectory();
        using var currentSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(lateSource.Path, "late.md"), "late selection must be ignored");
        await File.WriteAllTextAsync(Path.Combine(currentSource.Path, "current.md"), "current selection wins");
        var picker = new DelayedFolderPicker();
        var viewModelModules = WorkspaceViewModelFixture.Create();
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var import = ExecuteBoundCommand(window.FindControl<Button>("ImportButton")!.Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(viewModel.Operations.IsBusy);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.False(viewModel.Operations.IsBusy);
        Assert.Null(viewModel.Scan);
        Assert.Empty(viewModel.Sources);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModel, picker);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var secondImport = ExecuteBoundCommand(secondWindow.FindControl<Button>("ImportButton")!.Command!);
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        picker.CompleteSecond(currentSource.Path);
        await secondImport.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        var currentScan = viewModel.Scan;
        picker.CompleteFirst(lateSource.Path);
        await import.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(currentScan, viewModel.Scan);
        Assert.Equal("current.md", Assert.Single(viewModel.Scan!.Documents).RelativePath);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    /// <summary>Cancel keeps the picker flight exclusive until its non-cooperative adapter completes.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CancelledPickerRemainsExclusiveUntilLateResultThenAllowsRetry()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var lateSource = new TemporaryDirectory();
        using var retrySource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(lateSource.Path, "late.md"), "cancelled result must be discarded");
        await File.WriteAllTextAsync(Path.Combine(retrySource.Path, "retry.md"), "retry selection is accepted");

        var picker = new DelayedFolderPicker();
        var viewModelModules = WorkspaceViewModelFixture.Create();
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

        var import = ExecuteBoundCommand(window.FindControl<Button>("ImportButton")!.Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        ExecuteBoundCommandDetached(window.FindControl<Button>("CancelImportButton")!.Command!);
        await picker.FirstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var importCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = import.ContinueWith(_ => importCompleted.TrySetResult(), TaskScheduler.Default);
        var completedBeforePicker = await Task.WhenAny(importCompleted.Task, Task.Delay(TimeSpan.FromMilliseconds(100))) == importCompleted.Task;

        Assert.False(completedBeforePicker);
        Assert.True(viewModel.Operations.IsBusy);
        Assert.False(CanExecute(window.FindControl<Button>("ImportButton")!.Command!));
        Assert.False(CanExecute(FindOpenWorkspaceButton(window).Command!));
        await ExecuteBoundCommand(window.FindControl<Button>("ImportButton")!.Command!);
        await ExecuteBoundCommand(FindOpenWorkspaceButton(window).Command!);
        Assert.Equal(1, picker.CallCount);
        Assert.Null(viewModel.Scan);
        Assert.Empty(viewModel.Sources);

        picker.CompleteFirst(lateSource.Path);
        await import.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Cancelled, viewModel.Scan?.Status);
        Assert.Equal("Scan abgebrochen. Bestehende Einträge bleiben erhalten.", viewModel.ScanSummary);
        Assert.Empty(viewModel.Sources);
        Assert.False(viewModel.Operations.IsBusy);

        var retry = ExecuteBoundCommand(window.FindControl<Button>("ImportButton")!.Command!);
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2, picker.CallCount);
        picker.CompleteSecond(retrySource.Path);
        await retry.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        Assert.Equal("retry.md", Assert.Single(viewModel.Scan!.Documents).RelativePath);
        Assert.Equal(retrySource.Path, Assert.Single(viewModel.Sources).Root);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    /// <summary>Observes a picker fault after cancellation and deactivation without touching the new activation state.</summary>
    [Fact]
    [Trait("Suite", "Unit")]
    public async Task LatePickerFaultIsObservedByItsTaskLifecycleInAnIsolatedProcess()
    {
        if (Environment.GetEnvironmentVariable("MAIKSB_PICKER_FAULT_PROBE") == "1")
        {
            var expectedAssemblyHash = Environment.GetEnvironmentVariable("MAIKSB_PICKER_ASSEMBLY_SHA256");
            var actualAssemblyHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(WorkspaceWindowSmokeTests).Assembly.Location)));
            Assert.Equal(expectedAssemblyHash, actualAssemblyHash);
            await AssertLatePickerFaultIsObservedAsync();
            return;
        }

        var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        var assemblyPath = typeof(WorkspaceWindowSmokeTests).Assembly.Location;
        var testFilter = "FullyQualifiedName=MaiksB.Studio.Tests.WorkspaceWindowSmokeTests.LatePickerFaultIsObservedByItsTaskLifecycleInAnIsolatedProcess";
        startInfo.ArgumentList.Add("vstest");
        startInfo.ArgumentList.Add(assemblyPath);
        startInfo.ArgumentList.Add($"--TestCaseFilter:{testFilter}");
        startInfo.ArgumentList.Add("--logger:console;verbosity=normal");
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        startInfo.Environment["MAIKSB_PICKER_FAULT_PROBE"] = "1";
        startInfo.Environment["MAIKSB_PICKER_ASSEMBLY_SHA256"] =
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assemblyPath)));

        using var process = Process.Start(startInfo)!;
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        var output = await outputTask;
        var error = await errorTask;
        Assert.True(process.ExitCode == 0,
            $"Isolated picker-observation probe failed for the current test assembly '{assemblyPath}'.\n{output}\n{error}");
        Assert.Contains(nameof(LatePickerFaultIsObservedByItsTaskLifecycleInAnIsolatedProcess), output, StringComparison.Ordinal);
        Assert.Matches(@"Total tests:\s*1\s+Passed:\s*1", output);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task AssertLatePickerFaultIsObservedAsync()
    {
        var unobserved = new ConcurrentQueue<AggregateException>();
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, args) => unobserved.Enqueue(args.Exception);
        // Only the isolated child observes the TPL finalizer event; the picker workflow never reads its late task.
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            var lateTask = await RunCancelledPickerLifecycleAsync().WaitAsync(TimeSpan.FromSeconds(30));
            for (var attempt = 0; attempt < 12 && lateTask.IsAlive; attempt++)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
            }
            Assert.False(lateTask.IsAlive, "Der abgeschlossene Picker-Task blieb nach Ende des produktiven Lifecycles referenziert.");
            Assert.Empty(unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> RunCancelledPickerLifecycleAsync()
    {
        var pickerTask = new TaskCompletionSource<string?>();
        var pickerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModelModules = WorkspaceViewModelFixture.Create(uiDispatcher: new InlineTestUiDispatcher());
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        using var pickerHandler = viewModel.PickFolder.RegisterHandler(context =>
        {
            context.SetOutput(pickerTask.Task);
            pickerEntered.TrySetResult();
        });
        viewModel.ActivateOperations();
        var import = viewModel.ImportSourceCommand.Execute().ToTask();
        await pickerEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        viewModel.DeactivateOperations();
        await import.WaitAsync(TimeSpan.FromSeconds(30));

        // The task faults only after HandleFolderPicker has returned through its deactivation path.
        var pending = pickerTask.Task;
        var weakTask = new WeakReference(pending);
        pickerTask.TrySetException(new IOException("isolated late picker lifecycle failure"));
        return weakTask;
    }

    private sealed class InlineTestUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CancelledPickerFaultAfterDeactivationIsObservedAndCannotChangeNewActivation()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var currentSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(currentSource.Path, "current.md"), "new activation stays current");

        var picker = new DelayedFolderPicker();
        var viewModelModules = WorkspaceViewModelFixture.Create();
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModel, picker);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

        var oldImport = ExecuteBoundCommand(firstWindow.FindControl<Button>("ImportButton")!.Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        ExecuteBoundCommandDetached(firstWindow.FindControl<Button>("CancelImportButton")!.Command!);
        await picker.FirstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        firstWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await oldImport.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(viewModel.Operations.IsBusy);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModel, picker);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var newImport = ExecuteBoundCommand(secondWindow.FindControl<Button>("ImportButton")!.Command!);
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        picker.CompleteSecond(currentSource.Path);
        await newImport.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        var currentScan = viewModel.Scan;

        picker.FailFirst(new IOException("synthetic late picker failure"));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(currentScan, viewModel.Scan);
        Assert.Equal("current.md", Assert.Single(viewModel.Scan!.Documents).RelativePath);
        Assert.Equal(currentSource.Path, Assert.Single(viewModel.Sources).Root);
        Assert.Null(viewModel.OperationError);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    /// <summary>Picker interaction failures before adapter startup fail fast and allow a same-session retry.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingPickerHandlerFailsSafelyAndAllowsRetry()
    {
        SetupHeadless();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "retry.md"), "retry succeeds");
        var viewModelModules = WorkspaceViewModelFixture.Create();
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        using var activated = viewModel.Activator.Activate();
        viewModel.ActivateOperations();

        await viewModel.ImportSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(viewModel.Operations.IsBusy);
        Assert.Equal(WorkspaceExplorerViewModel.ExplorerOperationError.Unexpected, viewModel.OperationError);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModel.OperationErrorMessage);
        Assert.Equal(ScanStatus.Failed, viewModel.Scan?.Status);

        var pickerCalls = 0;
        using var handler = viewModel.PickFolder.RegisterHandler(context =>
        {
            pickerCalls++;
            context.SetOutput(Task.FromResult<string?>(source.Path));
        });
        await viewModel.ImportSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, pickerCalls);
        Assert.False(viewModel.Operations.IsBusy);
        Assert.Null(viewModel.OperationError);
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        await viewModel.DisposeSourceWatchersAsync();
        viewModel.DeactivateOperations();
    }

    /// <summary>Cancellation during workspace preparation disposes only new adapters and retains the old workspace watchers.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CancelledWorkspacePreparationKeepsPreviousWorkspaceAndWatchers()
    {
        SetupHeadless();
        using var currentWorkspace = new TemporaryDirectory();
        using var currentSource = new TemporaryDirectory();
        using var nextWorkspace = new TemporaryDirectory();
        using var nextSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(currentSource.Path, "current.md"), "current watcher remains active");
        await File.WriteAllTextAsync(Path.Combine(nextSource.Path, "next.md"), "next watcher is prepared");

        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var resourcesFactory = new RecordingWorkspaceResourcesFactory(new WorkspaceResourcesFactory(new MarkdownSourceScanner()));
        var viewModelModules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(currentWorkspace.Path);
        await viewModel.ImportFolderAsync(currentSource.Path);

        var seedModules = WorkspaceViewModelFixture.Create();
        var seed = seedModules.Explorer;
        var seedWorkspace = seedModules.Workspace;
        await seedWorkspace.OpenWorkspaceAsync(nextWorkspace.Path);
        await seed.ImportFolderAsync(nextSource.Path);
        await seed.DisposeSourceWatchersAsync();

        var nextId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(nextWorkspace.Path, ".maiksb-workspace-id"))).Trim());
        var barrier = uiDispatcher.PauseNextInvoke();
        using var cancellation = new CancellationTokenSource();
        var opening = viewModelWorkspace.OpenWorkspaceAsync(nextWorkspace.Path, cancellation.Token);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var preparedOwner = Assert.Single(resourcesFactory.Created, owner => owner.Session.Id == nextId.Value);
        Assert.NotEmpty(await preparedOwner.Session.GetEnabledSourcesAsync());
        var preparedGrant = Assert.Single(await preparedOwner.Session.GetEnabledSourcesAsync());
        var preparedReconciler = Assert.IsAssignableFrom<ISourceReconciler>(preparedOwner.GetReconciler(preparedGrant.SourceId));
        cancellation.Cancel();
        barrier.Release.TrySetResult();
        await opening;

        Assert.Equal(currentWorkspace.Path, viewModel.WorkspacePath);
        Assert.Equal(currentSource.Path, Assert.Single(viewModel.Sources).Root);
        await viewModel.ReindexAsync();
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        Assert.True(preparedOwner.IsDisposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => preparedReconciler.ReconcileAsync(preparedGrant));
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task NewerWorkspacePublicationWinsAndDisposesOlderPreparedOwner()
    {
        SetupHeadless();
        using var currentWorkspace = new TemporaryDirectory();
        using var currentSource = new TemporaryDirectory();
        using var staleWorkspace = new TemporaryDirectory();
        using var staleSource = new TemporaryDirectory();
        using var winnerWorkspace = new TemporaryDirectory();
        using var winnerSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(currentSource.Path, "current.md"), "current root remains active");
        await File.WriteAllTextAsync(Path.Combine(staleSource.Path, "stale.md"), "stale prepared root");
        await File.WriteAllTextAsync(Path.Combine(winnerSource.Path, "winner.md"), "winner prepared root");

        var staleSeedModules = WorkspaceViewModelFixture.Create();
        var staleSeed = staleSeedModules.Explorer;
        var staleSeedWorkspace = staleSeedModules.Workspace;
        await staleSeedWorkspace.OpenWorkspaceAsync(staleWorkspace.Path);
        await staleSeed.ImportFolderAsync(staleSource.Path);
        await staleSeed.DisposeSourceWatchersAsync();
        var winnerSeedModules = WorkspaceViewModelFixture.Create();
        var winnerSeed = winnerSeedModules.Explorer;
        var winnerSeedWorkspace = winnerSeedModules.Workspace;
        await winnerSeedWorkspace.OpenWorkspaceAsync(winnerWorkspace.Path);
        await winnerSeed.ImportFolderAsync(winnerSource.Path);
        await winnerSeed.DisposeSourceWatchersAsync();

        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var resourcesFactory = new RecordingWorkspaceResourcesFactory(new WorkspaceResourcesFactory(new MarkdownSourceScanner()));
        var viewModelModules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(currentWorkspace.Path);
        await viewModel.ImportFolderAsync(currentSource.Path);
        viewModel.SelectedSource = Assert.Single(viewModel.Sources);

        var staleId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(staleWorkspace.Path, ".maiksb-workspace-id"))).Trim());
        var stalePrepared = uiDispatcher.PauseNextInvoke();

        var olderOpen = viewModelWorkspace.OpenWorkspaceAsync(staleWorkspace.Path);
        await stalePrepared.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var staleOwner = Assert.Single(resourcesFactory.Created, owner => owner.Session.Id == staleId.Value);
        Assert.Equal(currentWorkspace.Path, viewModel.WorkspacePath);
        await viewModel.ReindexAsync();
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);

        await viewModelWorkspace.OpenWorkspaceAsync(winnerWorkspace.Path);
        stalePrepared.Release.TrySetResult();
        await olderOpen.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(winnerWorkspace.Path, viewModel.WorkspacePath);
        Assert.Equal(winnerSource.Path, Assert.Single(viewModel.Sources).Root);
        Assert.True(staleOwner.IsDisposed);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WorkspacePublicationCallbackFaultDisposesPreparationAndKeepsActiveOwner()
    {
        SetupHeadless();
        using var currentWorkspace = new TemporaryDirectory();
        using var currentSource = new TemporaryDirectory();
        using var rejectedWorkspace = new TemporaryDirectory();
        using var rejectedSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(currentSource.Path, "current.md"), "current owner survives fault");
        await File.WriteAllTextAsync(Path.Combine(rejectedSource.Path, "rejected.md"), "prepared owner is discarded");

        var seedModules = WorkspaceViewModelFixture.Create();
        var seed = seedModules.Explorer;
        var seedWorkspace = seedModules.Workspace;
        await seedWorkspace.OpenWorkspaceAsync(rejectedWorkspace.Path);
        await seed.ImportFolderAsync(rejectedSource.Path);
        await seed.DisposeSourceWatchersAsync();

        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var resourcesFactory = new RecordingWorkspaceResourcesFactory(new WorkspaceResourcesFactory(new MarkdownSourceScanner()));
        var viewModelModules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(currentWorkspace.Path);
        await viewModel.ImportFolderAsync(currentSource.Path);
        viewModel.SelectedSource = Assert.Single(viewModel.Sources);

        var rejectedId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(rejectedWorkspace.Path, ".maiksb-workspace-id"))).Trim());
        uiDispatcher.FailNextInvoke(new InvalidOperationException("synthetic dispatcher failure"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => viewModelWorkspace.OpenWorkspaceAsync(rejectedWorkspace.Path));

        Assert.Equal(currentWorkspace.Path, viewModel.WorkspacePath);
        Assert.Equal(currentSource.Path, Assert.Single(viewModel.Sources).Root);
        Assert.True(Assert.Single(resourcesFactory.Created, owner => owner.Session.Id == rejectedId.Value).IsDisposed);
        await viewModel.ReindexAsync();
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WorkspaceSwitchCancelsImportAuthorizationBeforeOldWorkspaceCommit()
    {
        SetupHeadless();
        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        var scanner = new NonCooperativeCompleteScanner();
        var viewModelModules = WorkspaceViewModelFixture.Create(importMarkdownSource: new ImportMarkdownSource(scanner));
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path);
        var import = viewModel.ImportFolderAsync(source.Path);
        await scanner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        await viewModelWorkspace.OpenWorkspaceAsync(workspaceB.Path);
        scanner.Release.TrySetResult();
        await import.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path);

        var idA = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspaceA.Path, ".maiksb-workspace-id"))).Trim());
        var idB = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspaceB.Path, ".maiksb-workspace-id"))).Trim());
        var storeA = await WorkspaceStore.OpenAsync(workspaceA.Path, idA);
        var storeB = await WorkspaceStore.OpenAsync(workspaceB.Path, idB);
        Assert.Empty(await storeA.GetEnabledSourcesAsync());
        Assert.Empty(await storeB.GetEnabledSourcesAsync());
        Assert.Empty(await storeA.SearchAsync(idA.Value, "synthetic sentinel", 10, Array.Empty<string>(), CancellationToken.None));
        Assert.Empty(await storeB.SearchAsync(idB.Value, "synthetic sentinel", 10, Array.Empty<string>(), CancellationToken.None));
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task IndexCancellationAfterGrantKeepsPartStateWithoutReturningDocuments()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        using var pendingSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "previous.md"), "previous completed state remains");
        await File.WriteAllTextAsync(Path.Combine(pendingSource.Path, "private-synthetic.md"), "synthetic document is not handed off");
        var indexEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        var previousScan = viewModel.Scan;
        var previousComplete = viewModel.LastCompleteScan;
        Assert.Equal(ScanStatus.Complete, previousComplete?.Status);
        sessionFactory.SourceIndexer = _ => new BlockingIndexCancellationIndexer(indexEntered);
        using var cancellation = new CancellationTokenSource();
        var import = viewModel.ImportFolderAsync(pendingSource.Path, cancellation.Token);
        await indexEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        cancellation.Cancel();
        await import.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(previousScan, viewModel.Scan);
        Assert.Same(previousComplete, viewModel.LastCompleteScan);
        Assert.Equal("Quelle ist freigegeben; der Suchindex muss noch erstellt werden. Erneut importieren oder neu abgleichen.", viewModel.ScanSummary);
        Assert.DoesNotContain("private-synthetic.md", viewModel.ScanSummary, StringComparison.Ordinal);
        var grant = Assert.Single(viewModel.Sources, item => item.Root == pendingSource.Path);
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        Assert.Contains((await store.GetEnabledSourcesAsync()), item => item.SourceId == grant.SourceId);
        Assert.Empty(await store.SearchAsync(workspaceId.Value, "synthetic document", 10, [grant.SourceId], CancellationToken.None));
        var previousGrant = Assert.Single(viewModel.Sources, item => item.Root == source.Path);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "previous completed state", 10, [previousGrant.SourceId], CancellationToken.None));
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CancellationAfterRealIndexCommitSuppressesLatePreviewButReportsPersistence()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var previousSource = new TemporaryDirectory();
        using var committedSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(previousSource.Path, "previous.md"), "prior complete preview marker");
        await File.WriteAllTextAsync(Path.Combine(committedSource.Path, "committed.md"), "real sqlite commit marker");

        var indexCommitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAcknowledgement = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var picker = new ControlledFolderPicker(committedSource.Path);
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(previousSource.Path);
        var previousScan = viewModel.Scan;
        var previousComplete = viewModel.LastCompleteScan;
        Assert.Equal(ScanStatus.Complete, previousComplete?.Status);

        sessionFactory.SourceIndexer = store => new CommitThenDelayAcknowledgementIndexer(
            store, indexCommitted, releaseAcknowledgement);
        var import = ExecuteBoundCommand(window.FindControl<Button>("ImportButton")!.Command!);
        await indexCommitted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        var committedGrant = Assert.Single(await store.GetEnabledSourcesAsync(), grant => grant.Root == committedSource.Path);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "real sqlite commit marker", 10,
            [committedGrant.SourceId], CancellationToken.None));

        var commitBoundary = uiDispatcher.PauseNextInvoke();
        releaseAcknowledgement.TrySetResult();
        await commitBoundary.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        ExecuteBoundCommandDetached(window.FindControl<Button>("CancelImportButton")!.Command!);
        commitBoundary.Release.TrySetResult();
        await import.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(previousScan, viewModel.Scan);
        Assert.Same(previousComplete, viewModel.LastCompleteScan);
        Assert.Equal("Quelle wurde freigegeben und indexiert; wegen Abbruch wurde keine neue Dokumentvorschau übernommen.", viewModel.ExplorerStatus);
        Assert.DoesNotContain(committedSource.Path, viewModel.ExplorerStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("committed.md", viewModel.ExplorerStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("real sqlite commit marker", viewModel.ExplorerStatus, StringComparison.Ordinal);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "real sqlite commit marker", 10,
            [committedGrant.SourceId], CancellationToken.None));
        Assert.False(viewModel.Operations.IsBusy);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task IncompleteManualReindexKeepsLastCompleteScanHitsAndIndex() =>
        AssertRejectedManualReindexKeepsLastCompleteScanHitsAndIndex(ScanStatus.Incomplete);

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task FailedManualReindexKeepsLastCompleteScanHitsAndIndex()
        => AssertRejectedManualReindexKeepsLastCompleteScanHitsAndIndex(ScanStatus.Failed);

    private async Task AssertRejectedManualReindexKeepsLastCompleteScanHitsAndIndex(ScanStatus status)
    {
        SetupHeadless();

        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "baseline reconciliation phrase");
        var scanner = new ReindexScenarioScanner();
        var viewModelModules = WorkspaceViewModelFixture.Create(scanner: scanner);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        viewModel.Search.SearchQuery = "baseline reconciliation";
        await ExecuteSearch(viewModel);
        var hit = Assert.Single(viewModel.Search.Results);
        var completeScan = viewModel.Scan;
        var lastComplete = viewModel.LastCompleteScan;
        Assert.NotNull(completeScan);
        Assert.NotNull(lastComplete);

        scanner.NextResult = new MarkdownScanResult(status, [], SourcePath: source.Path);
        viewModel.SelectedSource = Assert.Single(viewModel.Sources);
        await viewModel.ReindexAsync();

        Assert.Same(completeScan, viewModel.Scan);
        Assert.Same(lastComplete, viewModel.LastCompleteScan);
        Assert.Same(hit, Assert.Single(viewModel.Search.Results));
        Assert.Equal(status == ScanStatus.Incomplete ? viewModel.Copy.ScanIncomplete : viewModel.Copy.ScanFailed, viewModel.ExplorerStatus);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task StaleHitWithRejectedReconciliationDoesNotReportRefreshOrReplaceIndex()
    {
        SetupHeadless();

        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "baseline stale hit phrase");
        var scanner = new ReindexScenarioScanner();
        var viewModelModules = WorkspaceViewModelFixture.Create(scanner: scanner);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModel.ImportFolderAsync(source.Path);
        viewModel.Search.SearchQuery = "baseline stale hit";
        await ExecuteSearch(viewModel);
        var hit = Assert.Single(viewModel.Search.Results);
        viewModel.Search.SelectedHit = hit;
        var previousDocument = viewModel.SelectedDocument;
        var previousScan = viewModel.Scan;
        var previousComplete = viewModel.LastCompleteScan;
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var indexPath = Path.Combine(workspace.Path, workspaceId.Value, "index.sqlite");
        var rowsBefore = await CountSourceIndexRowsAsync(indexPath, hit.SourceId);

        scanner.EnqueueResult(new MarkdownScanResult(ScanStatus.Complete,
            [new MarkdownDocument("note.md", "changed stale hit phrase")], SourcePath: source.Path));
        scanner.EnqueueResult(new MarkdownScanResult(ScanStatus.Incomplete, [], SourcePath: source.Path));
        Assert.False(await viewModel.OpenSelectedHitAsync(viewModel.Search.SelectedHit!));

        Assert.Same(previousDocument, viewModel.SelectedDocument);
        Assert.Same(previousScan, viewModel.Scan);
        Assert.Same(previousComplete, viewModel.LastCompleteScan);
        Assert.Equal(viewModel.Copy.ScanIncomplete, viewModel.ExplorerStatus);
        Assert.Equal(rowsBefore, await CountSourceIndexRowsAsync(indexPath, hit.SourceId));
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "baseline stale hit", 10, [hit.SourceId], CancellationToken.None));
        Assert.Empty(await store.SearchAsync(workspaceId.Value, "changed stale hit", 10, [hit.SourceId], CancellationToken.None));

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModel.DisposeSourceWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WorkspaceSwitchDuringNonCooperativeManualReindexCannotCommitOrPublishOldResult()
    {
        SetupHeadless();

        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        var file = Path.Combine(source.Path, "note.md");
        await File.WriteAllTextAsync(file, "old revision marker");
        var scanner = new NonCooperativeReindexScanner();
        var viewModelModules = WorkspaceViewModelFixture.Create(scanner: scanner);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path);
        await viewModel.ImportFolderAsync(source.Path);
        var sourceGrant = Assert.Single(viewModel.Sources);
        viewModel.SelectedSource = sourceGrant;
        Assert.NotNull(viewModel.LastCompleteScan);
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspaceA.Path, ".maiksb-workspace-id"))).Trim());
        var indexPath = Path.Combine(workspaceA.Path, workspaceId.Value, "index.sqlite");
        var rowsBefore = await CountSourceIndexRowsAsync(indexPath, sourceGrant.SourceId);
        scanner.NextResult = new MarkdownScanResult(ScanStatus.Complete,
            [new MarkdownDocument("note.md", "new revision marker")], SourcePath: source.Path);

        scanner.BlockNextScan();
        var reindex = viewModel.ReindexAsync();
        await scanner.ScanEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var openingB = viewModelWorkspace.OpenWorkspaceAsync(workspaceB.Path);
        for (var attempt = 0; attempt < 300 && viewModel.WorkspacePath != Path.GetFullPath(workspaceB.Path); attempt++)
        {
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await Task.Delay(10);
        }
        Assert.Equal(Path.GetFullPath(workspaceB.Path), viewModel.WorkspacePath);
        Assert.Empty(viewModel.Sources);
        Assert.Empty(viewModel.Search.Results);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);

        scanner.ReleaseScan.TrySetResult();
        await Task.WhenAll(reindex, openingB).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(viewModel.Sources);
        Assert.Empty(viewModel.Search.Results);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);
        Assert.Equal(rowsBefore, await CountSourceIndexRowsAsync(indexPath, sourceGrant.SourceId));
        var reopenedA = await WorkspaceStore.OpenAsync(workspaceA.Path, workspaceId);
        Assert.Single(await reopenedA.SearchAsync(workspaceId.Value, "old revision", 10,
            [sourceGrant.SourceId], CancellationToken.None));
        Assert.Empty(await reopenedA.SearchAsync(workspaceId.Value, "new revision", 10,
            [sourceGrant.SourceId], CancellationToken.None));

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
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
        await File.WriteAllTextAsync(Path.Combine(allowed.Path, "allowed.md"), "accessible source token missingtoken");
        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var resourcesFactory = new RecordingWorkspaceResourcesFactory(new WorkspaceResourcesFactory(new MarkdownSourceScanner()));
        var viewModelModules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Explorer;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModel);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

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
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "accidental.md"), "workspace storage token");
        await store.GrantSourceAsync(overlappingId, workspace.Path);
        await store.IndexCompleteSourceAsync(overlappingId, await new MarkdownSourceScanner().ScanAsync(workspace.Path));

        var activationBoundary = uiDispatcher.PauseNextInvoke();
        var reopening = viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await activationBoundary.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var preparedOwner = resourcesFactory.Created.Last(owner => owner.Session.Id == id.Value);
        Assert.DoesNotContain(missingId, preparedOwner.UnavailableSourceIds);
        Directory.Delete(missing, recursive: true);
        activationBoundary.Release.TrySetResult();
        await reopening;
        Assert.True(viewModel.IsWorkspaceOpen);
        if (!OperatingSystem.IsWindows())
        {
            var workspaceAlias = Path.Combine(missingParent.Path, "workspace-link");
            Directory.CreateSymbolicLink(workspaceAlias, workspace.Path);
            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => viewModelWorkspace.OpenWorkspaceAsync(workspaceAlias));
            Assert.Equal(workspace.Path, viewModel.WorkspacePath);
        }
        Assert.Equal(2, viewModel.Sources.Count);
        Assert.DoesNotContain(viewModel.Sources, grant => string.Equals(grant.Root, workspace.Path, StringComparison.Ordinal));
        Assert.DoesNotContain((await store.GetEnabledSourcesAsync()).Select(grant => grant.SourceId), sourceId => sourceId == overlappingId);
        viewModel.Search.SearchQuery = "accessible token";
        await ExecuteSearch(viewModel);
        Assert.Equal(allowedId, Assert.Single(viewModel.Search.Results).SourceId);
        viewModel.Search.SearchQuery = "missingtoken";
        await ExecuteSearch(viewModel);
        Assert.Equal(allowedId, Assert.Single(viewModel.Search.Results).SourceId);
        viewModel.SelectedSource = viewModel.Sources.Single(grant => grant.SourceId == missingId);
        var scanBeforeUnavailableReindex = viewModel.Scan;
        await viewModel.ReindexAsync();
        Assert.Equal(scanBeforeUnavailableReindex, viewModel.Scan);
        Assert.Equal(viewModel.Copy.ScanUnreachable, viewModel.ExplorerStatus);
        viewModel.Search.SearchQuery = "workspace storage token";
        await ExecuteSearch(viewModel);
        Assert.Empty(viewModel.Search.Results);

        window.Close();
        await viewModel.DisposeSourceWatchersAsync();
    }

    private sealed class ControlledFolderPicker(string? folder) : IMarkdownFolderPicker
    {
        public string? Folder { get; set; } = folder;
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
            return Folder;
        }
    }

    private sealed class SequenceFolderPicker(params string[] folders) : IMarkdownFolderPicker
    {
        private int _next;
        public Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken) => Task.FromResult<string?>(folders[_next++]);
    }

    private sealed class DelayedFolderPicker : IMarkdownFolderPicker
    {
        private readonly TaskCompletionSource<string?> _firstSelection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<string?> _secondSelection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CalledAgain { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount => Volatile.Read(ref _calls);
        public void CompleteFirst(string folder) => _firstSelection.TrySetResult(folder);
        public void CompleteSecond(string folder) => _secondSelection.TrySetResult(folder);
        public void FailFirst(Exception error) => _firstSelection.TrySetException(error);
        public Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            if (call == 1)
                cancellationToken.Register(() => FirstCancelled.TrySetResult());
            return call switch
            {
                1 => SetCalled(Called, _firstSelection.Task),
                _ => SetCalled(CalledAgain, _secondSelection.Task)
            };
        }

        private static Task<string?> SetCalled(TaskCompletionSource signal, Task<string?> selection)
        {
            signal.TrySetResult();
            return selection;
        }
    }

    private sealed class BlockingMarkdownScanner : IMarkdownSourceScanner
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<MarkdownScanResult> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            Entered.TrySetResult();
            return Release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class NonCooperativeCompleteScanner : IMarkdownSourceScanner
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            Entered.TrySetResult();
            await Release.Task;
            return new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument("sentinel.md", "synthetic sentinel")], SourcePath: Path.GetFullPath(root));
        }
    }

    private sealed class ReindexScenarioScanner : IMarkdownSourceScanner
    {
        private readonly MarkdownSourceScanner _inner = new();
        private readonly Queue<MarkdownScanResult> _queuedResults = new();
        public MarkdownScanResult? NextResult { get; set; }
        public void EnqueueResult(MarkdownScanResult result) => _queuedResults.Enqueue(result);
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            MarkdownScanResult? next;
            if (_queuedResults.TryDequeue(out var queued)) next = queued;
            else { next = NextResult; NextResult = null; }
            return next is null
                ? _inner.ScanAsync(root, cancellationToken, inspectedEntries)
                : Task.FromResult(next with { SourcePath = Path.GetFullPath(root) });
        }
    }

    private sealed class NonCooperativeReindexScanner : IMarkdownSourceScanner
    {
        private readonly MarkdownSourceScanner _inner = new();
        private int _blockNext;
        public MarkdownScanResult? NextResult { get; set; }
        public TaskCompletionSource ScanEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseScan { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockNextScan() => Interlocked.Exchange(ref _blockNext, 1);
        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            if (Interlocked.Exchange(ref _blockNext, 0) == 1)
            {
                ScanEntered.TrySetResult();
                await ReleaseScan.Task;
                return NextResult is { } next ? next with { SourcePath = Path.GetFullPath(root) }
                    : await _inner.ScanAsync(root, CancellationToken.None, inspectedEntries);
            }
            return await _inner.ScanAsync(root, cancellationToken, inspectedEntries);
        }
    }

    private sealed class RevocationBarrierScanner : IMarkdownSourceScanner
    {
        private readonly MarkdownSourceScanner _inner = new();
        private int _blockNext;
        public TaskCompletionSource ScanStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ScanReleased { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseScan { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void BlockNextScan() => Interlocked.Exchange(ref _blockNext, 1);

        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            if (Interlocked.Exchange(ref _blockNext, 0) == 1)
            {
                ScanStarted.TrySetResult();
                await ReleaseScan.Task.WaitAsync(cancellationToken);
                ScanReleased.TrySetResult();
            }
            return await _inner.ScanAsync(root, cancellationToken, inspectedEntries);
        }
    }

    private sealed class DelayedOpenHitScanner(IMarkdownSourceScanner inner) : IMarkdownSourceScanner
    {
        private int _blockNext;
        public TaskCompletionSource ScanEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseScan { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockNextScan() => Interlocked.Exchange(ref _blockNext, 1);

        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            if (Interlocked.Exchange(ref _blockNext, 0) == 1)
            {
                ScanEntered.TrySetResult();
                await ReleaseScan.Task;
            }
            return await inner.ScanAsync(root, CancellationToken.None, inspectedEntries);
        }
    }

    private sealed class FailingOpenHitScanner : IMarkdownSourceScanner
    {
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null) =>
            Task.FromException<MarkdownScanResult>(new IOException("Synthetic open-hit failure."));
    }

    private sealed class OrderedSearchHitScanner(string sourceRoot, params MarkdownDocument[] documents) : IMarkdownSourceScanner
    {
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(sourceRoot, root);
            return Task.FromResult(new MarkdownScanResult(ScanStatus.Complete, Array.AsReadOnly(documents), SourcePath: sourceRoot));
        }
    }

    private sealed class ExpectedFailingSourceIndexer : ISourceIndexer
    {
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken) => throw new SourceIndexUnavailableException();
    }

    private sealed class DrainBarrierWorkspaceResourcesFactory(IWorkspaceResourcesFactory inner) : IWorkspaceResourcesFactory
    {
        public TaskCompletionSource DrainStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseDrain { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
            CancellationToken cancellationToken) => new DrainBarrierWorkspaceResources(
                inner.Create(session, grants, cancellationToken), DrainStarted, ReleaseDrain);
    }

    private sealed class FailOneDrainResourcesFactory(IWorkspaceResourcesFactory inner, string failingSourceId) : IWorkspaceResourcesFactory
    {
        private int _failuresRemaining = 1;
        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
            CancellationToken cancellationToken) => new FailOneDrainResources(
                inner.Create(session, grants, cancellationToken), failingSourceId, this);
        public bool ShouldFail(string sourceId) => sourceId == failingSourceId && Interlocked.CompareExchange(ref _failuresRemaining, 0, 1) == 1;
    }

    private sealed class FailOneDrainResources(IWorkspaceResources inner, string failingSourceId,
        FailOneDrainResourcesFactory factory) : IWorkspaceResources
    {
        public IWorkspaceSession Session => inner.Session;
        public IReadOnlyCollection<string> UnavailableSourceIds => inner.UnavailableSourceIds;
        public bool IsDisposed => inner.IsDisposed;
        public ISourceReconciler? GetReconciler(string sourceId) => inner.GetReconciler(sourceId);
        public bool TryAddReconciler(SourceGrant grant) => inner.TryAddReconciler(grant);
        public ValueTask StopAndDrainSourceAsync(string sourceId)
        {
            if (sourceId == failingSourceId && factory.ShouldFail(sourceId))
                return ValueTask.FromException(new IOException("synthetic drain failure"));
            return inner.StopAndDrainSourceAsync(sourceId);
        }
        public void StopWatchers() => inner.StopWatchers();
        public ValueTask StopWatchersAsync() => inner.StopWatchersAsync();
        public void Activate() => inner.Activate();
        public void Dispose() => inner.Dispose();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private static async Task<long> CountSourceIndexRowsAsync(string indexPath, string sourceId)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = indexPath,
            Pooling = false
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM search_fts WHERE source_id=$id;";
        command.Parameters.AddWithValue("$id", sourceId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed class DrainBarrierWorkspaceResources(IWorkspaceResources inner, TaskCompletionSource drainStarted,
        TaskCompletionSource releaseDrain) : IWorkspaceResources
    {
        public IWorkspaceSession Session => inner.Session;
        public IReadOnlyCollection<string> UnavailableSourceIds => inner.UnavailableSourceIds;
        public bool IsDisposed => inner.IsDisposed;
        public ISourceReconciler? GetReconciler(string sourceId) => inner.GetReconciler(sourceId);
        public bool TryAddReconciler(SourceGrant grant) => inner.TryAddReconciler(grant);
        public ValueTask StopAndDrainSourceAsync(string sourceId) => new(StopAndDrainAsync(sourceId));
        public void StopWatchers() => inner.StopWatchers();
        public ValueTask StopWatchersAsync() => inner.StopWatchersAsync();
        public void Activate() => inner.Activate();
        public void Dispose() => inner.Dispose();
        public ValueTask DisposeAsync() => inner.DisposeAsync();

        private async Task StopAndDrainAsync(string sourceId)
        {
            drainStarted.TrySetResult();
            await releaseDrain.Task;
            await inner.StopAndDrainSourceAsync(sourceId);
        }
    }

    private sealed class BlockingIndexCancellationIndexer(TaskCompletionSource entered) : ISourceIndexer
    {
        public async Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    private sealed class CommitThenDelayAcknowledgementIndexer(ISourceIndexer store, TaskCompletionSource committed,
        TaskCompletionSource releaseAcknowledgement) : ISourceIndexer
    {
        public async Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken)
        {
            await store.IndexCompleteSourceAsync(workspaceId, sourceId, scan, cancellationToken);
            committed.TrySetResult();
            await releaseAcknowledgement.Task;
        }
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
