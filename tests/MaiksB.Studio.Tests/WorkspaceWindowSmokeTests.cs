using MaiksB.Studio.Localization;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.ReactiveUI;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Automation;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.Persistence;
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

    internal static Task WaitForDocumentIdleAsync(DocumentViewModel viewModel) =>
        viewModel.Operations.WhenAnyValue(operations => operations.IsBusy)
            .FirstAsync(isBusy => !isBusy).ToTask().WaitAsync(TimeSpan.FromSeconds(10));

    private static async Task WaitForBrowserCandidateAsync(SourceBrowserViewModel browser, string relativePath)
    {
        if (browser.Candidates.Any(candidate => candidate.RelativePath == relativePath)) return;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SourceBrowserViewModel.Candidates) &&
                browser.Candidates.Any(candidate => candidate.RelativePath == relativePath)) ready.TrySetResult();
        }
        browser.PropertyChanged += Changed;
        try
        {
            if (browser.Candidates.Any(candidate => candidate.RelativePath == relativePath)) ready.TrySetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { browser.PropertyChanged -= Changed; }
    }

    private static Task<Unit> ExecuteBoundCommand(System.Windows.Input.ICommand command, SearchHit? hit = null) => command switch
    {
        ReactiveCommand<Unit, Unit> unitCommand => unitCommand.Execute().ToTask(),
        ReactiveCommand<SearchHit, Unit> hitCommand when hit is not null => hitCommand.Execute(hit).ToTask(),
        _ => throw new InvalidOperationException("A search hit is required by this headless command.")
    };

    private static T FindSourceControl<T>(MainWindow window, string name) where T : Control =>
        window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<T>(name)!;


    private static T FindDocumentControl<T>(MainWindow window, string name) where T : Control =>
        window.FindControl<DocumentView>("DocumentView")!.FindControl<T>(name)!;
    private static Button FindSearchButton(MainWindow window) =>
        window.FindControl<SearchView>("SearchInputView")!.FindControl<Button>("SearchButton")!;

    private static Button FindOpenWorkspaceButton(MainWindow window) =>
        window.FindControl<WorkspaceView>("WorkspaceSelectionView")!.FindControl<Button>("OpenWorkspaceButton")!;

    private static Task<Unit> ExecuteSearch(DocumentViewModel viewModel, SearchViewModel search)
    {
        if (!viewModel.Operations.IsActive)
            throw new InvalidOperationException("The containing window must activate the shared operation lifecycle before a search command.");
        return ExecuteBoundCommand(search.SearchCommand);
    }

    private static void ActivateWindowOperations(WorkspaceViewModel workspace)
    {
        workspace.Operations.Deactivate();
        workspace.Operations.Activate();
        workspace.Presentation.CaptureOwner().Resources?.Activate();
    }

    private static void DeactivateWindowOperations(WorkspaceViewModel workspace) => workspace.Operations.Deactivate();

    private static void LayoutWindow(Window window)
    {
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var size = new Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Rect(0, 0, size.Width, size.Height));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
    }

    private static void ExecuteBoundCommandDetached(System.Windows.Input.ICommand command)
    {
        void Execute() => ((ReactiveCommand<Unit, Unit>)command).Execute().Subscribe();
        if (Dispatcher.UIThread.CheckAccess()) Execute();
        else Dispatcher.UIThread.InvokeAsync(Execute).GetAwaiter().GetResult();
    }

    internal static void SetupHeadless()
    {
        Assert.IsType<App>(Application.Current);
        Assert.True(Dispatcher.UIThread.CheckAccess());
    }

    /// <summary>Guided setup delegates to existing commands and keeps completed steps after later cancellation.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task GuidedSetupUsesExistingWorkspaceAndSourceCommandsWithoutUndoingCompletedSteps()
    {
        SetupHeadless();
        using var revokedWorkspace = new TemporaryDirectory();
        using var revokedSource = new TemporaryDirectory();
        using var activeWorkspace = new TemporaryDirectory();
        using var newSource = new TemporaryDirectory();
        var longWorkspacePath = Path.Combine(revokedWorkspace.Path,
            $"workspace-{new string('w', 36)}", $"area-{new string('a', 36)}", $"project-{new string('p', 36)}");
        Directory.CreateDirectory(longWorkspacePath);
        await File.WriteAllTextAsync(Path.Combine(revokedSource.Path, "revoked.md"), "old disabled grant");
        await File.WriteAllTextAsync(Path.Combine(newSource.Path, "allowed.md"), "new explicit grant");

        var modules = WorkspaceViewModelFixture.Create();
        var workspace = modules.Workspace;
        var sources = modules.SourceManager;
        await workspace.OpenWorkspaceAsync(longWorkspacePath);
        await sources.ImportFolderAsync(revokedSource.Path);
        sources.SelectedSource = Assert.Single(sources.Sources);
        await sources.RevokeSelectedSourceAsync();
        var revokedOwner = Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session);
        var revokedReader = Assert.IsAssignableFrom<IWorkspaceSourceGrantReader>(revokedOwner);
        var oldGrant = Assert.Single(await revokedReader.ReadSourceGrantsAsync(revokedOwner.Id, CancellationToken.None));
        Assert.False(oldGrant.IsEnabled);
        await workspace.OpenWorkspaceAsync(activeWorkspace.Path);

        var picker = new CancellableFirstFolderPicker(null, longWorkspacePath, null, longWorkspacePath, newSource.Path);
        var window = new MainWindow(workspace, modules.Search, modules.Document, sources, picker) { Width = 560, Height = 400 };
        try
        {
            window.Show();
            LayoutWindow(window);
            var shell = Assert.IsType<DesktopShellViewModel>(window.DataContext);
            var setup = shell.Setup;
            var activeBefore = Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session);
            var setupEntry = window.FindControl<Button>("SetupEntryButton")!;
            AssertControlWithinClient(setupEntry, window);
            Assert.Equal(workspace.Copy.SetupEntry, AutomationProperties.GetName(setupEntry));
            PressEnterOnButton(window, setupEntry);
            LayoutWindow(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            var setupOverlay = window.FindControl<Border>("SetupOverlay")!;
            var setupDialog = window.FindControl<Border>("SetupDialog")!;
            Assert.True(setupOverlay.IsVisible);
            AssertControlWithinClient(setupOverlay, window);
            Assert.Equal(workspace.Copy.SetupTitle, window.FindControl<TextBlock>("SetupTitle")!.Text);
            AssertControlWithinDialog(window.FindControl<TextBlock>("SetupTitle")!, setupDialog);
            AssertControlWithinDialog(window.FindControl<Button>("SetupLanguageButton")!, setupDialog);
            Assert.Equal(workspace.Copy.SetupWorkspaceStep, window.FindControl<TextBlock>("SetupWorkspaceHeading")!.Text);
            AssertVisibleKeyboardFocus(window.FindControl<Button>("SetupChooseWorkspaceButton")!);
            Assert.Same(activeBefore, workspace.Presentation.CaptureOwner().Session);
            Assert.Empty(sources.Sources);
            var setupChooseWorkspace = window.FindControl<Button>("SetupChooseWorkspaceButton")!;
            Assert.True(setupChooseWorkspace.IsFocused);
            var setupClose = window.FindControl<Button>("SetupCloseButton")!;
            var setupLanguage = window.FindControl<Button>("SetupLanguageButton")!;
            var mainOpenWorkspace = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!
                .FindControl<Button>("OpenWorkspaceButton")!;
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(setupClose, AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(setupLanguage, AssertSetupFocusInside(window, setupOverlay));
            Assert.False(mainOpenWorkspace.IsEffectivelyEnabled);
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(setupClose, AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(setupChooseWorkspace, AssertSetupFocusInside(window, setupOverlay));

            var pendingWorkspaceSelection = ExecuteBoundCommand(window.FindControl<Button>("SetupChooseWorkspaceButton")!.Command!);
            await picker.FirstPickerEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            var cancelActiveOperation = window.FindControl<Button>("SetupCancelOperationButton")!;
            Assert.True(cancelActiveOperation.IsVisible);
            await ExecuteBoundCommand(cancelActiveOperation.Command!);
            await pendingWorkspaceSelection.WaitAsync(TimeSpan.FromSeconds(3));
            LayoutWindow(window);
            Assert.False(workspace.Operations.IsBusy);
            Assert.True(setup.IsWorkspaceStep);
            Assert.Same(activeBefore, workspace.Presentation.CaptureOwner().Session);

            PressEnterOnButton(window, window.FindControl<Button>("SetupCloseButton")!);
            LayoutWindow(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.False(window.FindControl<Border>("SetupOverlay")!.IsVisible);
            AssertVisibleKeyboardFocus(setupEntry);
            Assert.Same(activeBefore, workspace.Presentation.CaptureOwner().Session);
            Assert.Equal(Path.GetFullPath(activeWorkspace.Path), workspace.WorkspacePath);

            AssertVisibleKeyboardFocus(setupEntry);
            PressEnterOnFocusedButton(window, setupEntry);
            var chooseWorkspace = window.FindControl<Button>("SetupChooseWorkspaceButton")!;
            PressEnterOnButton(window, chooseWorkspace);
            LayoutWindow(window);
            Assert.Equal(2, picker.CallCount);
            Assert.True(setup.IsOpen);
            Assert.True(setup.IsWorkspaceStep);
            Assert.Same(activeBefore, workspace.Presentation.CaptureOwner().Session);
            Assert.Equal(Path.GetFullPath(activeWorkspace.Path), workspace.WorkspacePath);

            await WaitForCanExecute(setup.OpenWorkspaceCommand, expected: true);
            PressEnterOnButton(window, chooseWorkspace);
            await setup.WhenAnyValue(setupViewModel => setupViewModel.IsSourceStep)
                .FirstAsync(isSourceStep => isSourceStep)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(3));
            LayoutWindow(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Equal(3, picker.CallCount);
            Assert.True(setup.IsSourceStep);
            var sourceStepImportButton = window.FindControl<Button>("SetupImportSourceButton")!;
            AssertVisibleKeyboardFocus(sourceStepImportButton);
            Assert.Equal(Path.GetFullPath(longWorkspacePath), workspace.WorkspacePath);
            Assert.Empty(sources.Sources);
            var reopened = Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session);
            var reopenedReader = Assert.IsAssignableFrom<IWorkspaceSourceGrantReader>(reopened);
            var persistedRevokedGrant = Assert.Single(await reopenedReader.ReadSourceGrantsAsync(reopened.Id, CancellationToken.None));
            Assert.Equal(oldGrant.SourceId, persistedRevokedGrant.SourceId);
            Assert.False(persistedRevokedGrant.IsEnabled);

            var trustNotice = window.FindControl<TextBlock>("SetupSourceTrustNotice")!;
            var explanation = window.FindControl<TextBlock>("SetupSourcesExplanation")!;
            var workspacePathText = window.FindControl<TextBlock>("SetupWorkspacePath")!;
            var importButton = window.FindControl<Button>("SetupImportSourceButton")!;
            var setupScrollViewer = window.FindControl<ScrollViewer>("SetupDialogScrollViewer")!;
            var setupScrollableContent = window.FindControl<StackPanel>("SetupDialogScrollableContent")!;
            setupScrollViewer.ApplyTemplate();
            LayoutWindow(window);
            Assert.Equal(560, window.ClientSize.Width);
            Assert.Equal(400, window.ClientSize.Height);
            Assert.Equal(ScrollBarVisibility.Auto, setupScrollViewer.VerticalScrollBarVisibility);
            Assert.Equal(ScrollBarVisibility.Disabled, setupScrollViewer.HorizontalScrollBarVisibility);
            Assert.True(setupScrollViewer.Bounds.Height > 0);
            Assert.True(setupScrollViewer.Bounds.Width > 0);
            Assert.True(workspacePathText.Bounds.Height > 24,
                $"Expected the long workspace path to wrap; pathBounds={workspacePathText.Bounds}, viewport={setupScrollViewer.Bounds}.");
            Assert.True(workspacePathText.Bounds.Width <= setupScrollViewer.Bounds.Width);
            AssertControlWithinDialog(window.FindControl<TextBlock>("SetupTitle")!, setupDialog);
            AssertControlWithinDialog(window.FindControl<Button>("SetupLanguageButton")!, setupDialog);
            AssertControlWithinDialog(window.FindControl<Button>("SetupCloseButton")!, setupDialog);
            AssertControlWithinDialog(window.FindControl<Button>("SetupFinishButton")!, setupDialog);
            Assert.DoesNotContain(setupScrollViewer, window.FindControl<TextBlock>("SetupTitle")!.GetVisualAncestors());
            Assert.DoesNotContain(setupScrollViewer, window.FindControl<Button>("SetupCloseButton")!.GetVisualAncestors());
            Assert.True(trustNotice.IsVisible);
            AssertControlWithinClient(trustNotice, window);
            Assert.Equal(workspace.Copy.SourceTrustNotice, trustNotice.Text);
            Assert.True(explanation.IsVisible);
            AssertControlWithinClient(explanation, window);
            Assert.Contains("nicht zurückgenommen", explanation.Text, StringComparison.Ordinal);
            Assert.Equal(Path.GetFullPath(longWorkspacePath), workspacePathText.Text);
            Assert.True(workspacePathText.Text!.Length > 100);
            Assert.True(importButton.IsFocused);
            AssertVisibleKeyboardFocus(importButton);
            Assert.Equal(sources.ImportLabel, AutomationProperties.GetName(importButton));
            AssertControlWithinClient(importButton, window);
            AssertControlWithinClient(window.FindControl<Button>("SetupLanguageButton")!, window);
            var finish = window.FindControl<Button>("SetupFinishButton")!;
            Assert.True(finish.IsVisible);
            AssertControlWithinDialog(trustNotice, setupDialog);
            AssertControlWithinDialog(explanation, setupDialog);
            AssertControlWithinDialog(workspacePathText, setupDialog);
            AssertControlWithinDialog(importButton, setupDialog);
            AssertControlWithinViewport(importButton, setupScrollViewer);

            await ExecuteBoundCommand(window.FindControl<Button>("SetupLanguageButton")!.Command!);
            LayoutWindow(window);
            Assert.Equal(UiLanguage.English, workspace.Language);
            Assert.Equal(workspace.Copy.SetupTitle, window.FindControl<TextBlock>("SetupTitle")!.Text);
            Assert.Equal(workspace.Copy.SetupSourcesStep, window.FindControl<TextBlock>("SetupSourcesHeading")!.Text);
            Assert.Equal(workspace.Copy.SetupEntry, AutomationProperties.GetName(setupEntry));
            Assert.Equal("Only folders you control. Untrusted concurrent writes are not detected or prevented.", trustNotice.Text);
            Assert.Contains("are not undone", explanation.Text, StringComparison.Ordinal);
            AssertControlWithinDialog(window.FindControl<TextBlock>("SetupTitle")!, setupDialog);
            AssertControlWithinDialog(window.FindControl<Button>("SetupLanguageButton")!, setupDialog);
            AssertControlWithinDialog(window.FindControl<Button>("SetupCloseButton")!, setupDialog);
            AssertControlWithinDialog(finish, setupDialog);
            await ExecuteBoundCommand(window.FindControl<Button>("SetupLanguageButton")!.Command!);
            LayoutWindow(window);
            Assert.Equal(UiLanguage.Deutsch, workspace.Language);
            Assert.Equal(workspace.Copy.SourceTrustNotice, trustNotice.Text);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(window.FindControl<Button>("SetupCloseButton"), AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(finish, AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(setupLanguage, AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(finish, AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(window.FindControl<Button>("SetupCloseButton"), AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(importButton, AssertSetupFocusInside(window, setupOverlay));

            await ExecuteBoundCommand(importButton.Command!);
            await WaitForCanExecute(importButton.Command!, expected: true);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Equal(4, picker.CallCount);
            AssertVisibleKeyboardFocus(importButton);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(window.FindControl<Button>("SetupCloseButton"), AssertSetupFocusInside(window, setupOverlay));
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Same(importButton, AssertSetupFocusInside(window, setupOverlay));
            AssertVisibleKeyboardFocus(importButton);
            Assert.True(setup.IsOpen);
            Assert.True(setup.IsSourceStep);
            Assert.Empty(sources.Sources);
            Assert.Equal(reopened.Id, Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session).Id);

            PressEnterOnButton(window, window.FindControl<Button>("SetupCloseButton")!);
            LayoutWindow(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.False(window.FindControl<Border>("SetupOverlay")!.IsVisible);
            AssertVisibleKeyboardFocus(setupEntry);
            Assert.Equal(reopened.Id, Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session).Id);
            Assert.Empty(sources.Sources);

            AssertVisibleKeyboardFocus(setupEntry);
            PressEnterOnFocusedButton(window, setupEntry);
            var sourceStepWorkspaceButton = window.FindControl<Button>("SetupChooseWorkspaceButton")!;
            AssertVisibleKeyboardFocus(sourceStepWorkspaceButton);
            PressEnterOnFocusedButton(window, sourceStepWorkspaceButton);
            await setup.WhenAnyValue(setupViewModel => setupViewModel.IsSourceStep)
                .FirstAsync(isSourceStep => isSourceStep)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(3));
            LayoutWindow(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Equal(5, picker.CallCount);
            Assert.True(setup.IsSourceStep);
            Assert.Equal(reopened.Id, Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session).Id);

            await ExecuteBoundCommand(importButton.Command!);
            await WaitForCanExecute(importButton.Command!, expected: true);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.Equal(6, picker.CallCount);
            var addedGrant = Assert.Single(sources.Sources);
            Assert.Equal(Path.GetFullPath(newSource.Path), addedGrant.Root);
            PressEnterOnButton(window, finish);
            LayoutWindow(window);
            Assert.False(window.FindControl<Border>("SetupOverlay")!.IsVisible);
            AssertVisibleKeyboardFocus(setupEntry);
            Assert.Equal(reopened.Id, Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session).Id);
            Assert.Equal(addedGrant.SourceId, Assert.Single(sources.Sources).SourceId);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            DeactivateWindowOperations(workspace);
            await sources.DisposeWatchersAsync();
        }
    }

    /// <summary>A dismissed first-step picker leaves the visible focus on its opening action.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task GuidedSetupKeepsWorkspacePickerButtonFocusedAfterDismissal()
    {
        SetupHeadless();
        using var activeWorkspace = new TemporaryDirectory();
        var modules = WorkspaceViewModelFixture.Create();
        var workspace = modules.Workspace;
        await workspace.OpenWorkspaceAsync(activeWorkspace.Path);
        var picker = new HeldDismissibleFolderPicker();
        var window = new MainWindow(workspace, modules.Search, modules.Document, modules.SourceManager, picker)
        {
            Width = 560,
            Height = 400
        };

        try
        {
            window.Show();
            LayoutWindow(window);
            var activeBefore = Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session);
            var owner = Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session);
            var grantReader = Assert.IsAssignableFrom<IWorkspaceSourceGrantReader>(owner);
            Assert.Empty(await grantReader.ReadSourceGrantsAsync(owner.Id, CancellationToken.None));

            var setupEntry = window.FindControl<Button>("SetupEntryButton")!;
            PressEnterOnButton(window, setupEntry);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            var setup = Assert.IsType<DesktopShellViewModel>(window.DataContext).Setup;
            var chooseWorkspace = window.FindControl<Button>("SetupChooseWorkspaceButton")!;
            Assert.True(setup.IsOpen);
            Assert.True(setup.IsWorkspaceStep);
            AssertVisibleKeyboardFocus(chooseWorkspace);

            PressEnterOnFocusedButton(window, chooseWorkspace);
            await picker.FirstPickerEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, picker.CallCount);

            picker.DismissFirst();
            await WaitForCanExecute(setup.OpenWorkspaceCommand, expected: true);
            LayoutWindow(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

            Assert.True(setup.IsOpen);
            Assert.True(setup.IsWorkspaceStep);
            Assert.Same(activeBefore, workspace.Presentation.CaptureOwner().Session);
            Assert.Same(chooseWorkspace, window.FocusManager?.GetFocusedElement());
            AssertVisibleKeyboardFocus(chooseWorkspace);
            Assert.Empty(await grantReader.ReadSourceGrantsAsync(owner.Id, CancellationToken.None));

            PressEnterOnFocusedButton(window, chooseWorkspace);
            await picker.SecondPickerEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(2, picker.CallCount);
            Assert.True(setup.IsOpen);
            Assert.True(setup.IsWorkspaceStep);
            Assert.Same(activeBefore, workspace.Presentation.CaptureOwner().Session);
            Assert.Empty(await grantReader.ReadSourceGrantsAsync(owner.Id, CancellationToken.None));

            picker.DismissSecond();
            await WaitForCanExecute(setup.OpenWorkspaceCommand, expected: true);
            LayoutWindow(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            DeactivateWindowOperations(workspace);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    /// <summary>Setup keeps its header and actions fixed while oversized content scrolls to a reachable action.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void GuidedSetupKeepsHeaderAndFooterVisibleWhenContentOverflows()
    {
        SetupHeadless();
        var modules = WorkspaceViewModelFixture.Create();
        var workspace = modules.Workspace;
        var window = new MainWindow(workspace, modules.Search, modules.Document, modules.SourceManager)
        {
            Width = 560,
            Height = 400
        };
        // The headless window stub does not apply the app's Fluent ScrollViewer template.
        // Use Avalonia's real content presenter here so the overflow assertions exercise scrolling.
        window.FindControl<ScrollViewer>("SetupDialogScrollViewer")!.Template =
            new FuncControlTemplate<ScrollViewer>((scrollViewer, _) => new ScrollContentPresenter
            {
                Name = "PART_ContentPresenter",
                Content = scrollViewer.Content,
                CanVerticallyScroll = true,
                CanHorizontallyScroll = false
            });
        try
        {
            var setupScrollViewer = window.FindControl<ScrollViewer>("SetupDialogScrollViewer")!;
            var setupScrollableContent = window.FindControl<StackPanel>("SetupDialogScrollableContent")!;
            var chooseWorkspace = window.FindControl<Button>("SetupChooseWorkspaceButton")!;
            var spacerIndex = setupScrollableContent.Children.IndexOf(chooseWorkspace);
            Assert.True(spacerIndex >= 0);
            setupScrollableContent.Children.Insert(spacerIndex, new Border { Height = 500 });

            window.Show();
            LayoutWindow(window);
            PressEnterOnButton(window, window.FindControl<Button>("SetupEntryButton")!);
            LayoutWindow(window);

            var setupDialog = window.FindControl<Border>("SetupDialog")!;
            var setupTitle = window.FindControl<TextBlock>("SetupTitle")!;
            var setupClose = window.FindControl<Button>("SetupCloseButton")!;
            var setupFinish = window.FindControl<Button>("SetupFinishButton")!;
            setupScrollViewer.ApplyTemplate();
            LayoutWindow(window);
            Assert.True(window.FindControl<Border>("SetupOverlay")!.IsVisible);
            Assert.True(setupScrollViewer.IsVisible,
                $"dialog={setupDialog.Bounds}, scroll={setupScrollViewer.Bounds}, content={setupScrollableContent.Bounds}.");
            Assert.Equal(560, window.ClientSize.Width);
            Assert.Equal(400, window.ClientSize.Height);
            Assert.True(setupScrollViewer.Extent.Height > setupScrollViewer.Viewport.Height,
                $"Synthetic setup content should overflow; scroll={setupScrollViewer.Bounds}, viewport={setupScrollViewer.Viewport}, extent={setupScrollViewer.Extent}.");
            var titlePosition = setupTitle.TranslatePoint(new Point(0, 0), setupDialog);
            var closePosition = setupClose.TranslatePoint(new Point(0, 0), setupDialog);
            var finishPosition = setupFinish.TranslatePoint(new Point(0, 0), setupDialog);
            Assert.True(titlePosition.HasValue);
            Assert.True(closePosition.HasValue);
            Assert.True(finishPosition.HasValue);

            setupScrollViewer.ScrollToEnd();
            LayoutWindow(window);
            Assert.True(setupScrollViewer.Offset.Y > 0,
                $"Expected positive vertical scroll movement; offset={setupScrollViewer.Offset}, viewport={setupScrollViewer.Viewport}, extent={setupScrollViewer.Extent}.");
            Assert.Equal(titlePosition.Value, setupTitle.TranslatePoint(new Point(0, 0), setupDialog));
            Assert.Equal(closePosition.Value, setupClose.TranslatePoint(new Point(0, 0), setupDialog));
            Assert.Equal(finishPosition.Value, setupFinish.TranslatePoint(new Point(0, 0), setupDialog));
            AssertControlWithinDialog(setupTitle, setupDialog);
            AssertControlWithinDialog(setupClose, setupDialog);
            AssertControlWithinDialog(setupFinish, setupDialog);
            AssertControlWithinClient(setupTitle, window);
            AssertControlWithinClient(setupClose, window);
            AssertControlWithinClient(setupFinish, window);
            BringIntoViewport(chooseWorkspace, window, setupScrollViewer);
            AssertControlWithinViewport(chooseWorkspace, setupScrollViewer);
            Assert.True(setupScrollViewer.Offset.Y > 0);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            DeactivateWindowOperations(workspace);
            modules.SourceManager.DisposeWatchersAsync().GetAwaiter().GetResult();
        }
    }

    /// <summary>The source trust reminder is visible before the picker and follows the live language switch.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void SourceTrustNoticeAndImportRemainReachableAtMinimumWindowSizeWithLongSourceList()
    {
        SetupHeadless();
        var modules = WorkspaceViewModelFixture.Create();
        var picker = new ControlledFolderPicker(null);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager, picker);
        window.Width = 560;
        window.Height = 400;
        try
        {
            var sourceView = window.FindControl<SourceManagerView>("SourceManagerView")!;
            var sourceList = FindSourceControl<ListBox>(window, "SourceListBox");
            var notice = FindSourceControl<TextBlock>(window, "SourceTrustNotice");
            var importButton = FindSourceControl<Button>(window, "ImportButton");
            var sourceManagerScrollViewer = FindSourceControl<ScrollViewer>(window, "SourceManagerScrollViewer");
            var reindexButton = FindSourceControl<Button>(window, "ReindexButton");
            var revokeButton = FindSourceControl<Button>(window, "RevokeButton");
            window.Show();
            LayoutWindow(window);
            var previewMode = window.FindControl<CheckBox>("PreviewMode")!;
            Assert.True(previewMode.Focus(NavigationMethod.Tab));
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            LayoutWindow(window);
            Assert.True(previewMode.IsChecked);
            sourceManagerScrollViewer.ApplyTemplate();
            sourceList.ItemsSource = Enumerable.Range(1, 24)
                .Select(index => new SyntheticSourceRow($"/synthetic/long-source-{index:00}"))
                .ToArray();
            LayoutWindow(window);

            Assert.Equal(24, sourceList.ItemCount);
            Assert.True(sourceList.Bounds.Height > 0,
                $"window={window.Bounds}, client={window.ClientSize}, source={sourceView.Bounds}, list={sourceList.Bounds}, visible={sourceList.IsVisible}.");
            Assert.True(sourceList.Bounds.Height <= 112);
            Assert.Equal(ScrollBarVisibility.Auto, ScrollViewer.GetVerticalScrollBarVisibility(sourceList));
            Assert.True(notice.IsVisible);
            Assert.Equal(TextWrapping.Wrap, notice.TextWrapping);
            Assert.True(notice.Bounds.Width > 0);
            Assert.True(notice.Bounds.Height > 0);
            Assert.True(sourceView.Content is Grid { ClipToBounds: true } sourceGrid &&
                Grid.GetRow(sourceManagerScrollViewer) == 0 && Grid.GetRow(notice) == 0 && Grid.GetRow(importButton) == 0 &&
                sourceManagerScrollViewer.Content is StackPanel sourceContent &&
                sourceContent.Children.Contains(notice) && sourceContent.Children.Contains(importButton) && sourceContent.Children.Contains(sourceList) && sourceContent.Children.Contains(FindSourceControl<Button>(window, "CancelImportButton")) &&
                sourceContent.Children.Contains(FindSourceControl<Button>(window, "RetryRevocationCleanupButton")) &&
                sourceContent.Children.Contains(FindSourceControl<TextBlock>(window, "SourceStatus")) &&
                sourceContent.Children.Contains(FindSourceControl<TextBlock>(window, "OperationErrorMessage")) &&
                sourceContent.Children.Any(child => child is Grid actionsGrid &&
                    actionsGrid.Children.Contains(reindexButton) && actionsGrid.Children.Contains(revokeButton)));
            Assert.Equal("Nur selbst kontrollierte Ordner. Parallele Schreibzugriffe Unvertrauenswürdiger werden weder erkannt noch verhindert.", notice.Text);
            Assert.Equal(ScrollBarVisibility.Auto, sourceManagerScrollViewer.VerticalScrollBarVisibility);
            Assert.Equal(0, sourceManagerScrollViewer.Offset.Y);
            Assert.True(sourceManagerScrollViewer.Bounds.Height > 0 &&
                sourceManagerScrollViewer.Bounds.Height <= sourceView.Bounds.Height,
                $"window={window.Bounds}, source={sourceView.Bounds}, scroller={sourceManagerScrollViewer.Bounds}, grid={((Grid)sourceView.Content).Bounds}, notice={notice.Bounds}, import={importButton.Bounds}, reindex={reindexButton.Bounds}, list={sourceList.Bounds}.");
            Assert.True(sourceManagerScrollViewer.Extent.Height > sourceManagerScrollViewer.Viewport.Height,
                $"Expected the source content to require scrolling; source={sourceView.Bounds}, viewport={sourceManagerScrollViewer.Viewport}, extent={sourceManagerScrollViewer.Extent}.");
            AssertControlWithinClient(notice, window);
            AssertControlWithinClient(importButton, window);

            BringIntoViewport(notice, window, sourceManagerScrollViewer);
            BringIntoViewport(importButton, window, sourceManagerScrollViewer);
            PressEnterOnButton(window, importButton);
            Assert.Equal(1, picker.CallCount);
            BringIntoViewport(sourceList, window, sourceManagerScrollViewer);
            Assert.True(sourceManagerScrollViewer.Offset.Y > 0,
                $"Expected the source pane to scroll to the list; viewport={sourceManagerScrollViewer.Viewport}, extent={sourceManagerScrollViewer.Extent}, offset={sourceManagerScrollViewer.Offset}.");
            Assert.Equal(24, sourceList.ItemCount);

            BringIntoViewport(reindexButton, window, sourceManagerScrollViewer);
            BringIntoViewport(revokeButton, window, sourceManagerScrollViewer);

            window.FindControl<Button>("LanguageButton")!.Command!.Execute(null);
            LayoutWindow(window);
            Assert.True(notice.IsVisible);
            Assert.Equal("Only folders you control. Untrusted concurrent writes are not detected or prevented.", notice.Text);
            BringIntoViewport(notice, window, sourceManagerScrollViewer);
            AssertControlWithinClient(notice, window);
            BringIntoViewport(importButton, window, sourceManagerScrollViewer);
            AssertControlWithinClient(importButton, window);
            BringIntoViewport(sourceList, window, sourceManagerScrollViewer);
            BringIntoViewport(reindexButton, window, sourceManagerScrollViewer);
            BringIntoViewport(revokeButton, window, sourceManagerScrollViewer);

            window.FindControl<Button>("LanguageButton")!.Command!.Execute(null);
            LayoutWindow(window);
            Assert.True(notice.IsVisible);
            Assert.Equal("Nur selbst kontrollierte Ordner. Parallele Schreibzugriffe Unvertrauenswürdiger werden weder erkannt noch verhindert.", notice.Text);
            BringIntoViewport(notice, window, sourceManagerScrollViewer);
            AssertControlWithinClient(notice, window);
            BringIntoViewport(importButton, window, sourceManagerScrollViewer);
            AssertControlWithinClient(importButton, window);
            BringIntoViewport(sourceList, window, sourceManagerScrollViewer);
            BringIntoViewport(reindexButton, window, sourceManagerScrollViewer);
            BringIntoViewport(revokeButton, window, sourceManagerScrollViewer);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            DeactivateWindowOperations(modules.Workspace);
        }
    }

    /// <summary>The visible workspace action uses the native-picker boundary and publishes only to the selected target.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WorkspaceBackupButtonHandlesPickerCancellationSuccessAndExistingTarget()
    {
        SetupHeadless();
        using var workspaceRoot = new TemporaryDirectory();
        using var outputRoot = new TemporaryDirectory();
        using var sourceRoot = new TemporaryDirectory();
        var destination = Path.Combine(outputRoot.Path, "selected-backup.sqlite");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        var view = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        var nextSelection = (string?)null;
        view.SnapshotPickerFactory = _ => new TestWorkspaceSnapshotPicker(() => nextSelection);
        try
        {
            window.Show();
            LayoutWindow(window);
            ActivateWindowOperations(modules.Workspace);
            await modules.Workspace.OpenWorkspaceAsync(workspaceRoot.Path);
            var session = Assert.IsAssignableFrom<IWorkspaceSession>(modules.Workspace.Presentation.CaptureOwner().Session);
            Assert.True(WorkspaceId.TryParse(session.Id, out var workspaceId));
            var learningPath = Assert.IsType<WorkspaceLearningPath>((await new LearningPathOperations()
                .CreateAsync(workspaceId, (IWorkspaceLearningPathStore)session, "Synthetic backup path")).Path);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations()
                .CreateAsync(workspaceId, session.Notes, "Synthetic note for backup dialog")).Note);
            var sourceFileText = "Synthetic source file must not enter the backup.";
            var sourceFile = Path.Combine(sourceRoot.Path, "source.md");
            await File.WriteAllTextAsync(sourceFile, sourceFileText);
            var sourceId = Guid.NewGuid().ToString("N");
            await session.GrantSourceAsync(workspaceId.Value, sourceId, sourceRoot.Path, CancellationToken.None);
            await session.DisableSourceAsync(sourceId, CancellationToken.None);

            var backupButton = view.FindControl<Button>("SaveWorkspaceSnapshotButton")!;
            var status = view.FindControl<TextBlock>("WorkspaceSnapshotStatus")!;
            var backupRestoreToggle = view.FindControl<Button>("WorkspaceBackupRestoreToggle")!;
            PressEnterOnButton(window, backupRestoreToggle);
            Assert.True(backupButton.IsVisible);
            Assert.True(backupButton.Command!.CanExecute(Unit.Default));

            await ExecuteBoundCommand(backupButton.Command);
            Dispatcher.UIThread.RunJobs();
            Assert.False(File.Exists(destination));
            Assert.Equal("Backup abgebrochen.", status.Text);

            nextSelection = destination;
            await ExecuteBoundCommand(backupButton.Command);
            Dispatcher.UIThread.RunJobs();
            Assert.True(File.Exists(destination));
            Assert.Equal("Backup wurde gespeichert.", status.Text);
            using (var snapshot = SqliteTestConnectionFactory.Open(destination, SqliteOpenMode.ReadOnly))
            {
                Assert.Equal(10L, Convert.ToInt64(ExecuteSnapshotScalar(snapshot, "PRAGMA user_version;")));
                Assert.Equal(learningPath.Id, ExecuteSnapshotScalar(snapshot, "SELECT path_id FROM learning_paths;"));
                Assert.Equal(learningPath.Name, ExecuteSnapshotScalar(snapshot, "SELECT name FROM learning_paths;"));
                Assert.Equal(note.Id, ExecuteSnapshotScalar(snapshot, "SELECT note_id FROM notes;"));
                Assert.Equal(note.Content, ExecuteSnapshotScalar(snapshot, "SELECT content FROM notes;"));
                Assert.Equal(0L, Convert.ToInt64(ExecuteSnapshotScalar(snapshot,
                    $"SELECT enabled FROM source_grants WHERE source_id='{sourceId}';")));
                Assert.Equal(0L, Convert.ToInt64(ExecuteSnapshotScalar(snapshot,
                    "SELECT count(*) FROM sqlite_schema WHERE name='index_entries';")));
                Assert.Equal(0L, Convert.ToInt64(ExecuteSnapshotScalar(snapshot,
                    "SELECT count(*) FROM sqlite_schema WHERE name LIKE 'search_fts%';")));
            }
            Assert.DoesNotContain(sourceFileText,
                System.Text.Encoding.UTF8.GetString(await File.ReadAllBytesAsync(destination)), StringComparison.Ordinal);
            Assert.Equal(new[] { destination }, Directory.GetFiles(outputRoot.Path));

            var existingBytes = await File.ReadAllBytesAsync(destination);
            await ExecuteBoundCommand(backupButton.Command);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(existingBytes, await File.ReadAllBytesAsync(destination));
            Assert.Equal("Die Zieldatei existiert bereits und blieb unverändert.", status.Text);

            nextSelection = Path.Combine(outputRoot.Path, "missing-parent", "failed-backup.sqlite");
            await ExecuteBoundCommand(backupButton.Command);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Das Backup konnte nicht gespeichert werden.", status.Text);

            modules.Workspace.Language = UiLanguage.English;
            Assert.Equal("Save backup", backupButton.Content is TextBlock label ? label.Text : null);
            Assert.Equal("The backup could not be saved.", status.Text);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            DeactivateWindowOperations(modules.Workspace);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task BackupRestoreFlyoutKeepsMinimumWindowUsableAndKeyboardReachable()
    {
        SetupHeadless();
        using var workspaceRoot = new TemporaryDirectory();
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        var workspaceView = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        var toggle = workspaceView.FindControl<Button>("WorkspaceBackupRestoreToggle")!;
        window.Width = 560;
        window.Height = 400;
        try
        {
            window.Show();
            LayoutWindow(window);
            ActivateWindowOperations(modules.Workspace);
            await modules.Workspace.OpenWorkspaceAsync(workspaceRoot.Path);
            LayoutWindow(window);

            var sourceScrollViewer = FindSourceControl<ScrollViewer>(window, "SourceManagerScrollViewer");
            var themeSelector = window.FindControl<ComboBox>("ThemeModeSelector")!;
            var flyout = Assert.IsType<Flyout>(toggle.Flyout);
            Assert.Equal("Backup und Wiederherstellung", AutomationProperties.GetName(toggle));
            AssertControlWithinClient(toggle, window);
            Assert.True(sourceScrollViewer.Bounds.Height > 0,
                $"window={window.Bounds}, client={window.ClientSize}, workspace={workspaceView.Bounds}, source={window.FindControl<SourceManagerView>("SourceManagerView")!.Bounds}, scroller={sourceScrollViewer.Bounds}.");
            AssertControlWithinClient(themeSelector, window);

            PressEnterOnButton(window, toggle);
            Assert.True(flyout.IsOpen, "Enter on the compact entry must open the backup/restore actions.");
            LayoutWindow(window);

            var backupButton = workspaceView.FindControl<Button>("SaveWorkspaceSnapshotButton")!;
            var restoreName = workspaceView.FindControl<TextBox>("RestoreWorkspaceFolderNameInput")!;
            var restoreButton = workspaceView.FindControl<Button>("RestoreWorkspaceSnapshotButton")!;
            var panel = Assert.IsType<Border>(flyout.Content);
            Assert.True(panel.Bounds.Width > 0 && panel.Bounds.Width <= 320,
                $"flyout panel width={panel.Bounds.Width}.");
            Assert.True(panel.Bounds.Height > 0 && panel.Bounds.Height <= 260,
                $"flyout panel height={panel.Bounds.Height}.");
            Assert.True(sourceScrollViewer.Bounds.Height > 0,
                $"Opening the actions must not collapse the source pane: {sourceScrollViewer.Bounds}.");
            AssertControlWithinClient(themeSelector, window);
            Assert.True(backupButton.IsVisible && backupButton.Command!.CanExecute(Unit.Default));
            Assert.True(restoreName.IsVisible);
            Assert.Equal("Name des neuen Workspace-Ordners", AutomationProperties.GetName(restoreName));

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(backupButton.IsFocused || restoreName.IsFocused,
                "Keyboard focus must move from the flyout entry into an available backup/restore action.");

            modules.Workspace.RestoreWorkspaceFolderName = "synthetic-restored-workspace";
            LayoutWindow(window);
            Assert.True(restoreButton.IsEnabled && restoreButton.Command!.CanExecute(Unit.Default));
            Assert.True(restoreName.Focus(NavigationMethod.Tab, KeyModifiers.None));
            Assert.True(restoreName.IsFocused);
            Assert.Equal("Name des neuen Workspace-Ordners", AutomationProperties.GetName(restoreName));

            modules.Workspace.Language = UiLanguage.English;
            LayoutWindow(window);
            Assert.Equal("Backup and restore", AutomationProperties.GetName(toggle));
            Assert.Equal("Name for the new workspace folder", AutomationProperties.GetName(restoreName));
            Assert.Equal("Restore backup", AutomationProperties.GetName(restoreButton));
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            DeactivateWindowOperations(modules.Workspace);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private static void PressEnterOnButton(Window window, Button button)
    {
        LayoutWindow(window);
        Assert.True(button.Focus(NavigationMethod.Tab, KeyModifiers.None));
        Assert.Same(button, window.FocusManager?.GetFocusedElement());
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }


    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SourceAccessConfirmationIsExplicitLocalizedBoundToSelectionAndRebindsOwner()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var otherWorkspace = new TemporaryDirectory();
        using var rootA = new TemporaryDirectory();
        using var rootB = new TemporaryDirectory();
        var path = Path.Combine(rootA.Path, "note.md");
        await File.WriteAllTextAsync(path, "# unveränderter Rohtext");
        await File.WriteAllTextAsync(Path.Combine(rootB.Path, "other.md"), "# andere Quelle");
        var modules = WorkspaceViewModelFixture.Create();
        var sources = modules.SourceManager;
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, sources);
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspace.Path);
            await sources.ImportFolderAsync(rootA.Path);
            await sources.ImportFolderAsync(rootB.Path);
            var first = Assert.Single(sources.Sources, grant => grant.Root == rootA.Path);
            var second = Assert.Single(sources.Sources, grant => grant.Root == rootB.Path);
            var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspace.Path, default);
            async Task<SourceGrant> ReadGrant(string sourceId)
            {
                var store = await new WorkspaceStoreFactory().OpenAsync(workspace.Path, identity.Id, default);
                return Assert.Single(await store.GetSourceGrantsAsync(identity.Id.Value, default), grant => grant.SourceId == sourceId);
            }
            sources.SelectedSource = first;
            await WaitForDocumentIdleAsync(modules.Document);
            var prepare = FindSourceControl<Button>(window, "PrepareAccessModeButton");
            var confirm = FindSourceControl<Button>(window, "ConfirmAccessModeButton");
            var cancel = FindSourceControl<Button>(window, "CancelAccessModeButton");
            var mode = FindSourceControl<TextBlock>(window, "SelectedSourceAccessMode");
            var warning = FindSourceControl<TextBlock>(window, "AccessModeConfirmation");
            var scroll = FindSourceControl<ScrollViewer>(window, "SourceManagerScrollViewer");
            Assert.Equal("Zugriff: Nur lesen", mode.Text);
            Assert.False(sources.HasPendingAccessChange);
            BringIntoViewport(prepare, window, scroll);
            PressEnterOnButton(window, prepare);
            Assert.True(sources.HasPendingAccessChange);
            Assert.Contains(rootA.Path, warning.Text);
            Assert.Contains("Originaldateien", warning.Text);
            Assert.Equal(first, await ReadGrant(first.SourceId));
            BringIntoViewport(cancel, window, scroll);
            PressEnterOnButton(window, cancel);
            Assert.False(sources.HasPendingAccessChange);
            Assert.Equal(first, await ReadGrant(first.SourceId));

            await ExecuteBoundCommand(prepare.Command!);
            sources.SelectedSource = second;
            await WaitForDocumentIdleAsync(modules.Document);
            Assert.False(sources.HasPendingAccessChange);
            Assert.False(CanExecute(confirm.Command!));
            Assert.Equal(second, await ReadGrant(second.SourceId));
            sources.SelectedSource = first;
            await WaitForDocumentIdleAsync(modules.Document);
            modules.Workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal("Access: Read-only", mode.Text);
            await ExecuteBoundCommand(prepare.Command!);
            Assert.Contains("No automatic AI, MCP or Git access", warning.Text);
            Assert.Equal(first, await ReadGrant(first.SourceId));
            await ExecuteBoundCommand(confirm.Command!);
            await WaitForDocumentIdleAsync(modules.Document);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var writable = Assert.IsType<SourceGrant>(sources.SelectedSource);
            Assert.Equal(first.SourceId, writable.SourceId);
            Assert.Equal(SourceAccessMode.ReadWrite, writable.AccessMode);
            Assert.Equal(first.Generation + 1, writable.Generation);
            Assert.Equal(writable, await ReadGrant(first.SourceId));
            Assert.Equal(second, await ReadGrant(second.SourceId));
            Assert.Equal("Access: Read/write", mode.Text);
            Assert.False(sources.HasPendingAccessChange);
            await sources.ReindexAsync();
            Assert.Equal(writable, await ReadGrant(first.SourceId));

            await ExecuteBoundCommand(prepare.Command!);
            Assert.Contains("Read access remains", warning.Text);
            await ExecuteBoundCommand(confirm.Command!);
            await WaitForDocumentIdleAsync(modules.Document);
            var readOnly = Assert.IsType<SourceGrant>(sources.SelectedSource);
            Assert.Equal(SourceAccessMode.ReadOnly, readOnly.AccessMode);
            Assert.Equal(writable.Generation + 1, readOnly.Generation);
            Assert.Equal(readOnly, await ReadGrant(first.SourceId));
            Assert.Equal("# unveränderter Rohtext", await File.ReadAllTextAsync(path));
            Assert.Equal(2, sources.Sources.Count);
            await ExecuteBoundCommand(prepare.Command!);
            Assert.True(sources.HasPendingAccessChange);
            await modules.Workspace.OpenWorkspaceAsync(otherWorkspace.Path);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.False(sources.HasPendingAccessChange);
            Assert.False(CanExecute(confirm.Command!));
            Assert.Equal(readOnly, await ReadGrant(first.SourceId));
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await sources.DisposeWatchersAsync();
        }
    }

    /// <summary>Recent selection is inert until explicit open; the real shell applies accessible, localized theme choices.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RecentWorkspaceRequiresExplicitOpenAndThemeSelectorIsLocalizedAndFocusable()
    {
        SetupHeadless();
        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var workspaceC = new TemporaryDirectory();
        using var sourceA = new TemporaryDirectory();
        const string repeatedWorkspaceName = "workspace-with-a-deliberately-long-display-name-0123456789";
        var workspacePathA = Path.Combine(workspaceA.Path, "a", "team", repeatedWorkspaceName);
        var workspacePathB = Path.Combine(workspaceB.Path, "b", "team", repeatedWorkspaceName);
        var workspacePathC = Path.Combine(workspaceC.Path, "c", repeatedWorkspaceName + " — team (1)");
        Directory.CreateDirectory(workspacePathA);
        Directory.CreateDirectory(workspacePathB);
        Directory.CreateDirectory(workspacePathC);
        await File.WriteAllTextAsync(Path.Combine(sourceA.Path, "synthetic.md"), "synthetic source grant");
        Assert.Empty(WorkspaceViewModelFixture.Create().Workspace.RecentWorkspaces);
        var modules = WorkspaceViewModelFixture.Create();
        var workspace = modules.Workspace;
        await workspace.OpenWorkspaceAsync(workspacePathA);
        await modules.SourceManager.ImportFolderAsync(sourceA.Path);
        var importedGrant = Assert.Single(modules.SourceManager.Sources);
        modules.SourceManager.SelectedSource = importedGrant;
        await modules.SourceManager.RevokeSelectedSourceAsync();
        var revokedSession = Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session);
        var revokedReader = Assert.IsAssignableFrom<IWorkspaceSourceGrantReader>(revokedSession);
        var revokedGrant = Assert.Single(await revokedReader.ReadSourceGrantsAsync(revokedSession.Id, CancellationToken.None));
        Assert.False(revokedGrant.IsEnabled);
        await workspace.OpenWorkspaceAsync(workspacePathB);
        await workspace.OpenWorkspaceAsync(workspacePathC);
        Assert.Equal(new[] { Path.GetFullPath(workspacePathC), Path.GetFullPath(workspacePathB), Path.GetFullPath(workspacePathA) },
            workspace.RecentWorkspaces.Select(item => item.Root));
        Assert.Null(workspace.SelectedRecentWorkspace);
        Assert.Equal(Path.GetFullPath(workspacePathC), workspace.WorkspacePath);

        var window = new MainWindow(workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Width = 560;
        window.Height = 400;
        try
        {
            window.Show();
            LayoutWindow(window);
            var recentSelector = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!
                .FindControl<ComboBox>("RecentWorkspaceSelector")!;
            var openRecentButton = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!
                .FindControl<Button>("OpenRecentWorkspaceButton")!;
            var openWorkspaceButton = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!
                .FindControl<Button>("OpenWorkspaceButton")!;
            var languageButton = window.FindControl<Button>("LanguageButton")!;
            var themeSelector = window.FindControl<ComboBox>("ThemeModeSelector")!;
            Assert.Equal("Zuletzt in dieser Sitzung", AutomationProperties.GetName(recentSelector));
            Assert.Equal("Auswahl öffnen", AutomationProperties.GetName(openRecentButton));
            Assert.Equal("Erscheinungsbild", AutomationProperties.GetName(themeSelector));
            Assert.Equal(0, themeSelector.SelectedIndex);

            var recentLabels = workspace.RecentWorkspaces.Select(item => item.DisplayName).ToArray();
            Assert.Equal(new[]
            {
                $"1 · {repeatedWorkspaceName} — team (1)",
                $"2 · {repeatedWorkspaceName}",
                $"3 · {repeatedWorkspaceName}"
            }, recentLabels);
            Assert.Equal(recentLabels.Length, recentLabels.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.DoesNotContain(workspaceA.Path, string.Join("\n", recentLabels), StringComparison.Ordinal);
            Assert.DoesNotContain(workspaceB.Path, string.Join("\n", recentLabels), StringComparison.Ordinal);
            Assert.DoesNotContain(workspaceC.Path, string.Join("\n", recentLabels), StringComparison.Ordinal);
            var workspaceView = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
            Assert.True(workspaceView.Bounds.Width <= 320);
            foreach (var control in new Control[] { openWorkspaceButton, recentSelector, openRecentButton, languageButton, themeSelector })
                AssertControlWithinClient(control, window);

            var expectedRecent = workspace.RecentWorkspaces.Single(item => item.Root == Path.GetFullPath(workspacePathA));
            recentSelector.SelectedItem = expectedRecent;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            LayoutWindow(window);
            Assert.Same(expectedRecent, workspace.SelectedRecentWorkspace);
            var recentItemTemplate = Assert.IsAssignableFrom<IRecyclingDataTemplate>(recentSelector.ItemTemplate);
            var displayedRecentLabel = Assert.IsType<TextBlock>(recentItemTemplate.Build(expectedRecent, null));
            displayedRecentLabel.DataContext = expectedRecent;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            displayedRecentLabel.Measure(new Size(recentSelector.Bounds.Width, 32));
            displayedRecentLabel.Arrange(new Rect(0, 0, recentSelector.Bounds.Width, 32));
            Assert.Equal(expectedRecent.DisplayName, displayedRecentLabel.Text);
            Assert.Equal(expectedRecent.DisplayName, AutomationProperties.GetName(displayedRecentLabel));
            Assert.True(displayedRecentLabel.Bounds.Width <= recentSelector.Bounds.Width);
            var selectableItem = new ComboBoxItem { DataContext = expectedRecent, Content = expectedRecent };
            var accessibleSelector = new ComboBox();
            accessibleSelector.Items.Add(selectableItem);
            accessibleSelector.SelectedItem = selectableItem;
            var workspaceLayout = Assert.IsType<StackPanel>(workspaceView.Content);
            workspaceLayout.Children.Add(accessibleSelector);
            try
            {
                LayoutWindow(window);
                Assert.Same(selectableItem, accessibleSelector.SelectedItem);
                Assert.Equal(expectedRecent.DisplayName, AutomationProperties.GetName(selectableItem));
            }
            finally
            {
                workspaceLayout.Children.Remove(accessibleSelector);
                LayoutWindow(window);
            }
            Assert.Equal(Path.GetFullPath(workspacePathC), workspace.WorkspacePath);
            Assert.True(workspace.IsWorkspaceOpen);
            Assert.True(openRecentButton.IsEnabled);

            openWorkspaceButton.Focus(NavigationMethod.Tab, KeyModifiers.None);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(openWorkspaceButton.IsFocused);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(workspaceView.FindControl<Button>("WorkspaceBackupRestoreToggle")!.IsFocused);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(recentSelector.IsFocused);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(openRecentButton.IsFocused);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(languageButton.IsFocused);
            Assert.Equal(Path.GetFullPath(workspacePathC), workspace.WorkspacePath);
            await ExecuteBoundCommand(languageButton.Command!);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(UiLanguage.English, workspace.Language);
            Assert.Equal("Appearance", AutomationProperties.GetName(themeSelector));
            Assert.Equal("Recent this session", AutomationProperties.GetName(recentSelector));
            await ExecuteBoundCommand(languageButton.Command!);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(UiLanguage.Deutsch, workspace.Language);
            var remainingTabStops = window.GetVisualDescendants().OfType<Control>()
                .Count(control => control.IsTabStop && control.IsEnabled && control.IsVisible);
            for (var index = 0; index < remainingTabStops && !themeSelector.IsFocused; index++)
            {
                window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            }
            Assert.True(themeSelector.IsFocused, "Keyboard traversal from the language action must reach the theme selector.");

            await ExecuteBoundCommand(openRecentButton.Command!);
            Assert.Equal(Path.GetFullPath(workspacePathA), workspace.WorkspacePath);
            Assert.Equal(new[] { Path.GetFullPath(workspacePathA), Path.GetFullPath(workspacePathC), Path.GetFullPath(workspacePathB) },
                workspace.RecentWorkspaces.Select(item => item.Root));
            Assert.Empty(modules.SourceManager.Sources);
            var reopenedSession = Assert.IsAssignableFrom<IWorkspaceSession>(workspace.Presentation.CaptureOwner().Session);
            var reopenedReader = Assert.IsAssignableFrom<IWorkspaceSourceGrantReader>(reopenedSession);
            var reopenedGrant = Assert.Single(await reopenedReader.ReadSourceGrantsAsync(reopenedSession.Id, CancellationToken.None));
            Assert.Equal(revokedGrant.SourceId, reopenedGrant.SourceId);
            Assert.False(reopenedGrant.IsEnabled);
            Assert.Empty(await WorkspaceTestGrantReader.ReadEnabledAsync(reopenedSession, CancellationToken.None));

            themeSelector.Focus(NavigationMethod.Tab, KeyModifiers.None);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(themeSelector.Focusable);
            Assert.True(themeSelector.IsTabStop);
            Assert.True(themeSelector.IsFocused);
            Assert.Equal("System", ((ComboBoxItem)themeSelector.Items[0]!).Content);

            themeSelector.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(DesktopThemeMode.Dark, ((DesktopShellViewModel)window.DataContext!).ThemeMode);
            Assert.Equal(ThemeVariant.Dark, window.RequestedThemeVariant);
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);

            workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            LayoutWindow(window);
            Assert.Equal("Appearance", AutomationProperties.GetName(themeSelector));
            Assert.Equal("Recent this session", AutomationProperties.GetName(recentSelector));
            Assert.Equal("Open selection", AutomationProperties.GetName(openRecentButton));
            Assert.Equal("Dark", ((ComboBoxItem)themeSelector.Items[2]!).Content);
            Assert.Equal(2, themeSelector.SelectedIndex);

            themeSelector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(ThemeVariant.Light, window.RequestedThemeVariant);
            Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
            workspace.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal("Erscheinungsbild", AutomationProperties.GetName(themeSelector));
            Assert.Equal("Zuletzt in dieser Sitzung", AutomationProperties.GetName(recentSelector));
            Assert.Equal("Auswahl öffnen", AutomationProperties.GetName(openRecentButton));
            Assert.Equal(1, themeSelector.SelectedIndex);
            Assert.Equal("Hell", ((ComboBoxItem)themeSelector.Items[1]!).Content);

            themeSelector.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(ThemeVariant.Default, window.RequestedThemeVariant);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            DeactivateWindowOperations(workspace);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private static void AssertControlWithinClient(Control control, Window window)
    {
        var topLeft = control.TranslatePoint(new Point(0, 0), window);
        Assert.True(topLeft.HasValue);
        Assert.True(topLeft.Value.X >= 0);
        Assert.True(topLeft.Value.Y >= 0);
        Assert.True(topLeft.Value.X + control.Bounds.Width <= window.ClientSize.Width);
        Assert.True(topLeft.Value.Y + control.Bounds.Height <= window.ClientSize.Height,
            $"{control.Name} bottom={topLeft.Value.Y + control.Bounds.Height}, clientHeight={window.ClientSize.Height}, bounds={control.Bounds}.");
    }

    private static void AssertControlWithinDialog(Control control, Border dialog)
    {
        var topLeft = control.TranslatePoint(new Point(0, 0), dialog);
        Assert.True(topLeft.HasValue);
        Assert.True(topLeft.Value.X >= 0);
        Assert.True(topLeft.Value.Y >= 0);
        Assert.True(topLeft.Value.X + control.Bounds.Width <= dialog.Bounds.Width,
            $"{control.Name} right={topLeft.Value.X + control.Bounds.Width}, dialogWidth={dialog.Bounds.Width}, bounds={control.Bounds}.");
        Assert.True(topLeft.Value.Y + control.Bounds.Height <= dialog.Bounds.Height,
            $"{control.Name} bottom={topLeft.Value.Y + control.Bounds.Height}, dialogHeight={dialog.Bounds.Height}, bounds={control.Bounds}.");
    }

    private static Control AssertSetupFocusInside(Window window, Border setupOverlay)
    {
        var focused = Assert.Single(window.GetVisualDescendants().OfType<Control>(), control => control.IsFocused);
        Assert.Contains(setupOverlay, focused.GetVisualAncestors());
        AssertControlWithinClient(focused, window);
        return focused;
    }


    private static void PressEnterOnFocusedButton(Window window, Button button)
    {
        Assert.Same(button, window.FocusManager?.GetFocusedElement());
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private static void AssertVisibleKeyboardFocus(Control control)
    {
        Assert.True(control.IsFocused);
        Assert.Contains(":focus", control.Classes);
        Assert.Contains(":focus-visible", control.Classes);
    }

    private static void AssertControlWithinViewport(Control control, ScrollViewer scrollViewer)
    {
        var topLeft = control.TranslatePoint(new Point(0, 0), scrollViewer);
        Assert.True(topLeft.HasValue);
        Assert.True(topLeft.Value.Y >= 0);
        Assert.True(topLeft.Value.Y + control.Bounds.Height <= scrollViewer.Bounds.Height,
            $"{control.Name} bottom={topLeft.Value.Y + control.Bounds.Height}, viewportHeight={scrollViewer.Bounds.Height}, offset={scrollViewer.Offset.Y}, bounds={control.Bounds}.");
    }

    private static void AssertControlWithinContainerBounds(Control control, Control container)
    {
        var topLeft = control.TranslatePoint(new Point(0, 0), container);
        Assert.True(topLeft.HasValue);
        Assert.True(topLeft.Value.X >= 0);
        Assert.True(topLeft.Value.Y >= 0);
        Assert.True(topLeft.Value.X + control.Bounds.Width <= container.Bounds.Width,
            $"{control.Name} right={topLeft.Value.X + control.Bounds.Width}, containerWidth={container.Bounds.Width}, bounds={control.Bounds}.");
        Assert.True(topLeft.Value.Y + control.Bounds.Height <= container.Bounds.Height,
            $"{control.Name} bottom={topLeft.Value.Y + control.Bounds.Height}, containerHeight={container.Bounds.Height}, bounds={control.Bounds}.");
    }

    private static void BringIntoViewport(Control control, Window window, ScrollViewer scrollViewer)
    {
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
        AssertControlWithinViewport(control, scrollViewer);
    }

    private sealed record SyntheticSourceRow(string Root);

    private sealed class TestWorkspaceSnapshotPicker(Func<string?> selection) : IWorkspaceSnapshotSaveFilePicker
    {
        public WorkspaceSnapshotPickerOperation PickFileAsync(string title, CancellationToken cancellationToken) =>
            new(Task.FromResult(selection()));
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;

        var importing = viewModelSources.ImportFolderAsync(source.Path);
        await scanner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        scanner.Release.TrySetResult(new MarkdownScanResult(ScanStatus.Complete,
            [new("note.md", "synthetic")], SourcePath: System.IO.Path.GetFullPath(source.Path)));
        await importing;

        Assert.True(viewModelWorkspace.IsWorkspaceOpen);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);
        Assert.DoesNotContain(source.Path, viewModelSources.Status, StringComparison.Ordinal);
        await viewModelSources.DisposeWatchersAsync();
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
        var explorer = modules.Document;
        var explorerSearch = modules.Search;
        var explorerSources = modules.SourceManager;
        var workspaceViewModel = modules.Workspace;
        var window = new MainWindow(workspaceViewModel, explorerSearch, explorer, explorerSources, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        await ExecuteBoundCommand(FindSourceControl<Button>(window, "ImportButton")!.Command!);
        Assert.Equal(SourceManagerViewModel.SourceOperationError.Expected, explorerSources.OperationError);
        var errorMessage = FindSourceControl<TextBlock>(window, "OperationErrorMessage");
        Assert.True(errorMessage?.IsVisible);
        Assert.Equal(explorerSources.OperationErrorMessage, errorMessage!.Text);

        picker.Failure = null;
        await workspaceViewModel.OpenWorkspaceAsync(workspace.Path);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Null(explorerSources.OperationError);
        Assert.False(explorerSources.HasOperationError);
        Assert.Empty(explorerSources.OperationErrorMessage);
        Assert.False(errorMessage.IsVisible);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorerSources.DisposeWatchersAsync();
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
        var explorer = modules.Document;
        var explorerSearch = modules.Search;
        var explorerSources = modules.SourceManager;
        var workspaceViewModel = modules.Workspace;
        var window = new MainWindow(workspaceViewModel, explorerSearch, explorer, explorerSources, picker);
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

        await ExecuteBoundCommand(FindSourceControl<Button>(window, "ImportButton")!.Command!);

        Assert.Null(workspaceViewModel.OperationError);
        Assert.Empty(workspaceViewModel.Status);
        Assert.Equal(ScanStatus.Complete, explorer.Scan?.Status);
        Assert.Equal(2, picker.CallCount);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorerSources.DisposeWatchersAsync();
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
        await workspaceBStore.IndexCompleteSourceAsync(sourceBId, scanB);
        await File.WriteAllTextAsync(Path.Combine(workspaceB.Path, ".maiksb-workspace-id"), workspaceBId.Value);

        var picker = new ControlledFolderPicker(sourceA.Path);
        var modules = WorkspaceViewModelFixture.Create(openHitScanner: new FailingOpenHitScanner());
        var explorer = modules.Document;
        var explorerSearch = modules.Search;
        var explorerSources = modules.SourceManager;
        var workspaceViewModel = modules.Workspace;
        var window = new MainWindow(workspaceViewModel, explorerSearch, explorer, explorerSources, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var sourcesView = FindSourceControl<ListBox>(window, "SourceListBox");
        await workspaceViewModel.OpenWorkspaceAsync(workspaceA.Path);
        await explorerSources.ImportFolderAsync(sourceA.Path);
        Assert.NotNull(explorer.SelectedDocument);
        Assert.Equal(ScanStatus.Complete, explorer.Scan?.Status);
        var grantA = Assert.Single(explorerSources.Sources);
        explorerSources.SelectedSource = grantA;
        await WaitForDocumentIdleAsync(explorer);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(grantA, sourcesView.SelectedItem);

        explorerSearch.SearchQuery = "workspace A marker phrase";
        await ExecuteSearch(explorer, explorerSearch);
        var hitA = Assert.Single(explorerSearch.Results);
        explorerSearch.SelectedHit = hitA;

        Assert.False(await explorer.OpenSelectedHitAsync(hitA));
        Assert.Equal(DocumentViewModel.DocumentOperationError.Expected, explorer.OperationError);
        var documentStatus = FindDocumentControl<TextBlock>(window, "DocumentStatus")!;
        Assert.Equal(explorer.DocumentStatus, documentStatus.Text);
        workspaceViewModel.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Scan failed. Existing entries are kept.", documentStatus.Text);
        workspaceViewModel.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(explorer.DocumentStatus, documentStatus.Text);
        Assert.NotNull(explorer.SelectedDocument);
        Assert.Equal(ScanStatus.Complete, explorer.Scan?.Status);
        Assert.Single(explorerSearch.Results);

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
        Assert.Equal(Path.GetFullPath(workspaceB.Path), workspaceViewModel.WorkspacePath);
        Assert.Null(explorer.SelectedDocument);
        Assert.Null(explorer.Scan);
        Assert.Null(explorer.LastCompleteScan);
        Assert.Null(explorerSources.SelectedSource);
        Assert.Empty(explorerSearch.Results);
        Assert.Null(explorerSearch.SelectedHit);
        Assert.Equal(sourceBId, Assert.Single(explorerSources.Sources).SourceId);
        Assert.Null(explorer.OperationError);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(sourceBId, Assert.Single(sourcesView.Items.Cast<SourceGrant>()).SourceId);
        Assert.Null(sourcesView.SelectedItem);

        explorerSearch.SearchQuery = "workspace B marker phrase";
        await ExecuteSearch(explorer, explorerSearch);
        var hitB = Assert.Single(explorerSearch.Results);
        Assert.Equal(sourceBId, hitB.SourceId);

        explorer.SelectedDocument = new MarkdownDocument("synthetic-b.md", "workspace B preview");
        explorerSearch.SelectedHit = hitB;
        explorerSources.SelectedSource = Assert.Single(explorerSources.Sources);
        await WaitForDocumentIdleAsync(explorer);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var sourceStatusObserverFailed = false;
        PropertyChangedEventHandler sourceStatusObserver = (_, args) =>
        {
            if (args.PropertyName != nameof(explorerSources.Status) || sourceStatusObserverFailed) return;
            sourceStatusObserverFailed = true;
            throw new InvalidOperationException("Synthetic source status observer failure.");
        };
        explorerSources.PropertyChanged += sourceStatusObserver;
        await Assert.ThrowsAsync<InvalidOperationException>(() => workspaceViewModel.OpenWorkspaceAsync(workspaceB.Path));
        explorerSources.PropertyChanged -= sourceStatusObserver;

        Assert.True(sourceStatusObserverFailed);
        Assert.Null(explorer.SelectedDocument);
        Assert.Null(explorer.Scan);
        Assert.Null(explorer.LastCompleteScan);
        Assert.Empty(explorerSearch.Results);
        Assert.Null(explorerSearch.SelectedHit);
        Assert.Null(explorerSources.SelectedSource);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(sourceBId, Assert.Single(sourcesView.Items.Cast<SourceGrant>()).SourceId);
        Assert.Null(sourcesView.SelectedItem);

        explorerSearch.SearchQuery = "workspace B marker phrase";
        await ExecuteSearch(explorer, explorerSearch);
        Assert.Equal(sourceBId, Assert.Single(explorerSearch.Results).SourceId);

        picker.Folder = workspaceB.Path;
        picker.WaitForCancellation = true;
        var cancelledPickerOpen = ExecuteBoundCommand(FindOpenWorkspaceButton(window).Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        ExecuteBoundCommandDetached(FindSourceControl<Button>(window, "CancelImportButton")!.Command!);
        await cancelledPickerOpen.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(Path.GetFullPath(workspaceB.Path), workspaceViewModel.WorkspacePath);
        Assert.Equal(sourceBId, Assert.Single(explorerSources.Sources).SourceId);
        Assert.Equal(sourceBId, Assert.Single(explorerSearch.Results).SourceId);

        picker.WaitForCancellation = false;
        await ExecuteBoundCommand(FindOpenWorkspaceButton(window).Command!);
        Assert.Equal(Path.GetFullPath(workspaceB.Path), workspaceViewModel.WorkspacePath);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(sourceBId, Assert.Single(sourcesView.Items.Cast<SourceGrant>()).SourceId);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorerSources.DisposeWatchersAsync();
    }

    /// <summary>Checks the production provider graph, constructor boundaries, and bindings on its loaded XAML instance.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CompositionRootResolvesWindowAndViewModelWithExpectedLifetimes()
    {
        SetupHeadless();

        var viewModelConstructors = typeof(WorkspaceViewModel).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var viewModelConstructor = Assert.Single(viewModelConstructors);
        Assert.Equal(new[] { typeof(OpenWorkspace), typeof(CreateWorkspaceSnapshot), typeof(RestoreWorkspaceSnapshot),
            typeof(IWorkspaceSnapshotRestorer), typeof(WorkspacePresentationContext),
            typeof(WorkspaceOperationLifecycle), typeof(IUiDispatcher), typeof(Action<WorkspaceOpenPresentation>) },
            viewModelConstructor.GetParameters().Select(parameter => parameter.ParameterType));
        var windowConstructor = Assert.Single(typeof(MainWindow).GetConstructors());
        Assert.Equal(new[] { typeof(WorkspaceViewModel), typeof(SearchViewModel), typeof(DocumentViewModel),
            typeof(SourceManagerViewModel), typeof(LocalModelProviderViewModel) },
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
        var shell = Assert.IsType<DesktopShellViewModel>(window.ViewModel);
        var viewModel = shell.Document;
        var viewModelSearch = shell.Search;
        var bookmarkViewModel = Assert.IsType<BookmarkViewModel>(shell.Bookmarks);
        var workspaceViewModel = Assert.IsType<WorkspaceViewModel>(window.FindControl<WorkspaceView>("WorkspaceSelectionView")!.ViewModel);
        Assert.Same(shell, window.DataContext);
        Assert.Same(bookmarkViewModel, viewModel.Bookmarks);
        var bookmarkView = window.FindControl<DocumentView>("DocumentView")!.FindControl<BookmarkView>("BookmarkView")!;
        Assert.Same(bookmarkViewModel, bookmarkView.ViewModel);
        Assert.Same(bookmarkViewModel, bookmarkView.DataContext);
        Assert.Same(services.GetRequiredService<BookmarkOperations>(), services.GetRequiredService<BookmarkOperations>());
        Assert.Same(services.GetRequiredService<OpenBookmark>(), services.GetRequiredService<OpenBookmark>());
        var secondWindow = services.GetRequiredService<MainWindow>();
        Assert.NotSame(window, secondWindow);
        Assert.NotSame(workspaceViewModel, secondWindow.FindControl<WorkspaceView>("WorkspaceSelectionView")!.ViewModel);

        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var closeRequests = 0;
        var closeInProgress = 0;
        var insideNativeClosing = false;
        var finalPhases = 0;
        window.CloseRequested += () =>
        {
            closeRequests++;
            if (Interlocked.CompareExchange(ref closeInProgress, 1, 0) != 0) return;
            App.QueueFinalShutdown(() =>
            {
                Assert.False(insideNativeClosing);
                finalPhases++;
                window.ApproveClose();
                window.Close();
            });
        };
        Assert.Equal("Maik’s B-Studio", window.Title);
        Assert.Same(viewModelSearch.SearchCommand, FindSearchButton(window).Command);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", FindDocumentControl<TextBlock>(window, "EmptyStateTitle")!.Text);
        insideNativeClosing = true;
        window.Close();
        insideNativeClosing = false;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(1, closeRequests);
        Assert.True(window.IsVisible);
        Assert.Equal(0, finalPhases);
        insideNativeClosing = true;
        window.Close();
        insideNativeClosing = false;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(2, closeRequests);
        Assert.True(window.IsVisible);
        Assert.Equal(0, finalPhases);
        var status = window.FindControl<TextBlock>("ShutdownStatus")!;
        window.SetShutdownStatus(shell.Workspace.Copy.ShutdownWaiting);
        Assert.True(status.IsVisible);
        Assert.Equal("Die Bereinigung läuft noch. Die Anwendung bleibt geöffnet; bitte später erneut schließen.", status.Text);
        window.SetShutdownStatus(MaiksB.Studio.Localization.WorkspaceCopy.For(UiLanguage.English).ShutdownFailed);
        Assert.True(status.IsVisible);
        Assert.Equal("Cleanup could not be safely confirmed. The application remains open.", status.Text);
        window.SetShutdownStatus(null);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        Assert.False(window.IsVisible);
        Assert.Equal(1, finalPhases);
        await window.ViewModel.Sources.DisposeWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ThrowingShutdownStatusObserverCannotBypassCancelledWindowClose()
    {
        SetupHeadless();

        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var status = window.FindControl<TextBlock>("ShutdownStatus")!;
        window.SetShutdownStatus("synthetic previous timeout");
        EventHandler<AvaloniaPropertyChangedEventArgs> observer = (_, args) =>
        {
            if (args.Property == TextBlock.TextProperty && status.Text is null)
                throw new InvalidOperationException("synthetic status observer failure");
        };
        Action clearStatus = () => window.SetShutdownStatus(null);
        Action throwingCloseObserver = () => throw new InvalidOperationException("synthetic close observer failure");
        status.PropertyChanged += observer;
        window.CloseRequested += clearStatus;

        try
        {
            var error = Record.Exception(window.Close);
            Assert.Null(error);
            Assert.True(window.IsVisible);

            window.CloseRequested -= clearStatus;
            window.CloseRequested += throwingCloseObserver;
            var observerError = Record.Exception(window.Close);
            Assert.Null(observerError);
            Assert.True(window.IsVisible);
        }
        finally
        {
            window.CloseRequested -= clearStatus;
            window.CloseRequested -= throwingCloseObserver;
            status.PropertyChanged -= observer;
            window.ApproveClose();
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            await window.ViewModel!.Sources.DisposeWatchersAsync();
        }
    }

    /// <summary>The responsive shell header keeps its title and existing actions inside the client at minimum size.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ShellHeaderKeepsEveryProductionActionReachableAtMinimumWindowSize()
    {
        SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        window.Width = 560;
        window.Height = 400;
        var shell = window.ViewModel!;
        var workspace = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        var openWorkspace = workspace.FindControl<Button>("OpenWorkspaceButton")!;
        var backupRestore = workspace.FindControl<Button>("WorkspaceBackupRestoreToggle")!;
        var provider = window.FindControl<Button>("LocalProviderToggle")!;
        var notes = window.FindControl<Button>("NotesToggle")!;
        var language = window.FindControl<Button>("LanguageButton")!;
        var setupEntry = window.FindControl<Button>("SetupEntryButton")!;
        var search = window.FindControl<SearchView>("SearchInputView")!;
        var sourceManager = window.FindControl<SourceManagerView>("SourceManagerView")!;
        var document = window.FindControl<DocumentView>("DocumentView")!;
        var header = window.FindControl<WrapPanel>("ShellHeader")!;
        var title = window.FindControl<TextBlock>("AppTitle")!;

        void AssertProductionShellLayout()
        {
            Assert.Equal(560, window.ClientSize.Width);
            Assert.Equal(400, window.ClientSize.Height);
            Assert.True(shell.HasLocalProviders);
            Assert.True(shell.HasNotes);
            Assert.True(header.IsVisible);
            Assert.False(title.IsVisible);
            Assert.Equal(shell.Workspace.Copy.AppTitle, window.Title);
            Assert.True(workspace.IsVisible);
            Assert.True(openWorkspace.IsVisible);
            Assert.True(backupRestore.IsVisible);
            Assert.True(backupRestore.IsTabStop);
            Assert.Equal(shell.Workspace.WorkspaceBackupRestoreLabel, AutomationProperties.GetName(backupRestore));
            Assert.True(provider.IsVisible);
            Assert.True(notes.IsVisible);
            Assert.True(language.IsVisible);
            Assert.True(search.IsVisible);
            Assert.True(sourceManager.IsVisible);
            Assert.True(document.IsVisible);
            Assert.True(window.FindControl<ComboBox>("ThemeModeSelector")!.IsVisible);
            Assert.True(setupEntry.IsVisible);
            Assert.True(provider.IsEnabled);
            Assert.True(notes.IsEnabled);
            Assert.True(provider.IsTabStop);
            Assert.True(notes.IsTabStop);
            Assert.True(language.IsTabStop);
            Assert.Equal(shell.Workspace.Copy.AppTitle, title.Text);
            Assert.Equal(TextWrapping.Wrap, title.TextWrapping);
            AssertControlWithinClient(header, window);
            AssertControlWithinContainerBounds(workspace, header);
            AssertControlWithinContainerBounds(openWorkspace, header);
            AssertControlWithinContainerBounds(provider, header);
            AssertControlWithinContainerBounds(notes, header);
            AssertControlWithinContainerBounds(language, header);
            AssertControlWithinClient(workspace, window);
            AssertControlWithinClient(openWorkspace, window);
            AssertControlWithinClient(backupRestore, window);
            AssertControlWithinClient(provider, window);
            AssertControlWithinClient(notes, window);
            AssertControlWithinClient(language, window);
            AssertControlWithinClient(search, window);
            AssertControlWithinClient(sourceManager, window);
            AssertControlWithinClient(document, window);
            AssertControlWithinClient(window.FindControl<ComboBox>("ThemeModeSelector")!, window);
            AssertControlWithinClient(setupEntry, window);
            Assert.Equal(LocalModelProviderPresentationState.NotChecked, shell.LocalProviders!.State);
            Assert.Null(shell.LocalProviders.SelectedProviderId);
            Assert.Equal(shell.LocalProviders.Copy.ChooseProvider, AutomationProperties.GetName(provider));
            Assert.Equal(shell.Notes!.Copy.Heading, AutomationProperties.GetName(notes));
            Assert.Equal(shell.Workspace.Copy.LanguageButton, ((TextBlock)language.Content!).Text);
            Assert.Equal(shell.Workspace.Copy.LanguageButton, AutomationProperties.GetName(language));
        }

        try
        {
            window.Show();
            LayoutWindow(window);
            Assert.True(window.FindControl<ScrollViewer>("WelcomePane")!.IsEffectivelyVisible);
            window.FindControl<CheckBox>("PreviewMode")!.IsChecked = true;
            LayoutWindow(window);
            AssertProductionShellLayout();

            Assert.True(openWorkspace.Focus(NavigationMethod.Tab, KeyModifiers.None));
            AssertVisibleKeyboardFocus(openWorkspace);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(backupRestore);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(provider);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(notes);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(language);
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(notes);
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(provider);
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(backupRestore);
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            AssertVisibleKeyboardFocus(openWorkspace);

            await ExecuteBoundCommand(notes.Command!);
            LayoutWindow(window);
            Assert.True(shell.IsNotesPanelOpen);

            await ExecuteBoundCommand(language.Command!);
            LayoutWindow(window);
            Assert.Equal(UiLanguage.English, shell.Workspace.Language);
            Assert.Equal("Choose a local provider", AutomationProperties.GetName(provider));
            Assert.Equal("Notes", AutomationProperties.GetName(notes));
            Assert.Equal("Deutsch", ((TextBlock)language.Content!).Text);
            Assert.Equal("Deutsch", AutomationProperties.GetName(language));
            AssertProductionShellLayout();

            await ExecuteBoundCommand(language.Command!);
            LayoutWindow(window);
            Assert.Equal(UiLanguage.Deutsch, shell.Workspace.Language);
            Assert.Equal("English", ((TextBlock)language.Content!).Text);
            AssertProductionShellLayout();
        }
        finally
        {
            window.ApproveClose();
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }

    /// <summary>Checks automatic activation, deactivation, and state refresh through real headless windows.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task WindowLoadsAndShowsEmptyWorkspace()
    {
        SetupHeadless();

        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var viewModel = shell.Document;
        var viewModelSearch = shell.Search;
        var viewModelSources = shell.Sources;
        var viewModelWorkspace = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!.ViewModel!;
        var markdownPresenter = FindDocumentControl<MarkdownDocumentPresenter>(window, "MarkdownPreview");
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
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", FindDocumentControl<TextBlock>(window, "EmptyStateTitle")?.Text);
        Assert.Equal("Arbeitsbereich öffnen", Assert.IsType<TextBlock>(FindOpenWorkspaceButton(window).Content).Text);

        var searchView = window.FindControl<SearchView>("SearchInputView");
        Assert.NotNull(searchView);
        Assert.Same(viewModelSearch, searchView.DataContext);
        var searchBox = searchView.FindControl<TextBox>("SearchBox");
        Assert.NotNull(searchBox);
        searchBox.Text = "typed from modular view";
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("typed from modular view", viewModelSearch.SearchQuery);
        Assert.Same(viewModelSearch.SearchCommand, FindSearchButton(window).Command);
        FindDocumentControl<TabControl>(window, "WorkspaceTabs")!.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var embeddedSearchResults = FindDocumentControl<SearchResultsView>(window, "EmbeddedSearchResultsView");
        Assert.NotNull(embeddedSearchResults);
        Assert.Same(viewModelSearch, embeddedSearchResults.DataContext);

        window.FindControl<Button>("LanguageButton")!.Command!.Execute(null);
        Assert.Equal("No workspace is open yet", FindDocumentControl<TextBlock>(window, "EmptyStateTitle")?.Text);
        Assert.Equal("Open workspace", Assert.IsType<TextBlock>(FindOpenWorkspaceButton(window).Content).Text);
        Assert.Equal("Search", FindSearchButton(window).Content is TextBlock searchLabel ? searchLabel.Text : null);
        Assert.Equal("Select Markdown folder", FindSourceControl<Button>(window, "ImportButton")?.Content is TextBlock pickerLabel ? pickerLabel.Text : null);
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(source);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "synthetic");
            await viewModelSources.ImportFolderAsync(source);
            Assert.Equal("Scan complete: 1 Markdown files.", FindDocumentControl<TextBlock>(window, "ScanSummary")?.Text);
            Assert.NotNull(viewModel.SelectedDocument);
            Assert.IsType<StackPanel>(markdownPresenter.Content);
        }
        finally { Directory.Delete(source, recursive: true); }
        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(1, activationCount);
        Assert.Equal(1, deactivationCount);
        var copyAtDeactivation = viewModel.Copy;
        viewModelWorkspace.Language = UiLanguage.Deutsch;
        Assert.NotSame(copyAtDeactivation, viewModel.Copy);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", viewModel.Copy.EmptyTitle);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        secondWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.Equal(2, activationCount);
        Assert.Equal(1, deactivationCount);
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", FindDocumentControl<TextBlock>(secondWindow, "EmptyStateTitle")?.Text);

        secondWindow.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(2, deactivationCount);

        using var workspace = new TemporaryDirectory();
        using var sourceRoot = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(sourceRoot.Path, "note.md"), "source manager binding");
        var sourceModules = WorkspaceViewModelFixture.Create();
        var sourceWindow = new MainWindow(sourceModules.Workspace, sourceModules.Search, sourceModules.Document, sourceModules.SourceManager,
            new SequenceFolderPicker(sourceRoot.Path));
        sourceWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await sourceModules.Workspace.OpenWorkspaceAsync(workspace.Path);

        var sourceView = sourceWindow.FindControl<SourceManagerView>("SourceManagerView")!;
        Assert.Same(sourceModules.SourceManager, sourceView.ViewModel);
        var import = FindSourceControl<Button>(sourceWindow, "ImportButton");
        var reindex = FindSourceControl<Button>(sourceWindow, "ReindexButton");
        var revoke = FindSourceControl<Button>(sourceWindow, "RevokeButton");
        Assert.Same(sourceModules.SourceManager.ImportSourceCommand, import.Command);
        Assert.Same(sourceModules.SourceManager.ReindexCommand, reindex.Command);
        Assert.Same(sourceModules.SourceManager.RevokeCommand, revoke.Command);
        Assert.False(CanExecute(reindex.Command!));
        Assert.False(CanExecute(revoke.Command!));

        await ExecuteBoundCommand(import.Command!);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var grant = Assert.Single(sourceModules.SourceManager.Sources);
        var list = FindSourceControl<ListBox>(sourceWindow, "SourceListBox");
        sourceModules.SourceManager.SelectedSource = grant;
        await WaitForDocumentIdleAsync(sourceModules.Document);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(grant, list.SelectedItem);
        Assert.True(CanExecute(reindex.Command!));
        Assert.True(CanExecute(revoke.Command!));
        Assert.Equal("Markdown-Ordner auswählen", Assert.IsType<TextBlock>(import.Content).Text);

        ExecuteBoundCommandDetached(sourceWindow.FindControl<Button>("LanguageButton")!.Command!);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Select Markdown folder", Assert.IsType<TextBlock>(import.Content).Text);
        Assert.Equal("Granted sources", FindSourceControl<TextBlock>(sourceWindow, "SourcesHeading").Text);
        ExecuteBoundCommandDetached(sourceWindow.FindControl<Button>("LanguageButton")!.Command!);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        sourceWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await sourceModules.SourceManager.DisposeWatchersAsync();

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
        var pickerViewModel = pickerViewModelModules.Document;
        var pickerViewModelSearch = pickerViewModelModules.Search;
        var pickerViewModelSources = pickerViewModelModules.SourceManager;
        var pickerViewModelWorkspace = pickerViewModelModules.Workspace;
        pickerWindow = new MainWindow(pickerViewModelWorkspace, pickerViewModelSearch, pickerViewModel, pickerViewModelSources, picker);
        pickerWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        cancelCommand = FindSourceControl<Button>(pickerWindow, "CancelImportButton")!.Command;
        await ExecuteBoundCommand(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);

        picker.WaitForCancellation = true;
        var activeImport = ExecuteBoundCommand(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!);
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.False(CanExecute(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!));
        Assert.True(CanExecute(FindSourceControl<Button>(pickerWindow, "CancelImportButton")!.Command!));
        await ExecuteBoundCommand(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!);
        Assert.Equal(2, picker.CallCount);
        ExecuteBoundCommandDetached(FindSourceControl<Button>(pickerWindow, "CancelImportButton")!.Command!);
        await activeImport;
        await WaitForCanExecute(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!, true);
        Assert.Equal(ScanStatus.Cancelled, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        Assert.Equal("Scan abgebrochen. Bestehende Einträge bleiben erhalten.", pickerViewModel.ScanSummary);
        pickerViewModelModules.Workspace.Language = UiLanguage.English;
        Assert.Equal("Scan cancelled. Existing entries are kept.", pickerViewModel.ScanSummary);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.True(CanExecute(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!));
        Assert.False(pickerViewModel.Operations.IsBusy);
        picker.WaitForCancellation = false;
        cancelNextScannedEntry = true;
        await ExecuteBoundCommand(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!);
        Assert.Null(cancelCallbackError);
        Assert.Equal(ScanStatus.Cancelled, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        picker.Failure = new InvalidOperationException("synthetic picker failure");
        await ExecuteBoundCommand(FindSourceControl<Button>(pickerWindow, "ImportButton")!.Command!);
        Assert.Equal(ScanStatus.Failed, pickerViewModel.Scan?.Status);
        Assert.Equal(ScanStatus.Complete, pickerViewModel.LastCompleteScan?.Status);
        pickerWindow.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var closePicker = new ControlledFolderPicker(null) { WaitForCancellation = true };
        var closeViewModelModules = WorkspaceViewModelFixture.Create();
        var closeViewModel = closeViewModelModules.Document;
        var closeViewModelSearch = closeViewModelModules.Search;
        var closeViewModelSources = closeViewModelModules.SourceManager;
        var closeViewModelWorkspace = closeViewModelModules.Workspace;
        var closeWindow = new MainWindow(closeViewModelWorkspace, closeViewModelSearch, closeViewModel, closeViewModelSources, closePicker);
        closeWindow.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var closingImport = ExecuteBoundCommand(FindSourceControl<Button>(closeWindow, "ImportButton")!.Command!);
        await closePicker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        closeWindow.Close();
        await closingImport;
        Assert.Null(closeViewModel.Scan);

        using var workspaceFolder = new TemporaryDirectory();
        using var sourceFolder = new TemporaryDirectory();
        var notePath = Path.Combine(sourceFolder.Path, "same-name.md");
        await File.WriteAllTextAsync(notePath, "offline crimson notebook");
        var explorerViewModelModules = WorkspaceViewModelFixture.Create();
        var explorerViewModel = explorerViewModelModules.Document;
        var explorerViewModelSearch = explorerViewModelModules.Search;
        var explorerViewModelSources = explorerViewModelModules.SourceManager;
        var explorerViewModelWorkspace = explorerViewModelModules.Workspace;
        var explorerWindow = new MainWindow(explorerViewModelWorkspace, explorerViewModelSearch, explorerViewModel, explorerViewModelSources, new SequenceFolderPicker(workspaceFolder.Path, sourceFolder.Path));
        explorerWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var sourceList = FindSourceControl<ListBox>(explorerWindow, "SourceListBox");
        Assert.Same(explorerViewModelWorkspace.OpenWorkspaceCommand, FindOpenWorkspaceButton(explorerWindow).Command);
        Assert.NotNull(FindOpenWorkspaceButton(explorerWindow));
        Assert.NotNull(FindSearchButton(explorerWindow));
        Assert.NotNull(FindSourceControl<Button>(explorerWindow, "RevokeButton"));
        await ExecuteBoundCommand(FindOpenWorkspaceButton(explorerWindow).Command!);
        Assert.True(explorerViewModelWorkspace.IsWorkspaceOpen);
        Assert.Equal(Path.GetFullPath(workspaceFolder.Path), explorerViewModelWorkspace.WorkspacePath);
        Assert.Equal(Path.GetFileName(Path.GetFullPath(workspaceFolder.Path)), explorerViewModelWorkspace.WorkspaceHeader);
        await ExecuteBoundCommand(FindSourceControl<Button>(explorerWindow, "ImportButton")!.Command!);
        var importedGrant = Assert.Single(explorerViewModelSources.Sources);
        Assert.Equal(importedGrant.SourceId, Assert.Single(sourceList.Items.Cast<SourceGrant>()).SourceId);
        explorerViewModelSearch.SearchQuery = "crimson notebook";
        await ExecuteBoundCommand(FindSearchButton(explorerWindow).Command!);
        var firstHit = Assert.Single(explorerViewModelSearch.Results);
        explorerViewModelSearch.SelectedHit = firstHit;
        await WaitForCanExecute(FindDocumentControl<Button>(explorerWindow, "OpenResultButton")!.Command!, true);
        await ExecuteBoundCommand(FindDocumentControl<Button>(explorerWindow, "OpenResultButton")!.Command!, firstHit);
        Assert.NotNull(explorerViewModel.SelectedDocument);
        var explorerMarkdownPresenter = FindDocumentControl<MarkdownDocumentPresenter>(explorerWindow, "MarkdownPreview")!;
        var renderedPreview = Assert.IsType<StackPanel>(explorerMarkdownPresenter.Content);
        var renderedParagraph = Assert.Single(renderedPreview.Children.OfType<TextBlock>());
        Assert.Contains("offline crimson notebook", string.Concat(renderedParagraph.Inlines!.OfType<Run>().Select(run => run.Text)));
        await File.WriteAllTextAsync(notePath, "offline amber notebook");
        await ExecuteBoundCommand(FindDocumentControl<Button>(explorerWindow, "OpenResultButton")!.Command!, firstHit);
        Assert.Equal(explorerViewModel.Copy.IndexRefreshed, explorerViewModel.DocumentStatus);
        var documentStatusText = FindDocumentControl<TextBlock>(explorerWindow, "DocumentStatus")!;
        var searchStatusText = explorerWindow.FindControl<SearchView>("SearchInputView")!.FindControl<TextBlock>("SearchStatus")!;
        Assert.Equal(explorerViewModel.DocumentStatus, documentStatusText.Text);
        Assert.Equal(explorerViewModelSearch.Status, searchStatusText.Text);
        explorerViewModelWorkspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Document changed; the index was refreshed.", explorerViewModel.DocumentStatus);
        Assert.Equal(explorerViewModel.DocumentStatus, documentStatusText.Text);
        explorerViewModelWorkspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(explorerViewModel.Copy.IndexRefreshed, explorerViewModel.DocumentStatus);
        Assert.Equal(explorerViewModel.DocumentStatus, documentStatusText.Text);

        var reactivatedSearchView = explorerWindow.FindControl<SearchView>("SearchInputView")!;
        var documentView = explorerWindow.FindControl<DocumentView>("DocumentView")!;
        var searchParent = Assert.IsAssignableFrom<Panel>(reactivatedSearchView.Parent);
        var documentParent = Assert.IsAssignableFrom<Panel>(documentView.Parent);
        var searchIndex = searchParent.Children.IndexOf(reactivatedSearchView);
        var documentIndex = documentParent.Children.IndexOf(documentView);
        var searchDeactivated = 0;
        var documentDeactivated = 0;
        var searchActivated = 0;
        var documentActivated = 0;
        var operationAdmissions = 0;
        using var searchActivation = explorerViewModelSearch.Activator.Activated.Subscribe(_ => searchActivated++);
        using var searchDeactivation = explorerViewModelSearch.Activator.Deactivated.Subscribe(_ => searchDeactivated++);
        using var documentActivation = explorerViewModel.Activator.Activated.Subscribe(_ => documentActivated++);
        using var documentDeactivation = explorerViewModel.Activator.Deactivated.Subscribe(_ => documentDeactivated++);
        using var operationObservation = explorerViewModel.Operations.WhenAnyValue(owner => owner.IsBusy)
            .Subscribe(isBusy => { if (isBusy) operationAdmissions++; });

        searchParent.Children.Remove(reactivatedSearchView);
        documentParent.Children.Remove(documentView);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.True(searchDeactivated > 0);
        Assert.True(documentDeactivated > 0);
        explorerViewModelWorkspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        searchParent.Children.Insert(searchIndex, reactivatedSearchView);
        documentParent.Children.Insert(documentIndex, documentView);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        Assert.True(searchActivated > 0);
        Assert.True(documentActivated > 0);
        Assert.Equal("Search results: 1", searchStatusText.Text);
        Assert.Equal("Document changed; the index was refreshed.", documentStatusText.Text);
        Assert.Equal(0, operationAdmissions);
        explorerViewModelWorkspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Suchergebnisse: 1", searchStatusText.Text);
        Assert.Equal(explorerViewModel.Copy.IndexRefreshed, documentStatusText.Text);
        explorerViewModelSearch.SearchQuery = "amber notebook";
        await ExecuteBoundCommand(FindSearchButton(explorerWindow).Command!);
        Assert.Single(explorerViewModelSearch.Results);
        explorerViewModelSources.SelectedSource = Assert.Single(explorerViewModelSources.Sources);
        await WaitForDocumentIdleAsync(explorerViewModel);
        await WaitForCanExecute(FindSourceControl<Button>(explorerWindow, "ReindexButton")!.Command!, true);
        await ExecuteBoundCommand(FindSourceControl<Button>(explorerWindow, "ReindexButton")!.Command!);
        await WaitForCanExecute(FindSourceControl<Button>(explorerWindow, "RevokeButton")!.Command!, true);
        await ExecuteBoundCommand(FindSourceControl<Button>(explorerWindow, "RevokeButton")!.Command!);
        Assert.Empty(explorerViewModelSources.Sources);
        Assert.Empty(sourceList.Items);
        Assert.Empty(explorerViewModelSearch.Results);
        Assert.Null(explorerViewModel.SelectedDocument);
        Assert.Null(explorerMarkdownPresenter.Content);
        explorerWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorerViewModelSources.DisposeWatchersAsync();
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
        await File.WriteAllTextAsync(Path.Combine(source.Path, "origin.md"), "[private](private.md)");
        await File.WriteAllTextAsync(Path.Combine(liveSource.Path, "live.md"), "delayed phrase allowed");
        var revocationScanner = new RevocationBarrierScanner();
        var delayedOpenScanner = new DelayedOpenHitScanner(new MarkdownSourceScanner());
        var resourcesFactory = new DrainBarrierWorkspaceResourcesFactory(new WorkspaceResourcesFactory(revocationScanner));
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(scanner: revocationScanner, resourcesFactory: resourcesFactory,
            openHitScanner: delayedOpenScanner, sessionFactory: sessionFactory);
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var wrongThreadMutation = false;
        viewModel.PropertyChanged += (_, _) => wrongThreadMutation |= !Dispatcher.UIThread.CheckAccess();
        viewModelSearch.Results.CollectionChanged += (_, _) => wrongThreadMutation |= !Dispatcher.UIThread.CheckAccess();

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        viewModelSearch.SearchQuery = "private phrase";
        await ExecuteSearch(viewModel, viewModelSearch);
        var revokedHit = Assert.Single(viewModelSearch.Results);
        viewModelSearch.SelectedHit = revokedHit;
        Assert.True(await viewModel.OpenSelectedHitAsync(viewModelSearch.SelectedHit!));
        Assert.Equal("private.md", viewModel.SelectedDocument?.RelativePath);
        Assert.Single(viewModel.Backlinks);
        viewModelSources.SelectedSource = Assert.Single(viewModelSources.Sources);
        await WaitForDocumentIdleAsync(viewModel);

        var throwOnBacklinks = false;
        var backlinkObserverFailures = 0;
        var backlinkObserverStacks = new List<string>();
        PropertyChangedEventHandler throwOnBacklinkPublication = (_, args) =>
        {
            if (throwOnBacklinks && args.PropertyName == nameof(viewModel.Backlinks))
            {
                backlinkObserverFailures++;
                backlinkObserverStacks.Add(new System.Diagnostics.StackTrace(skipFrames: 1, fNeedFileInfo: true).ToString());
                throw new InvalidOperationException("Synthetic Backlinks observer failure.");
            }
        };
        viewModel.PropertyChanged += throwOnBacklinkPublication;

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
        var oldSearch = ExecuteSearch(viewModel, viewModelSearch);
        var oldOpen = viewModel.OpenSelectedHitAsync(viewModelSearch.SelectedHit!);
        await Task.WhenAll(oldSearchEntered.Task, delayedOpenScanner.ScanEntered.Task).WaitAsync(TimeSpan.FromSeconds(3));
        revocationScanner.BlockNextScan();
        var inFlightReindex = viewModelSources.ReindexAsync();
        await revocationScanner.ScanStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        throwOnBacklinks = true;
        var revoke = viewModelSources.RevokeSelectedSourceAsync();
        await resourcesFactory.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Assert.Empty(viewModelSearch.Results);
            Assert.Null(viewModelSearch.SelectedHit);
            Assert.Null(viewModel.SelectedDocument);
            Assert.Empty(viewModel.Backlinks);
            Assert.False(viewModel.HasBacklinks);
            Assert.Null(viewModel.Scan);
            Assert.Null(viewModel.LastCompleteScan);
            Assert.False(viewModel.Bookmarks!.CanSave);
            Assert.Empty(viewModel.Browser!.Candidates);
            Assert.Empty(viewModel.Browser.TreeRoots);
            Assert.Null(FindDocumentControl<MarkdownDocumentPresenter>(window, "MarkdownPreview")!.Content);
            Assert.Empty(viewModelSources.Sources);
        });
        Assert.True(backlinkObserverFailures == 1,
            $"Expected one backlink publication; observed {backlinkObserverFailures}.\n{string.Join("\n---\n", backlinkObserverStacks)}");
        throwOnBacklinks = false;
        viewModel.PropertyChanged -= throwOnBacklinkPublication;
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var indexPath = Path.Combine(workspace.Path, workspaceId.Value, "index.sqlite");
        Assert.Equal(2, await CountSourceIndexRowsAsync(indexPath, revokedHit.SourceId));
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
        Assert.Empty(viewModelSearch.Results);
        Assert.Null(viewModel.SelectedDocument);
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, revokedHit.SourceId));
        viewModelSearch.SearchQuery = "private phrase";
        await ExecuteSearch(viewModel, viewModelSearch);
        Assert.Empty(viewModelSearch.Results);
        sessionFactory.SearchIndex = null;

        await viewModelSources.ImportFolderAsync(liveSource.Path);
        viewModelSearch.SearchQuery = "delayed phrase";
        await ExecuteSearch(viewModel, viewModelSearch);
        var delayedHit = Assert.Single(viewModelSearch.Results);
        var searchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSearch = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, _) =>
        {
            searchEntered.TrySetResult();
            return await releaseSearch.Task;
        });
        var staleWorkspaceSearch = ExecuteSearch(viewModel, viewModelSearch);
        await searchEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(nextWorkspace.Path);
        releaseSearch.TrySetResult(new[] { delayedHit });
        await staleWorkspaceSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(nextWorkspace.Path, viewModelWorkspace.WorkspacePath);
        Assert.Empty(viewModelSearch.Results);
        Assert.False(wrongThreadMutation);

        window.Close();
        await viewModelSources.DisposeWatchersAsync();
    }

    /// <summary>A source-status observer cannot leave revoked content visible before the captured owner drains.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ThrowingSourceStatusObserverCannotRetainRevokedDocumentOrSearchResults()
    {
        SetupHeadless();
        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "revoked.md"), "revocation status observer phrase");

        var resourcesFactory = new DrainBarrierWorkspaceResourcesFactory(
            new WorkspaceResourcesFactory(new MarkdownSourceScanner()));
        var modules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory);
        var explorer = modules.Document;
        var explorerSearch = modules.Search;
        var sourceManager = modules.SourceManager;
        var window = new MainWindow(modules.Workspace, modules.Search, explorer, sourceManager);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var sourceList = FindSourceControl<ListBox>(window, "SourceListBox");

        await modules.Workspace.OpenWorkspaceAsync(workspace.Path);
        await sourceManager.ImportFolderAsync(source.Path);
        explorerSearch.SearchQuery = "revocation status observer phrase";
        await ExecuteSearch(explorer, explorerSearch);
        var hit = Assert.Single(explorerSearch.Results);
        explorerSearch.SelectedHit = hit;
        Assert.True(await explorer.OpenSelectedHitAsync(hit));
        var grant = Assert.Single(sourceManager.Sources);
        sourceManager.SelectedSource = grant;
        await WaitForDocumentIdleAsync(explorer);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.NotNull(explorer.SelectedDocument);
        Assert.Single(sourceList.Items);
        Assert.Same(grant, sourceList.SelectedItem);

        var observerFailed = false;
        PropertyChangedEventHandler observer = (_, args) =>
        {
            if (args.PropertyName != nameof(sourceManager.Status) || observerFailed) return;
            observerFailed = true;
            throw new InvalidOperationException("Synthetic source status observer failure.");
        };
        sourceManager.PropertyChanged += observer;
        var revoke = sourceManager.RevokeSelectedSourceAsync();
        await resourcesFactory.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(observerFailed);
        Assert.Empty(sourceManager.Sources);
        Assert.Empty(sourceList.Items);
        Assert.Empty(explorerSearch.Results);
        Assert.Null(explorerSearch.SelectedHit);
        Assert.Null(explorer.SelectedDocument);
        Assert.Null(explorer.Scan);
        Assert.Null(explorer.LastCompleteScan);

        resourcesFactory.ReleaseDrain.TrySetResult();
        await revoke.WaitAsync(TimeSpan.FromSeconds(3));
        sourceManager.PropertyChanged -= observer;
        Assert.Empty(explorerSearch.Results);
        Assert.Null(explorer.SelectedDocument);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await sourceManager.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var tabs = FindDocumentControl<TabControl>(window, "WorkspaceTabs")!;
        var status = window.FindControl<SearchView>("SearchInputView")!.FindControl<TextBlock>("SearchStatus")!;
        tabs.SelectedIndex = 0;
        await ExecuteSearch(viewModel, viewModelSearch);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(viewModel.Copy.WorkspaceClosed, status.Text);

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        await ExecuteSearch(viewModel, viewModelSearch);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var success = string.Format(viewModel.Copy.SearchResults, 1);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(success, viewModelSearch.Status);
        Assert.Equal(success, status.Text);
        Assert.Null(viewModelSearch.OperationError);

        viewModelWorkspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Search results: 1", viewModelSearch.Status);
        Assert.Equal(viewModelSearch.Status, status.Text);
        viewModelWorkspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(success, viewModelSearch.Status);
        Assert.Equal(success, status.Text);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store,
            (_, _, _, _) => throw new MaiksB.Studio.Core.Search.SearchWorkspaceMismatchException());
        await ExecuteSearch(viewModel, viewModelSearch);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModelSearch.Status);
        Assert.Equal(viewModelSearch.Status, status.Text);
        Assert.Equal(SearchViewModel.SearchOperationError.Expected, viewModelSearch.OperationError);
        viewModelWorkspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Scan failed. Existing entries are kept.", viewModelSearch.Status);
        Assert.Equal(viewModelSearch.Status, status.Text);
        viewModelWorkspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        sessionFactory.SearchIndex = null;
        await ExecuteSearch(viewModel, viewModelSearch);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(success, status.Text);
        Assert.Null(viewModelSearch.OperationError);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store,
            (_, _, _, _) => throw new IOException("synthetic search adapter failure"));
        await ExecuteSearch(viewModel, viewModelSearch);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal(viewModel.Copy.ScanFailed, status.Text);
        Assert.Equal(SearchViewModel.SearchOperationError.Unexpected, viewModelSearch.OperationError);
        viewModelWorkspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Scan failed. Existing entries are kept.", viewModelSearch.Status);
        Assert.Equal(viewModelSearch.Status, status.Text);
        viewModelWorkspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public void SearchResultsViewBindsItemsAndSelectionToSearchViewModel()
    {
        SetupHeadless();
        var viewModelModules = WorkspaceViewModelFixture.Create(uiDispatcher: new InlineTestUiDispatcher());
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var view = new SearchResultsView { DataContext = viewModelSearch };
        var window = new Window { Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var hit = new SearchHit("synthetic-workspace", "synthetic-source", "note.md", "revision", "synthetic preview");
        viewModelSearch.Results.Add(hit);
        var resultsList = view.FindControl<ListBox>("SearchResultList");
        Assert.NotNull(resultsList);
        Assert.Same(viewModelSearch.PresentedResults, resultsList.ItemsSource);
        var row = Assert.Single(viewModelSearch.PresentedResults);
        Assert.Same(hit, row.Hit);
        resultsList.SelectedItem = row;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(hit, viewModelSearch.SelectedHit);

        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SearchExcerptShowsMatchBeyondPrefixLimit()
    {
        SetupHeadless();
        using var workspaceRoot = new TemporaryDirectory();
        using var sourceRoot = new TemporaryDirectory();
        var documents = new Dictionary<string, string>
        {
            ["a-short.md"] = "short target phrase",
            ["b-long.md"] = new string('x', 319) + "😀 target",
            ["c-combining.md"] = new string('x', 319) + "a\u0308 target",
            ["d-zwj.md"] = new string('x', 317) + "👩‍💻 target"
        };
        foreach (var (name, content) in documents)
            await File.WriteAllTextAsync(Path.Combine(sourceRoot.Path, name), content);
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager)
            { Width = 1400, Height = 1000 };
        window.Show();
        LayoutWindow(window);
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspaceRoot.Path);
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            documentView.IsVisible = false;
            await modules.SourceManager.ImportFolderAsync(sourceRoot.Path);
            Assert.Equal(ScanStatus.Complete, modules.Document.Scan?.Status);
            modules.Search.SearchQuery = "target";
            await ExecuteSearch(modules.Document, modules.Search);
            Assert.Equal(4, modules.Search.Results.Count);
            documentView.IsVisible = true;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await WaitForDocumentIdleAsync(modules.Document);
            var tabs = FindDocumentControl<TabControl>(window, "WorkspaceTabs");
            tabs.SelectedIndex = 1;
            LayoutWindow(window);
            var results = FindDocumentControl<SearchResultsView>(window, "EmbeddedSearchResultsView")!;
            var list = results.FindControl<ListBox>("SearchResultList")!;
            var utf8 = new System.Text.UTF8Encoding(false, true);
            foreach (var (name, original) in documents)
            {
                var hit = Assert.Single(modules.Search.Results, h => h.RelativePath == name);
                Assert.Equal(DocumentRevision.Compute(original), hit.Revision);
                Assert.Equal(hit.Snippet, utf8.GetString(utf8.GetBytes(hit.Snippet)));
                Assert.Equal(original, await File.ReadAllTextAsync(Path.Combine(sourceRoot.Path, name)));
                var row = Assert.Single(modules.Search.PresentedResults, x => ReferenceEquals(x.Hit, hit));
                list.SelectedItem = row;
                list.ScrollIntoView(row);
                LayoutWindow(window);
                var item = Assert.Single(list.GetVisualDescendants().OfType<ListBoxItem>(),
                    x => ReferenceEquals(x.DataContext, row));
                var texts = item.GetVisualDescendants().OfType<TextBlock>()
                    .Where(x => x.IsEffectivelyVisible).Select(x => x.Text ?? "").ToArray();
                Assert.Contains(name, texts);
                Assert.Contains(hit.Snippet, texts);
                Assert.Contains("[target]", hit.Snippet);
                Assert.InRange(hit.Snippet.Length, 1, 320);
                if (name != "a-short.md") Assert.StartsWith("…", hit.Snippet);
            }
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DocumentViewBindsSelectionPreviewAndRevisionCheckedHitCommand()
    {
        SetupHeadless();
        using var workspaceRoot = new TemporaryDirectory();
        using var sourceRoot = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(sourceRoot.Path, "a-first.md"), "first local preview");
        await File.WriteAllTextAsync(Path.Combine(sourceRoot.Path, "z-hit.md"), "revision bound needle");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var shell = Assert.IsType<DesktopShellViewModel>(window.ViewModel);
        Assert.Same(modules.SourceManager.Operations, shell.Operations);

        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot.Path);
        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        documentView.IsVisible = false;
        await modules.SourceManager.ImportFolderAsync(sourceRoot.Path);
        Assert.Equal(ScanStatus.Complete, modules.Document.Scan?.Status);
        modules.Search.SearchQuery = "revision bound needle";
        await ExecuteSearch(modules.Document, modules.Search);
        Assert.Single(modules.Search.Results);
        documentView.IsVisible = true;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await WaitForDocumentIdleAsync(modules.Document);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var tabs = FindDocumentControl<TabControl>(window, "WorkspaceTabs");
        var searchTab = FindDocumentControl<TabItem>(window, "SearchResultsTab");
        var openButton = FindDocumentControl<Button>(window, "OpenResultButton");
        Assert.Same(modules.Document.OpenResultCommand, openButton.Command);
        Assert.False(openButton.Command!.CanExecute(null));
        Assert.False(openButton.IsEffectivelyEnabled);
        Assert.Null(openButton.CommandParameter);

        var browserView = FindDocumentControl<SourceBrowserView>(window, "SourceBrowserView")!;
        var documentsList = browserView.FindControl<TreeView>("SourceDocumentList")!;
        FindSourceControl<ListBox>(window, "SourceListBox").SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await WaitForBrowserCandidateAsync(modules.Browser, "z-hit.md");
        Assert.Same(modules.Browser.TreeRoots, documentsList.ItemsSource);
        var candidate = modules.Browser.Candidates.Single(document => document.RelativePath == "z-hit.md");
        SelectCandidate(documentsList, modules.Browser, candidate);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(candidate, modules.Browser.SelectedCandidate);
        await modules.Browser.OpenDocumentCommand.Execute(candidate).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForDocumentIdleAsync(modules.Document);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var presenter = FindDocumentControl<MarkdownDocumentPresenter>(window, "MarkdownPreview");
        Assert.Contains(string.Join(" ", Assert.IsType<StackPanel>(presenter.Content).Children.OfType<TextBlock>().Select(block => block.Text)), "revision bound needle", StringComparison.OrdinalIgnoreCase);

        await ExecuteSearch(modules.Document, modules.Search);
        var hit = Assert.Single(modules.Search.Results);
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var resultsView = FindDocumentControl<SearchResultsView>(window, "EmbeddedSearchResultsView")!;
        Assert.Same(modules.Search, resultsView.DataContext);
        var resultsList = resultsView.FindControl<ListBox>("SearchResultList")!;
        Assert.Same(modules.Search.PresentedResults, resultsList.ItemsSource);
        var hitRow = Assert.Single(modules.Search.PresentedResults, result => ReferenceEquals(result.Hit, hit));
        resultsList.SelectedItem = hitRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(hit, modules.Search.SelectedHit);
        Assert.Same(modules.Document.OpenResultCommand, openButton.Command);
        Assert.Same(hit, openButton.CommandParameter);
        Assert.True(openButton.IsEffectivelyEnabled);
        Assert.True(openButton.Command!.CanExecute(openButton.CommandParameter));
        Assert.Equal(modules.Search.ResultsLabel, searchTab.Header);
        resultsList.SelectedItem = null;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Null(modules.Search.SelectedHit);
        Assert.Null(openButton.CommandParameter);
        Assert.False(openButton.IsEffectivelyEnabled);
        Assert.False(openButton.Command!.CanExecute(null));
        resultsList.SelectedItem = hitRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        modules.Workspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(modules.Search.ResultsLabel, searchTab.Header);
        Assert.Equal("Search results", searchTab.Header);
        modules.Workspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("Suchtreffer", searchTab.Header);

        // Hide and show the embedded result region; native bindings remain singular and current.
        tabs.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var nextHit = hit with { RelativePath = "another.md", Revision = "next-revision" };
        modules.Search.Results.Add(nextHit);
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var nextRow = Assert.Single(modules.Search.PresentedResults, result => ReferenceEquals(result.Hit, nextHit));
        resultsList.SelectedItem = nextRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(nextHit, modules.Search.SelectedHit);
        Assert.Same(nextHit, openButton.CommandParameter);
        Assert.True(openButton.Command!.CanExecute(nextHit));
        resultsList.SelectedItem = hitRow;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        await ExecuteBoundCommand(openButton.Command!, Assert.IsType<SearchHit>(openButton.CommandParameter));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal("z-hit.md", modules.Document.SelectedDocument?.RelativePath);
        Assert.Contains(string.Join(" ", Assert.IsType<StackPanel>(presenter.Content).Children.OfType<TextBlock>().Select(block => block.Text)), "revision bound needle", StringComparison.OrdinalIgnoreCase);

        window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task OpeningSecondDocumentPublishesOnlyTheHitPreview()
    {
        SetupHeadless();

        using var workspace = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(source.Path, "a-first.md"), "first synthetic document");
        const string originContent = "[target](z-target.md) [missing](does-not-exist.md)";
        await File.WriteAllTextAsync(Path.Combine(source.Path, "m-origin.md"), originContent);
        await File.WriteAllTextAsync(Path.Combine(source.Path, "z-target.md"), "target synthetic needle");
        var openScanner = new OrderedSearchHitScanner(source.Path,
            new MarkdownDocument("a-first.md", "first synthetic document"),
            new MarkdownDocument("m-origin.md", originContent),
            new MarkdownDocument("z-target.md", "target synthetic needle"));
        var viewModelModules = WorkspaceViewModelFixture.Create(openHitScanner: openScanner);
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        viewModelSearch.SearchQuery = "target synthetic needle";
        await ExecuteSearch(viewModel, viewModelSearch);
        var hit = Assert.Single(viewModelSearch.Results);
        Assert.Equal("z-target.md", hit.RelativePath);
        viewModelSearch.SelectedHit = hit;
        viewModel.SelectedDocument = null;

        var selectedDocumentNotifications = new List<MarkdownDocument?>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.SelectedDocument))
                selectedDocumentNotifications.Add(viewModel.SelectedDocument);
        };

        Assert.True(await viewModel.OpenSelectedHitAsync(viewModelSearch.SelectedHit!));

        Assert.Equal(new MarkdownDocument("z-target.md", "target synthetic needle"), Assert.Single(selectedDocumentNotifications));
        Assert.Equal("z-target.md", viewModel.SelectedDocument?.RelativePath);
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        Assert.Same(viewModel.Scan, viewModel.LastCompleteScan);
        var backlink = Assert.Single(viewModel.Backlinks);
        Assert.Equal("m-origin.md", backlink.RelativePath);
        Assert.Equal(DocumentRevision.Compute(originContent), backlink.Revision);

        var browser = Assert.IsType<SourceBrowserViewModel>(viewModel.Browser);
        viewModelSources.SelectedSource = Assert.Single(viewModelSources.Sources);
        await WaitForBrowserCandidateAsync(browser, "a-first.md");
        var browsedDocument = Assert.Single(browser.Candidates, candidate => candidate.RelativePath == "a-first.md");
        browser.SelectedCandidate = browsedDocument;
        await browser.OpenDocumentCommand.CanExecute.FirstAsync(value => value).ToTask().WaitAsync(TimeSpan.FromSeconds(3));
        await browser.OpenDocumentCommand.Execute(browsedDocument).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForDocumentIdleAsync(viewModel);
        Assert.Equal("a-first.md", viewModel.SelectedDocument?.RelativePath);
        Assert.Empty(viewModel.Backlinks);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModelSources.Sources);
        viewModelSearch.SearchQuery = "existing sqlite revision";
        await ExecuteSearch(viewModel, viewModelSearch);
        var hit = Assert.Single(viewModelSearch.Results);
        viewModelSearch.SelectedHit = hit;

        sessionFactory.SourceIndexer = _ => new ExpectedFailingSourceIndexer();
        await viewModelSources.ImportFolderAsync(source.Path);
        Assert.Equal(grant.SourceId, Assert.Single(viewModelSources.Sources).SourceId);
        Assert.Equal(viewModel.Copy.IndexPending, viewModelSources.Status);
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "existing sqlite revision", 10,
            [grant.SourceId], CancellationToken.None));

        // The failed importer is a one-scenario fake; let reconciliation use the real indexer.
        sessionFactory.SourceIndexer = null;
        Assert.True(await viewModel.OpenSelectedHitAsync(viewModelSearch.SelectedHit!));

        Assert.Equal(viewModel.Copy.IndexPending, viewModelSources.Status);
        Assert.Equal("note.md", viewModel.SelectedDocument?.RelativePath);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "existing sqlite revision", 10,
            [grant.SourceId], CancellationToken.None));

        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.md"), "confirmed reconciliation revision");
        Assert.False(await viewModel.OpenSelectedHitAsync(viewModelSearch.SelectedHit!));

        Assert.Equal(viewModel.Copy.IndexRefreshed, viewModelSources.Status);
        Assert.NotEqual(viewModel.Copy.IndexPending, viewModel.ScanSummary);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "confirmed reconciliation revision", 10,
            [grant.SourceId], CancellationToken.None));
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        await File.WriteAllTextAsync(Path.Combine(source.Path, "origin.md"), "[note](note.md)");
        var delayedScanner = new DelayedOpenHitScanner(new MarkdownSourceScanner());
        var viewModelModules = WorkspaceViewModelFixture.Create(openHitScanner: delayedScanner);
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        viewModelSearch.SearchQuery = "workspace A open hit";
        await ExecuteSearch(viewModel, viewModelSearch);
        viewModelSearch.SelectedHit = Assert.Single(viewModelSearch.Results);
        delayedScanner.BlockNextScan();

        var openingOldHit = viewModel.OpenSelectedHitAsync(viewModelSearch.SelectedHit!);
        await delayedScanner.ScanEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceB.Path);
        Assert.Equal(Path.GetFullPath(workspaceB.Path), viewModelWorkspace.WorkspacePath);
        Assert.Null(viewModel.SelectedDocument);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);
        delayedScanner.ReleaseScan.TrySetResult();

        Assert.False(await openingOldHit.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(Path.GetFullPath(workspaceB.Path), viewModelWorkspace.WorkspacePath);
        Assert.Null(viewModel.SelectedDocument);
        Assert.Null(viewModel.Scan);
        Assert.Null(viewModel.LastCompleteScan);
        Assert.Empty(viewModelSearch.Results);
        Assert.Empty(viewModel.Backlinks);
        Assert.DoesNotContain("workspace A open hit marker", viewModel.DocumentStatus, StringComparison.Ordinal);

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

        Assert.True(viewModelSources.HasPendingRevocationCleanup);
        Assert.Contains(viewModelSources.PendingRevocationCleanup, grant => grant.SourceId == sourceId && !grant.IsEnabled);
        var retryButton = FindSourceControl<Button>(window, "RetryRevocationCleanupButton")!;
        Assert.True(retryButton.IsVisible);
        await ExecuteBoundCommand(retryButton.Command!);

        Assert.False(viewModelSources.HasPendingRevocationCleanup);
        Assert.False(retryButton.IsVisible);
        Assert.Equal("Quelle widerrufen; Indexbereinigung abgeschlossen.", viewModelSources.Status);
        var indexPath = Path.Combine(workspace.Path, workspaceId.Value, "index.sqlite");
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, sourceId));

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        Assert.False(viewModelSources.HasPendingRevocationCleanup);
        Assert.Empty(viewModelSources.PendingRevocationCleanup);

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        Assert.Equal(2, viewModelSources.PendingRevocationCleanup.Count);
        Assert.True(viewModelSources.HasPendingRevocationCleanup);
        var indexPath = Path.Combine(workspace.Path, identity.Id.Value, "index.sqlite");
        var retryButton = FindSourceControl<Button>(window, "RetryRevocationCleanupButton")!;
        await ExecuteBoundCommand(retryButton.Command!);

        Assert.Equal(sourceIdA, Assert.Single(viewModelSources.PendingRevocationCleanup).SourceId);
        Assert.True(await CountSourceIndexRowsAsync(indexPath, sourceIdA) > 0);
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, sourceIdB));

        await ExecuteBoundCommand(retryButton.Command!);
        Assert.False(viewModelSources.HasPendingRevocationCleanup);
        Assert.Equal(0, await CountSourceIndexRowsAsync(indexPath, sourceIdA));
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        Assert.Empty(viewModelSources.PendingRevocationCleanup);
        Assert.False(viewModelSources.HasPendingRevocationCleanup);

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, async (_, _, _, cancellationToken) =>
        {
            entered.TrySetResult();
            return await release.Task.WaitAsync(cancellationToken);
        });
        var searchButton = FindSearchButton(window);
        Assert.Same(viewModelSearch.SearchCommand, searchButton.Command);
        var searching = ExecuteBoundCommand(searchButton.Command!);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.True(viewModel.Operations.IsBusy);
        Assert.False(CanExecute(searchButton.Command!));
        Assert.False(CanExecute(FindSourceControl<Button>(window, "ReindexButton")!.Command!));
        Assert.True(CanExecute(FindSourceControl<Button>(window, "CancelImportButton")!.Command!));
        await ExecuteBoundCommand(FindSourceControl<Button>(window, "ReindexButton")!.Command!);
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
        ExecuteBoundCommandDetached(FindSourceControl<Button>(window, "CancelImportButton")!.Command!);
        await cancellableSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(viewModel.Operations.IsBusy);
        await WaitForCanExecute(searchButton.Command!, true);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store,
            (_, _, _, _) => throw new MaiksB.Studio.Core.Search.SearchWorkspaceMismatchException());
        await ExecuteBoundCommand(searchButton.Command!);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModelSearch.Status);

        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => throw new InvalidOperationException("/private/path/secret.md"));
        await ExecuteBoundCommand(searchButton.Command!);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModelSearch.Status);
        Assert.DoesNotContain("secret.md", viewModelSearch.Status, StringComparison.Ordinal);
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);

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
        await ExecuteBoundCommand(FindSourceControl<Button>(window, "CancelImportButton")!.Command!);
        await operation.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(SourceManagerViewModel.SourceOperationError.Unexpected, viewModelSources.OperationError);
        Assert.Equal(viewModelSources.OperationErrorMessage, FindSourceControl<TextBlock>(window, "OperationErrorMessage").Text);
        Assert.DoesNotContain("callback-secret", viewModelSources.Status, StringComparison.Ordinal);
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);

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

        var secondWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => Task.FromResult<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(Array.Empty<MaiksB.Studio.Core.Search.SearchHit>()));
        await ExecuteBoundCommand(FindSearchButton(secondWindow).Command!);
        var currentStatus = viewModelSources.Status;
        Assert.Null(viewModel.OperationError);
        Assert.False(viewModel.Operations.IsBusy);

        releaseWithError.TrySetException(new IOException("/private/path/old-secret.md"));
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Null(viewModel.OperationError);
        Assert.Equal(currentStatus, viewModelSources.Status);
        Assert.False(viewModel.Operations.IsBusy);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModelSources.Sources);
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

        var secondWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => Task.FromResult<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(new[] { currentHit }));
        await ExecuteBoundCommand(FindSearchButton(secondWindow).Command!);
        Assert.Same(currentHit, Assert.Single(viewModelSearch.Results));
        var currentStatus = viewModelSources.Status;

        release.TrySetResult(Array.Empty<MaiksB.Studio.Core.Search.SearchHit>());
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(currentHit, Assert.Single(viewModelSearch.Results));
        Assert.Equal(currentStatus, viewModelSources.Status);
        Assert.False(viewModel.Operations.IsBusy);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModelSources.Sources);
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

        var secondWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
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
            ActivateWindowOperations(viewModelWorkspace);
            sessionFactory.SearchIndex = store => new DelegateSearchIndex(store, (_, _, _, _) => Task.FromResult<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>>(new[] { newHit }));
            newSearch = ExecuteBoundCommand(FindSearchButton(secondWindow).Command!);
        });

        await newSearch!.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(newHit, Assert.Single(viewModelSearch.Results));
        oldRelease.TrySetResult(Array.Empty<MaiksB.Studio.Core.Search.SearchHit>());
        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(newHit, Assert.Single(viewModelSearch.Results));
        Assert.False(viewModel.Operations.IsBusy);
        DeactivateWindowOperations(viewModelWorkspace);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        var grant = Assert.Single(viewModelSources.Sources);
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
        DeactivateWindowOperations(viewModelWorkspace);
        ActivateWindowOperations(viewModelWorkspace);
        viewModelSearch.Results.Clear();
        viewModelSearch.Results.Add(currentHit);
        queued.Release.TrySetResult();

        await oldSearch.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(currentHit, Assert.Single(viewModelSearch.Results));
        DeactivateWindowOperations(viewModelWorkspace);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        var import = ExecuteBoundCommand(FindSourceControl<Button>(window, "ImportButton")!.Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(viewModel.Operations.IsBusy);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.False(viewModel.Operations.IsBusy);
        Assert.Null(viewModel.Scan);
        Assert.Empty(viewModelSources.Sources);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources, picker);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var secondOpen = ExecuteBoundCommand(FindOpenWorkspaceButton(secondWindow).Command!);
        Assert.True(viewModel.Operations.IsBusy);
        Assert.False(CanExecute(FindSourceControl<Button>(secondWindow, "ImportButton")!.Command!));
        await picker.FirstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(picker.CalledAgain.Task.IsCompleted);
        picker.CompleteFirst(lateSource.Path);
        await import.WaitAsync(TimeSpan.FromSeconds(3));
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        picker.CompleteSecond(currentSource.Path);
        await secondOpen.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(Path.GetFullPath(currentSource.Path), viewModelWorkspace.WorkspacePath);
        Assert.Null(viewModel.Scan);
        Assert.Empty(viewModelSources.Sources);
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

        var import = ExecuteBoundCommand(FindSourceControl<Button>(window, "ImportButton")!.Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        ExecuteBoundCommandDetached(FindSourceControl<Button>(window, "CancelImportButton")!.Command!);
        await picker.FirstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var importCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = import.ContinueWith(_ => importCompleted.TrySetResult(), TaskScheduler.Default);
        var completedBeforePicker = await Task.WhenAny(importCompleted.Task, Task.Delay(TimeSpan.FromMilliseconds(100))) == importCompleted.Task;

        Assert.False(completedBeforePicker);
        Assert.True(viewModel.Operations.IsBusy);
        Assert.False(CanExecute(FindSourceControl<Button>(window, "ImportButton")!.Command!));
        Assert.False(CanExecute(FindOpenWorkspaceButton(window).Command!));
        await ExecuteBoundCommand(FindSourceControl<Button>(window, "ImportButton")!.Command!);
        await ExecuteBoundCommand(FindOpenWorkspaceButton(window).Command!);
        Assert.Equal(1, picker.CallCount);
        Assert.Null(viewModel.Scan);
        Assert.Empty(viewModelSources.Sources);

        picker.CompleteFirst(lateSource.Path);
        await import.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Cancelled, viewModel.Scan?.Status);
        Assert.Equal("Scan abgebrochen. Bestehende Einträge bleiben erhalten.", viewModel.ScanSummary);
        Assert.Empty(viewModelSources.Sources);
        Assert.False(viewModel.Operations.IsBusy);

        var retry = ExecuteBoundCommand(FindSourceControl<Button>(window, "ImportButton")!.Command!);
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2, picker.CallCount);
        picker.CompleteSecond(retrySource.Path);
        await retry.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        Assert.Equal("retry.md", Assert.Single(viewModel.Scan!.Documents).RelativePath);
        Assert.Equal(retrySource.Path, Assert.Single(viewModelSources.Sources).Root);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var firstWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources, picker);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

        var oldImport = ExecuteBoundCommand(FindSourceControl<Button>(firstWindow, "ImportButton")!.Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        ExecuteBoundCommandDetached(FindSourceControl<Button>(firstWindow, "CancelImportButton")!.Command!);
        await picker.FirstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        firstWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await oldImport.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(viewModel.Operations.IsBusy);

        var secondWindow = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources, picker);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var newImport = ExecuteBoundCommand(FindSourceControl<Button>(secondWindow, "ImportButton")!.Command!);
        picker.FailFirst(new IOException("synthetic late picker failure"));
        await picker.FirstOperation!.LateCompletionObserved.WaitAsync(TimeSpan.FromSeconds(3));
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        picker.CompleteSecond(currentSource.Path);
        await newImport.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        var currentScan = viewModel.Scan;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(currentScan, viewModel.Scan);
        Assert.Equal("current.md", Assert.Single(viewModel.Scan!.Documents).RelativePath);
        Assert.Equal(currentSource.Path, Assert.Single(viewModelSources.Sources).Root);
        Assert.Null(viewModelSources.OperationError);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
    }

    /// <summary>A late workspace-picker fault is observed before a later source-module picker can start.</summary>
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateWorkspacePickerFaultIsObservedWithoutChangingNewActivation()
    {
        SetupHeadless();
        using var workspaceA = new TemporaryDirectory();
        using var currentSource = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(currentSource.Path, "current.md"), "new activation stays current");
        var picker = new DelayedFolderPicker();
        var modules = WorkspaceViewModelFixture.Create();
        var explorer = modules.Document;
        var explorerSearch = modules.Search;
        var explorerSources = modules.SourceManager;
        var workspaceViewModel = modules.Workspace;
        var firstWindow = new MainWindow(workspaceViewModel, explorerSearch, explorer, explorerSources, picker);
        firstWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await workspaceViewModel.OpenWorkspaceAsync(workspaceA.Path);

        var oldOpen = ExecuteBoundCommand(FindOpenWorkspaceButton(firstWindow).Command!);
        await picker.Called.Task.WaitAsync(TimeSpan.FromSeconds(3));
        firstWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await oldOpen.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(explorer.Operations.IsBusy);

        var secondWindow = new MainWindow(workspaceViewModel, explorerSearch, explorer, explorerSources, picker);
        secondWindow.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        var newImport = ExecuteBoundCommand(FindSourceControl<Button>(secondWindow, "ImportButton")!.Command!);
        Assert.True(explorer.Operations.IsBusy);
        Assert.False(CanExecute(FindOpenWorkspaceButton(secondWindow).Command!));
        Assert.False(picker.CalledAgain.Task.IsCompleted);
        picker.FailFirst(new IOException("synthetic late workspace-picker failure"));
        await picker.FirstOperation!.LateCompletionObserved.WaitAsync(TimeSpan.FromSeconds(3));
        await picker.CalledAgain.Task.WaitAsync(TimeSpan.FromSeconds(3));
        picker.CompleteSecond(currentSource.Path);
        await newImport.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(Path.GetFullPath(workspaceA.Path), workspaceViewModel.WorkspacePath);
        Assert.True(workspaceViewModel.IsWorkspaceOpen);
        Assert.Equal("current.md", Assert.Single(explorer.Scan!.Documents).RelativePath);

        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(Path.GetFullPath(workspaceA.Path), workspaceViewModel.WorkspacePath);
        Assert.True(workspaceViewModel.IsWorkspaceOpen);
        Assert.Null(workspaceViewModel.OperationError);
        Assert.Null(explorerSources.OperationError);
        Assert.False(explorer.Operations.IsBusy);
        secondWindow.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await explorerSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        using var activated = viewModel.Activator.Activate();
        ActivateWindowOperations(viewModelWorkspace);

        await viewModelSources.ImportSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(viewModel.Operations.IsBusy);
        Assert.Equal(SourceManagerViewModel.SourceOperationError.Unexpected, viewModelSources.OperationError);
        Assert.Equal(viewModel.Copy.ScanFailed, viewModelSources.OperationErrorMessage);
        Assert.Equal(ScanStatus.Failed, viewModel.Scan?.Status);

        var pickerCalls = 0;
        using var handler = viewModelSources.PickFolder.RegisterHandler(context =>
        {
            pickerCalls++;
            context.SetOutput(new FolderPickerOperation(Task.FromResult<string?>(source.Path)));
        });
        await viewModelSources.ImportSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, pickerCalls);
        Assert.False(viewModel.Operations.IsBusy);
        Assert.Null(viewModelSources.OperationError);
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        await viewModelSources.DisposeWatchersAsync();
        DeactivateWindowOperations(viewModelWorkspace);
    }

    private sealed class InlineTestUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(currentWorkspace.Path);
        await viewModelSources.ImportFolderAsync(currentSource.Path);

        var seedModules = WorkspaceViewModelFixture.Create();
        var seed = seedModules.Document;
        var seedSearch = seedModules.Search;
        var seedSources = seedModules.SourceManager;
        var seedWorkspace = seedModules.Workspace;
        await seedWorkspace.OpenWorkspaceAsync(nextWorkspace.Path);
        await seedSources.ImportFolderAsync(nextSource.Path);
        await seedSources.DisposeWatchersAsync();

        var nextId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(nextWorkspace.Path, ".maiksb-workspace-id"))).Trim());
        var barrier = uiDispatcher.PauseNextInvoke();
        using var cancellation = new CancellationTokenSource();
        var opening = viewModelWorkspace.OpenWorkspaceAsync(nextWorkspace.Path, cancellation.Token);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var preparedOwner = Assert.Single(resourcesFactory.Created, owner => owner.Session.Id == nextId.Value);
        Assert.NotEmpty(await WorkspaceTestGrantReader.ReadEnabledAsync(preparedOwner.Session));
        var preparedGrant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(preparedOwner.Session));
        var preparedReconciler = Assert.IsAssignableFrom<ISourceReconciler>(preparedOwner.GetReconciler(preparedGrant.SourceId));
        cancellation.Cancel();
        barrier.Release.TrySetResult();
        await opening;

        Assert.Equal(currentWorkspace.Path, viewModelWorkspace.WorkspacePath);
        Assert.Equal(currentSource.Path, Assert.Single(viewModelSources.Sources).Root);
        await viewModelSources.ReindexAsync();
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        Assert.True(preparedOwner.IsDisposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => preparedReconciler.ReconcileAsync(preparedGrant));
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var staleSeed = staleSeedModules.Document;
        var staleSeedSources = staleSeedModules.SourceManager;
        var staleSeedWorkspace = staleSeedModules.Workspace;
        await staleSeedWorkspace.OpenWorkspaceAsync(staleWorkspace.Path);
        await staleSeedSources.ImportFolderAsync(staleSource.Path);
        await staleSeedSources.DisposeWatchersAsync();
        var winnerSeedModules = WorkspaceViewModelFixture.Create();
        var winnerSeed = winnerSeedModules.Document;
        var winnerSeedSources = winnerSeedModules.SourceManager;
        var winnerSeedWorkspace = winnerSeedModules.Workspace;
        await winnerSeedWorkspace.OpenWorkspaceAsync(winnerWorkspace.Path);
        await winnerSeedSources.ImportFolderAsync(winnerSource.Path);
        await winnerSeedSources.DisposeWatchersAsync();

        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var resourcesFactory = new RecordingWorkspaceResourcesFactory(new WorkspaceResourcesFactory(new MarkdownSourceScanner()));
        var viewModelModules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(currentWorkspace.Path);
        await viewModelSources.ImportFolderAsync(currentSource.Path);
        viewModelSources.SelectedSource = Assert.Single(viewModelSources.Sources);
        await WaitForDocumentIdleAsync(viewModel);

        var staleId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(staleWorkspace.Path, ".maiksb-workspace-id"))).Trim());
        var stalePrepared = uiDispatcher.PauseNextInvoke();

        var olderOpen = viewModelWorkspace.OpenWorkspaceAsync(staleWorkspace.Path);
        await stalePrepared.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var staleOwner = Assert.Single(resourcesFactory.Created, owner => owner.Session.Id == staleId.Value);
        Assert.Equal(currentWorkspace.Path, viewModelWorkspace.WorkspacePath);
        await viewModelSources.ReindexAsync();
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);

        await viewModelWorkspace.OpenWorkspaceAsync(winnerWorkspace.Path);
        stalePrepared.Release.TrySetResult();
        await olderOpen.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(winnerWorkspace.Path, viewModelWorkspace.WorkspacePath);
        Assert.Equal(winnerSource.Path, Assert.Single(viewModelSources.Sources).Root);
        Assert.True(staleOwner.IsDisposed);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var seed = seedModules.Document;
        var seedSearch = seedModules.Search;
        var seedSources = seedModules.SourceManager;
        var seedWorkspace = seedModules.Workspace;
        await seedWorkspace.OpenWorkspaceAsync(rejectedWorkspace.Path);
        await seedSources.ImportFolderAsync(rejectedSource.Path);
        await seedSources.DisposeWatchersAsync();

        var uiDispatcher = new TestAvaloniaUiDispatcher();
        var resourcesFactory = new RecordingWorkspaceResourcesFactory(new WorkspaceResourcesFactory(new MarkdownSourceScanner()));
        var viewModelModules = WorkspaceViewModelFixture.Create(resourcesFactory: resourcesFactory, uiDispatcher: uiDispatcher);
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(currentWorkspace.Path);
        await viewModelSources.ImportFolderAsync(currentSource.Path);
        viewModelSources.SelectedSource = Assert.Single(viewModelSources.Sources);
        await WaitForDocumentIdleAsync(viewModel);

        var rejectedId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(rejectedWorkspace.Path, ".maiksb-workspace-id"))).Trim());
        uiDispatcher.FailNextInvoke(new InvalidOperationException("synthetic dispatcher failure"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => viewModelWorkspace.OpenWorkspaceAsync(rejectedWorkspace.Path));

        Assert.Equal(currentWorkspace.Path, viewModelWorkspace.WorkspacePath);
        Assert.Equal(currentSource.Path, Assert.Single(viewModelSources.Sources).Root);
        Assert.True(Assert.Single(resourcesFactory.Created, owner => owner.Session.Id == rejectedId.Value).IsDisposed);
        await viewModelSources.ReindexAsync();
        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path);
        var import = viewModelSources.ImportFolderAsync(source.Path);
        await scanner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        await viewModelWorkspace.OpenWorkspaceAsync(workspaceB.Path);
        scanner.Release.TrySetResult();
        await import.WaitAsync(TimeSpan.FromSeconds(3));
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path);

        var idA = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspaceA.Path, ".maiksb-workspace-id"))).Trim());
        var idB = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspaceB.Path, ".maiksb-workspace-id"))).Trim());
        var storeA = await WorkspaceStore.OpenAsync(workspaceA.Path, idA);
        var storeB = await WorkspaceStore.OpenAsync(workspaceB.Path, idB);
        Assert.Empty(await WorkspaceTestGrantReader.ReadEnabledAsync(storeA));
        Assert.Empty(await WorkspaceTestGrantReader.ReadEnabledAsync(storeB));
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        var previousScan = viewModel.Scan;
        var previousComplete = viewModel.LastCompleteScan;
        Assert.Equal(ScanStatus.Complete, previousComplete?.Status);
        sessionFactory.SourceIndexer = _ => new BlockingIndexCancellationIndexer(indexEntered);
        using var cancellation = new CancellationTokenSource();
        var import = viewModelSources.ImportFolderAsync(pendingSource.Path, cancellation.Token);
        await indexEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        cancellation.Cancel();
        await import.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(previousScan, viewModel.Scan);
        Assert.Same(previousComplete, viewModel.LastCompleteScan);
        Assert.Equal(viewModel.Copy.IndexPending, viewModelSources.Status);
        Assert.DoesNotContain("private-synthetic.md", viewModelSources.Status, StringComparison.Ordinal);
        var grant = Assert.Single(viewModelSources.Sources, item => item.Root == pendingSource.Path);
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        Assert.Contains((await WorkspaceTestGrantReader.ReadEnabledAsync(store)), item => item.SourceId == grant.SourceId);
        Assert.Empty(await store.SearchAsync(workspaceId.Value, "synthetic document", 10, [grant.SourceId], CancellationToken.None));
        var previousGrant = Assert.Single(viewModelSources.Sources, item => item.Root == source.Path);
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources, picker);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(previousSource.Path);
        var previousScan = viewModel.Scan;
        var previousComplete = viewModel.LastCompleteScan;
        Assert.Equal(ScanStatus.Complete, previousComplete?.Status);

        sessionFactory.SourceIndexer = store => new CommitThenDelayAcknowledgementIndexer(
            store, indexCommitted, releaseAcknowledgement);
        var import = ExecuteBoundCommand(FindSourceControl<Button>(window, "ImportButton")!.Command!);
        await indexCommitted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        var committedGrant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store), grant => grant.Root == committedSource.Path);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "real sqlite commit marker", 10,
            [committedGrant.SourceId], CancellationToken.None));

        var commitBoundary = uiDispatcher.PauseNextInvoke();
        releaseAcknowledgement.TrySetResult();
        await commitBoundary.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        ExecuteBoundCommandDetached(FindSourceControl<Button>(window, "CancelImportButton")!.Command!);
        commitBoundary.Release.TrySetResult();
        await import.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(previousScan, viewModel.Scan);
        Assert.Same(previousComplete, viewModel.LastCompleteScan);
        Assert.Equal(viewModel.Copy.ImportIndexedNoPreview, viewModelSources.Status);
        Assert.DoesNotContain(committedSource.Path, viewModelSources.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("committed.md", viewModelSources.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("real sqlite commit marker", viewModelSources.Status, StringComparison.Ordinal);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "real sqlite commit marker", 10,
            [committedGrant.SourceId], CancellationToken.None));
        Assert.False(viewModel.Operations.IsBusy);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        viewModelSearch.SearchQuery = "baseline reconciliation";
        await ExecuteSearch(viewModel, viewModelSearch);
        var hit = Assert.Single(viewModelSearch.Results);
        var completeScan = viewModel.Scan;
        var lastComplete = viewModel.LastCompleteScan;
        Assert.NotNull(completeScan);
        Assert.NotNull(lastComplete);

        scanner.NextResult = new MarkdownScanResult(status, [], SourcePath: source.Path);
        viewModelSources.SelectedSource = Assert.Single(viewModelSources.Sources);
        await WaitForDocumentIdleAsync(viewModel);
        await viewModelSources.ReindexAsync();

        Assert.Same(completeScan, viewModel.Scan);
        Assert.Same(lastComplete, viewModel.LastCompleteScan);
        Assert.Same(hit, Assert.Single(viewModelSearch.Results));
        Assert.Equal(status == ScanStatus.Incomplete ? viewModel.Copy.ScanIncomplete : viewModel.Copy.ScanFailed, viewModelSources.Status);
        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);
        await viewModelSources.ImportFolderAsync(source.Path);
        viewModelSearch.SearchQuery = "baseline stale hit";
        await ExecuteSearch(viewModel, viewModelSearch);
        var hit = Assert.Single(viewModelSearch.Results);
        viewModelSearch.SelectedHit = hit;
        var previousDocument = viewModel.SelectedDocument;
        var previousScan = viewModel.Scan;
        var previousComplete = viewModel.LastCompleteScan;
        var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspace.Path, ".maiksb-workspace-id"))).Trim());
        var indexPath = Path.Combine(workspace.Path, workspaceId.Value, "index.sqlite");
        var rowsBefore = await CountSourceIndexRowsAsync(indexPath, hit.SourceId);

        scanner.EnqueueResult(new MarkdownScanResult(ScanStatus.Complete,
            [new MarkdownDocument("note.md", "changed stale hit phrase")], SourcePath: source.Path));
        scanner.EnqueueResult(new MarkdownScanResult(ScanStatus.Incomplete, [], SourcePath: source.Path));
        Assert.False(await viewModel.OpenSelectedHitAsync(viewModelSearch.SelectedHit!));

        Assert.Same(previousDocument, viewModel.SelectedDocument);
        Assert.Same(previousScan, viewModel.Scan);
        Assert.Same(previousComplete, viewModel.LastCompleteScan);
        Assert.Equal(viewModel.Copy.ScanIncomplete, viewModel.DocumentStatus);
        Assert.Equal(rowsBefore, await CountSourceIndexRowsAsync(indexPath, hit.SourceId));
        var store = await WorkspaceStore.OpenAsync(workspace.Path, workspaceId);
        Assert.Single(await store.SearchAsync(workspaceId.Value, "baseline stale hit", 10, [hit.SourceId], CancellationToken.None));
        Assert.Empty(await store.SearchAsync(workspaceId.Value, "changed stale hit", 10, [hit.SourceId], CancellationToken.None));

        window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelSources.DisposeWatchersAsync();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ManualReindexCannotCommitAfterOwnerHandoffBeforeDispatcherCompletion() =>
        AssertHeldReconciliationCannotCommitAfterOwnerHandoffAsync(watcherTriggered: false);

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task WatcherReindexCannotCommitAfterOwnerHandoffBeforeDispatcherCompletion() =>
        AssertHeldReconciliationCannotCommitAfterOwnerHandoffAsync(watcherTriggered: true);

    private async Task AssertHeldReconciliationCannotCommitAfterOwnerHandoffAsync(bool watcherTriggered)
    {
        SetupHeadless();
        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var source = new TemporaryDirectory();
        var file = Path.Combine(source.Path, "note.md");
        await File.WriteAllTextAsync(file, "old handoff marker");

        var scanner = new HeldReconciliationScanner();
        var completions = new IndexCompletionSignal();
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        sessionFactory.SourceIndexer = session => new SignalingSourceIndexer(session, completions);
        var resourcesFactory = new RecordingWorkspaceResourcesFactory(new WorkspaceResourcesFactory(scanner));
        var dispatcher = new TestAvaloniaUiDispatcher();
        var modules = WorkspaceViewModelFixture.Create(scanner: scanner, resourcesFactory: resourcesFactory,
            sessionFactory: sessionFactory, uiDispatcher: dispatcher);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        TestAvaloniaUiDispatcher.Barrier? dispatcherCompletion = null;
        Task? openingB = null;
        Task? manualReindex = null;
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspaceA.Path);
            await modules.SourceManager.ImportFolderAsync(source.Path);
            var grant = Assert.Single(modules.SourceManager.Sources);
            modules.SourceManager.SelectedSource = grant;
            await WaitForDocumentIdleAsync(modules.Document);
            Assert.Equal(ScanStatus.Complete, modules.Document.LastCompleteScan?.Status);
            Assert.Equal("old handoff marker", modules.Document.SelectedDocument?.Content);

            var workspaceId = WorkspaceId.Parse((await File.ReadAllTextAsync(Path.Combine(workspaceA.Path,
                ".maiksb-workspace-id"))).Trim());
            var indexPath = Path.Combine(workspaceA.Path, workspaceId.Value, "index.sqlite");
            Assert.Equal(1, await CountSourceIndexRowsAsync(indexPath, grant.SourceId));
            var before = await WorkspaceStore.OpenAsync(workspaceA.Path, workspaceId);
            var oldHitsBefore = await before.SearchAsync(workspaceId.Value, "old handoff marker", 10,
                [grant.SourceId], CancellationToken.None);
            var newHitsBefore = await before.SearchAsync(workspaceId.Value, "new handoff marker", 10,
                [grant.SourceId], CancellationToken.None);
            Assert.Equal((1, 0), (oldHitsBefore.Count, newHitsBefore.Count));

            completions.Arm();
            scanner.HoldNextScans(watcherTriggered ? null : new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument("note.md", "new handoff marker")], SourcePath: source.Path));
            if (watcherTriggered)
            {
                await File.WriteAllTextAsync(file, "new handoff marker");
            }
            else
            {
                manualReindex = modules.SourceManager.ReindexAsync();
            }
            Assert.Equal(watcherTriggered ? "new handoff marker" : "old handoff marker", await File.ReadAllTextAsync(file));
            await scanner.ScanEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            dispatcherCompletion = dispatcher.PauseNextInvokeCompletion();
            var workspaceBOpenTask = modules.Workspace.OpenWorkspaceAsync(workspaceB.Path);
            openingB = workspaceBOpenTask;
            await dispatcherCompletion.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(Path.GetFullPath(workspaceB.Path), modules.Workspace.WorkspacePath);
            Assert.Empty(modules.SourceManager.Sources);
            Assert.Empty(modules.Search.Results);
            Assert.Null(modules.Document.Scan);
            Assert.Null(modules.Document.LastCompleteScan);

            // The actual UI adoption has run, but OpenWorkspaceCoreAsync has not yet reached its old-owner finally.
            scanner.ReleaseScans.TrySetResult();
            await completions.Completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (manualReindex is not null) await manualReindex.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(workspaceBOpenTask.IsCompleted);

            var after = await WorkspaceStore.OpenAsync(workspaceA.Path, workspaceId);
            var oldHitsAfter = await after.SearchAsync(workspaceId.Value, "old handoff marker", 10,
                [grant.SourceId], CancellationToken.None);
            var newHitsAfter = await after.SearchAsync(workspaceId.Value, "new handoff marker", 10,
                [grant.SourceId], CancellationToken.None);
            Assert.Equal((1, 0), (oldHitsAfter.Count, newHitsAfter.Count));
            Assert.Equal(1, await CountSourceIndexRowsAsync(indexPath, grant.SourceId));
            Assert.Empty(modules.SourceManager.Sources);
            Assert.Empty(modules.Search.Results);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Null(modules.Document.Scan);
            Assert.Null(modules.Document.LastCompleteScan);

            dispatcherCompletion.Release.TrySetResult();
            await workspaceBOpenTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(resourcesFactory.Created[0].IsDisposed);
        }
        finally
        {
            scanner.ReleaseScans.TrySetResult();
            dispatcherCompletion?.Release.TrySetResult();
            if (openingB is not null)
            {
                try { await openingB.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception) { }
            }
            if (manualReindex is not null)
            {
                try { await manualReindex.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception) { }
            }
            window.Close(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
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
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var window = new MainWindow(viewModelWorkspace, viewModelSearch, viewModel, viewModelSources);
        window.Show(); Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        await viewModelWorkspace.OpenWorkspaceAsync(workspace.Path);

        await viewModelSources.ImportFolderAsync(workspace.Path);
        Assert.Equal(ScanStatus.Excluded, viewModel.Scan?.Status);
        Assert.Empty(viewModelSources.Sources);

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
        Assert.True(viewModelWorkspace.IsWorkspaceOpen);
        if (!OperatingSystem.IsWindows())
        {
            var workspaceAlias = Path.Combine(missingParent.Path, "workspace-link");
            Directory.CreateSymbolicLink(workspaceAlias, workspace.Path);
            await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => viewModelWorkspace.OpenWorkspaceAsync(workspaceAlias));
            Assert.Equal(workspace.Path, viewModelWorkspace.WorkspacePath);
        }
        Assert.Equal(2, viewModelSources.Sources.Count);
        Assert.DoesNotContain(viewModelSources.Sources, grant => string.Equals(grant.Root, workspace.Path, StringComparison.Ordinal));
        Assert.DoesNotContain((await WorkspaceTestGrantReader.ReadEnabledAsync(store)).Select(grant => grant.SourceId), sourceId => sourceId == overlappingId);
        viewModelSearch.SearchQuery = "accessible token";
        await ExecuteSearch(viewModel, viewModelSearch);
        Assert.Equal(allowedId, Assert.Single(viewModelSearch.Results).SourceId);
        viewModelSearch.SearchQuery = "missingtoken";
        await ExecuteSearch(viewModel, viewModelSearch);
        Assert.Equal(allowedId, Assert.Single(viewModelSearch.Results).SourceId);
        viewModelSources.SelectedSource = viewModelSources.Sources.Single(grant => grant.SourceId == missingId);
        await WaitForDocumentIdleAsync(viewModel);
        var scanBeforeUnavailableReindex = viewModel.Scan;
        await viewModelSources.ReindexAsync();
        Assert.Equal(scanBeforeUnavailableReindex, viewModel.Scan);
        Assert.Equal(viewModel.Copy.ScanUnreachable, viewModelSources.Status);
        viewModelSearch.SearchQuery = "workspace storage token";
        await ExecuteSearch(viewModel, viewModelSearch);
        Assert.Empty(viewModelSearch.Results);

        window.Close();
        await viewModelSources.DisposeWatchersAsync();
    }

    private sealed class ControlledFolderPicker(string? folder) : IMarkdownFolderPicker
    {
        public string? Folder { get; set; } = folder;
        public int CallCount { get; private set; }
        public bool WaitForCancellation { get; set; }
        public Exception? Failure { get; set; }
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CalledAgain { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken) =>
            new(PickFolderCoreAsync(title, cancellationToken));

        private async Task<string?> PickFolderCoreAsync(string title, CancellationToken cancellationToken)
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
        public FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken) =>
            new(Task.FromResult<string?>(folders[_next++]));
    }

    private sealed class CancellableFirstFolderPicker(params string?[] folders) : IMarkdownFolderPicker
    {
        private int _calls;
        public int CallCount => _calls;
        public TaskCompletionSource FirstPickerEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken) =>
            new(PickFolderCoreAsync(cancellationToken));

        private async Task<string?> PickFolderCoreAsync(CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            if (call == 1)
            {
                FirstPickerEntered.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return null;
            }
            return call - 2 < folders.Length ? folders[call - 2] : null;
        }
    }

    private sealed class HeldDismissibleFolderPicker : IMarkdownFolderPicker
    {
        private readonly TaskCompletionSource<string?> _firstSelection =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<string?> _secondSelection =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public TaskCompletionSource FirstPickerEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondPickerEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount => Volatile.Read(ref _calls);

        public FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            if (call == 1)
            {
                FirstPickerEntered.TrySetResult();
                return new(_firstSelection.Task);
            }

            if (call == 2)
            {
                SecondPickerEntered.TrySetResult();
                return new(_secondSelection.Task);
            }

            return new(Task.FromResult<string?>(null));
        }

        public void DismissFirst() => _firstSelection.TrySetResult(null);
        public void DismissSecond() => _secondSelection.TrySetResult(null);
    }

    private sealed class DelayedFolderPicker : IMarkdownFolderPicker
    {
        private readonly TaskCompletionSource<string?> _firstSelection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<string?> _secondSelection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CalledAgain { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public FolderPickerOperation? FirstOperation { get; private set; }
        public int CallCount => Volatile.Read(ref _calls);
        public void CompleteFirst(string folder) => _firstSelection.TrySetResult(folder);
        public void CompleteSecond(string folder) => _secondSelection.TrySetResult(folder);
        public void FailFirst(Exception error) => _firstSelection.TrySetException(error);
        public FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            if (call == 1)
                cancellationToken.Register(() => FirstCancelled.TrySetResult());
            var selection = call switch
            {
                1 => SetCalled(Called, _firstSelection.Task),
                _ => SetCalled(CalledAgain, _secondSelection.Task)
            };
            var operation = new FolderPickerOperation(selection);
            if (call == 1) FirstOperation = operation;
            return operation;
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

    private sealed class HeldReconciliationScanner : IMarkdownSourceScanner
    {
        private readonly MarkdownSourceScanner _inner = new();
        private int _hold;
        private MarkdownScanResult? _heldResult;
        public TaskCompletionSource ScanEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseScans { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void HoldNextScans(MarkdownScanResult? result = null)
        {
            _heldResult = result;
            Volatile.Write(ref _hold, 1);
        }

        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            var scan = await _inner.ScanAsync(root, CancellationToken.None, inspectedEntries);
            if (Volatile.Read(ref _hold) != 0)
            {
                ScanEntered.TrySetResult();
                await ReleaseScans.Task;
                if (_heldResult is { } held) return held with { SourcePath = Path.GetFullPath(root) };
            }
            return scan;
        }
    }

    private sealed class IndexCompletionSignal
    {
        private TaskCompletionSource? _next;
        public TaskCompletionSource Arm()
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (Interlocked.CompareExchange(ref _next, completion, null) is not null)
                throw new InvalidOperationException("An index completion observation is already armed.");
            Completed = completion;
            return completion;
        }
        public void Complete() => Interlocked.Exchange(ref _next, null)?.TrySetResult();
        public TaskCompletionSource Completed { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class SignalingSourceIndexer(ISourceIndexer inner, IndexCompletionSignal signal) : ISourceIndexer
    {
        public async Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken)
        {
            try { await inner.IndexCompleteSourceAsync(workspaceId, sourceId, scan, cancellationToken); }
            finally { signal.Complete(); }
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
        public void Retire() => inner.Retire();
        public ValueTask StopAndDrainSourceAsync(string sourceId)
        {
            if (sourceId == failingSourceId && factory.ShouldFail(sourceId))
                return ValueTask.FromException(new IOException("synthetic drain failure"));
            return inner.StopAndDrainSourceAsync(sourceId);
        }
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

    private static object? ExecuteSnapshotScalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private sealed class DrainBarrierWorkspaceResources(IWorkspaceResources inner, TaskCompletionSource drainStarted,
        TaskCompletionSource releaseDrain) : IWorkspaceResources
    {
        public IWorkspaceSession Session => inner.Session;
        public IReadOnlyCollection<string> UnavailableSourceIds => inner.UnavailableSourceIds;
        public bool IsDisposed => inner.IsDisposed;
        public ISourceReconciler? GetReconciler(string sourceId) => inner.GetReconciler(sourceId);
        public bool TryAddReconciler(SourceGrant grant) => inner.TryAddReconciler(grant);
        public void Retire() => inner.Retire();
        public ValueTask StopAndDrainSourceAsync(string sourceId) => new(StopAndDrainAsync(sourceId));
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

    private static void SelectCandidate(TreeView tree, SourceBrowserViewModel browser, MarkdownDocumentCandidate candidate)
    {
        static SourceBrowserTreeNode? Find(IEnumerable<SourceBrowserTreeNode> nodes, MarkdownDocumentCandidate target)
        {
            foreach (var node in nodes)
            {
                if (ReferenceEquals(node.Candidate, target)) return node;
                var child = Find(node.Children, target);
                if (child is not null) return child;
            }
            return null;
        }
        var node = Find(browser.TreeRoots, candidate);
        Assert.NotNull(node);
        tree.SelectedItem = node;
    }
}
