using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class NotesDesktopEntryHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DockKeepsPrimaryContextWideAndPreservesNotesDraftOnCompactClose()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var primary = window.FindControl<Grid>("PrimaryContent")!;
        var dock = window.FindControl<Grid>("DockedPanel")!;
        var divider = window.FindControl<GridSplitter>("PanelDivider")!;
        var notesToggle = window.FindControl<Button>("NotesToggle")!;
        var close = window.FindControl<Button>("CloseNotesPanel")!;
        var view = window.FindControl<NotesView>("NotesView")!;
        try
        {
            window.Width = 1280;
            window.Height = 720;
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.Path);
            Layout(window);
            Assert.True(primary.IsEffectivelyVisible && !dock.IsEffectivelyVisible);
            PressEnter(window, notesToggle);
            Layout(window);
            Assert.True(primary.IsEffectivelyVisible && dock.IsEffectivelyVisible && divider.IsEffectivelyVisible);
            Assert.True(primary.Bounds.Right <= dock.Bounds.Left);
            Assert.InRange(dock.Bounds.Width, 360, 560);
            PressEnter(window, view.FindControl<Button>("NotesNewButton")!);
            var editor = view.FindControl<TextBox>("NotesEditor")!;
            editor.Text = "preserved synthetic draft";
            Dispatcher.UIThread.RunJobs();
            Assert.True(shell.Notes!.HasUnsavedChanges);

            window.Width = 560;
            window.Height = 400;
            Layout(window);
            Assert.False(primary.IsEffectivelyVisible);
            Assert.True(dock.IsEffectivelyVisible);
            Assert.False(divider.IsEffectivelyVisible);
            Assert.InRange(dock.Bounds.Width, 526, 530);
            Assert.Equal("preserved synthetic draft", editor.Text);
            Assert.True(close.IsEffectivelyVisible);
            PressEnter(window, close);
            Layout(window);
            Assert.True(primary.IsEffectivelyVisible && !dock.IsEffectivelyVisible);
            Assert.True(shell.Notes.HasUnsavedChanges);
            PressEnter(window, notesToggle);
            Layout(window);
            Assert.Equal("preserved synthetic draft", editor.Text);
            await ExecuteButtonAsync(view.FindControl<Button>("NotesDiscardButton")!);
            Assert.False(shell.Notes.HasUnsavedChanges);
            PressEnter(window, close);
            Layout(window);
            Assert.True(primary.IsEffectivelyVisible && !dock.IsEffectivelyVisible);
        }
        finally
        {
            window.ApproveClose();
            window.Close();
            if (shell.Presentation.CaptureOwner().Resources is { } resources) await resources.DisposeAsync();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ProductionWindowBlocksWorkspaceSwitchUntilDirtyNotesAreSavedOrExplicitlyDiscarded()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspaceA = Path.Combine(root.Path, "workspace-a");
        var workspaceB = Path.Combine(root.Path, "workspace-b");
        await SeedWorkspaceAsync(workspaceA, "saved only in A");
        await SeedWorkspaceAsync(workspaceB, "saved only in B");

        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        window.Width = 900;
        window.Height = 640;
        try
        {
            window.Show();
            Layout(window);
            var shell = window.ViewModel!;
            var workspace = shell.Workspace;
            var notes = shell.Notes!;
            var workspaceView = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
            var recent = workspaceView.FindControl<ComboBox>("RecentWorkspaceSelector")!;
            var openRecent = workspaceView.FindControl<Button>("OpenRecentWorkspaceButton")!;
            var notesView = window.FindControl<NotesView>("NotesView")!;
            var list = notesView.FindControl<ListBox>("NotesList")!;
            var editor = notesView.FindControl<TextBox>("NotesEditor")!;
            var refresh = notesView.FindControl<Button>("NotesRefreshButton")!;
            var createNote = notesView.FindControl<Button>("NotesNewButton")!;
            var saveNote = notesView.FindControl<Button>("NotesSaveButton")!;
            var exportNote = notesView.FindControl<Button>("NotesExportButton")!;
            var discardNote = notesView.FindControl<Button>("NotesDiscardButton")!;
            var notesStatus = notesView.FindControl<TextBlock>("NotesStatus")!;

            // Open both synthetic roots once so the visible recent-workspace path can perform A -> B.
            await workspace.OpenWorkspaceAsync(workspaceA);
            await workspace.OpenWorkspaceAsync(workspaceB);
            await OpenRecentWorkspaceAsync(recent, openRecent, workspace, workspaceA);

            var notesToggle = window.FindControl<Button>("NotesToggle")!;
            PressEnter(window, notesToggle);
            Layout(window);
            var notesPanel = window.FindControl<Border>("NotesPanel")!;
            Assert.True(notesPanel.IsVisible);

            await ExecuteButtonAsync(refresh);
            Assert.Equal("saved only in A", Assert.Single(notes.Notes).Content);
            Assert.Same(notes.Notes, list.ItemsSource);

            list.SelectedItem = Assert.Single(notes.Notes);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Same(notes.Notes.Single(), notes.SelectedNote);
            Assert.Equal("saved only in A", notes.EditorText);
            Assert.True(notes.CanEdit);

            // Edit through the bound editor and keep the dirty state live while switching through the real recent button.
            editor.Text = "unsaved A editor text";
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.True(notes.HasUnsavedChanges);
            Assert.Equal("unsaved A editor text", notes.EditorText);
            Assert.False(exportNote.IsEnabled);
            Assert.Same(notes.Notes.Single(), notes.SelectedNote);
            await ExecuteButtonAsync(refresh);
            Assert.True(notes.HasUnsavedChanges);
            Assert.Equal("unsaved A editor text", notes.EditorText);
            Assert.Same(notes.Notes.Single(), notes.SelectedNote);

            SelectRecentWorkspace(recent, workspace, workspaceB);
            await ExecuteButtonAsync(openRecent);
            Assert.Equal(Path.GetFullPath(workspaceA), workspace.WorkspacePath);
            Assert.Equal("saved only in A", Assert.Single(notes.Notes).Content);
            Assert.Same(notes.Notes.Single(), notes.SelectedNote);
            Assert.Equal("unsaved A editor text", notes.EditorText);
            Assert.True(notes.HasUnsavedChanges);
            Assert.Contains("Speichern", notes.Status, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(notes.Status, notesStatus.Text);
            var languageToggle = window.FindControl<Button>("LanguageButton")!;
            await ExecuteButtonAsync(languageToggle);
            Assert.Contains("Save", notesStatus.Text, StringComparison.OrdinalIgnoreCase);
            await ExecuteButtonAsync(languageToggle);
            Assert.Contains("Speichern", notesStatus.Text, StringComparison.OrdinalIgnoreCase);

            // Saving is an explicit user action; it clears the guard and allows the recent-workspace entry.
            await ExecuteButtonAsync(saveNote);
            Assert.False(notes.HasUnsavedChanges);
            Assert.True(exportNote.IsEnabled);
            Assert.Equal("unsaved A editor text", Assert.Single(notes.Notes).Content);
            await OpenRecentWorkspaceAsync(recent, openRecent, workspace, workspaceB);
            Assert.Equal(Path.GetFullPath(workspaceB), workspace.WorkspacePath);
            Assert.Empty(notes.Notes);
            Assert.Null(notes.SelectedNote);
            Assert.Null(list.SelectedItem);
            Assert.Empty(notes.EditorText);
            Assert.False(notes.IsDraft);
            Assert.False(notes.HasUnsavedChanges);
            Assert.Equal(notes.Copy.ListNotLoaded, notes.ListRefreshStatus);
            Assert.Empty(list.Items.Cast<object>());

            // B remains isolated after the explicit refresh; then exercise a new unsaved A draft through the actual editor.
            await ExecuteButtonAsync(refresh);
            Assert.Equal("saved only in B", Assert.Single(notes.Notes).Content);
            Assert.Same(notes.Notes, list.ItemsSource);
            Assert.Null(notes.SelectedNote);
            Assert.Null(list.SelectedItem);
            Assert.Empty(notes.EditorText);
            Assert.DoesNotContain(notes.Notes, note => note.Content.Contains("workspace A", StringComparison.Ordinal));
            Assert.DoesNotContain(notes.Notes, note => note.Content.Contains("unsaved A", StringComparison.Ordinal));

            await OpenRecentWorkspaceAsync(recent, openRecent, workspace, workspaceA);
            Assert.Empty(notes.Notes);
            Assert.Empty(notes.EditorText);
            await ExecuteButtonAsync(refresh);
            Assert.Equal("unsaved A editor text", Assert.Single(notes.Notes).Content);
            PressEnter(window, createNote);
            Layout(window);
            editor.Text = "unsaved A new-note draft";
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.True(notes.IsDraft);
            Assert.True(notes.HasUnsavedChanges);
            Assert.Equal("unsaved A new-note draft", notes.EditorText);

            var pickerCalls = 0;
            using var pickerHandler = workspace.PickFolder.RegisterHandler(context =>
            {
                pickerCalls++;
                context.SetOutput(new FolderPickerOperation(Task.FromResult<string?>(workspaceB)));
            });
            await ExecuteButtonAsync(workspaceView.FindControl<Button>("OpenWorkspaceButton")!);
            Assert.Equal(0, pickerCalls);
            Assert.Equal(Path.GetFullPath(workspaceA), workspace.WorkspacePath);
            Assert.Equal("unsaved A new-note draft", notes.EditorText);
            Assert.True(notes.IsDraft);
            Assert.True(notes.HasUnsavedChanges);
            Assert.Contains("verwerfen", notes.Status, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(notes.Status, notesStatus.Text);
            Assert.Equal("unsaved A editor text", Assert.Single(notes.Notes).Content);

            await ExecuteButtonAsync(discardNote);
            Assert.False(notes.HasUnsavedChanges);
            Assert.Empty(notes.EditorText);
            await ExecuteButtonAsync(workspaceView.FindControl<Button>("OpenWorkspaceButton")!);
            Assert.Equal(1, pickerCalls);
            Assert.Empty(notes.Notes);
            Assert.Null(notes.SelectedNote);
            Assert.Null(list.SelectedItem);
            Assert.Empty(notes.EditorText);
            Assert.False(notes.IsDraft);
            Assert.False(notes.HasUnsavedChanges);
            Assert.Empty(list.Items.Cast<object>());
            await ExecuteButtonAsync(refresh);
            Assert.Equal("saved only in B", Assert.Single(notes.Notes).Content);
            Assert.Null(notes.SelectedNote);
            Assert.Empty(notes.EditorText);
            Assert.DoesNotContain(notes.Notes, note => note.Content.Contains("workspace A", StringComparison.Ordinal));
            Assert.DoesNotContain(notes.Notes, note => note.Content.Contains("unsaved A", StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RealPanelButtonsAreMutuallyExclusiveAndOpeningNotesCancelsTheSyntheticProviderOperation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var modules = WorkspaceViewModelFixture.Create();
        var dispatcher = new AvaloniaUiDispatcher();
        var notes = new NotesViewModel(new NoteOperations(), modules.Workspace.Presentation,
            modules.Workspace.Operations, dispatcher);
        var provider = new BlockingSyntheticProvider();
        var localProviders = new LocalModelProviderViewModel(new TextModelProviderCatalog([provider]));
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document,
            modules.SourceManager, localProviders, notes)
        {
            Width = 900,
            Height = 640
        };
        try
        {
            window.Show();
            Layout(window);
            var shell = window.ViewModel!;
            var notesToggle = window.FindControl<Button>("NotesToggle")!;
            var providersToggle = window.FindControl<Button>("LocalProviderToggle")!;
            var notesPanel = window.FindControl<Border>("NotesPanel")!;
            var providersPanel = window.FindControl<Border>("LocalProviderPanel")!;
            var providerView = window.FindControl<LocalModelProviderView>("LocalProviderView")!;

            PressEnter(window, notesToggle);
            Layout(window);
            Assert.True(shell.IsNotesPanelOpen);
            Assert.True(notesPanel.IsVisible);
            Assert.False(providersPanel.IsVisible);

            PressEnter(window, providersToggle);
            Layout(window);
            Assert.True(shell.IsLocalProviderPanelOpen);
            Assert.False(shell.IsNotesPanelOpen);
            Assert.True(providersPanel.IsVisible);
            Assert.False(notesPanel.IsVisible);
            Assert.True(providerView.IsVisible);

            localProviders.SelectedProviderId = provider.ProviderId;
            provider.BlockConnection = true;
            var checkConnection = providerView.FindControl<Button>("CheckConnectionButton")!;
            var operation = ExecuteButtonAsync(checkConnection);
            await provider.ConnectionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(localProviders.IsBusy);
            Assert.Equal(1, provider.ConnectionCalls);

            // Opening Notes through its real keyboard button closes the provider panel and cancels its active operation.
            PressEnter(window, notesToggle);
            Layout(window);
            await provider.ConnectionCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(shell.IsLocalProviderPanelOpen);
            Assert.True(shell.IsNotesPanelOpen);
            Assert.False(providersPanel.IsVisible);
            Assert.True(notesPanel.IsVisible);
            Assert.False(localProviders.IsBusy);
            Assert.Equal(LocalModelProviderPresentationState.Cancelled, localProviders.State);
            Assert.Equal(1, provider.ConnectionCalls);
            Assert.Equal(0, provider.ModelCalls + provider.StreamCalls);

            PressEnter(window, providersToggle);
            Layout(window);
            Assert.True(shell.IsLocalProviderPanelOpen);
            Assert.False(shell.IsNotesPanelOpen);
            Assert.True(providersPanel.IsVisible);
            Assert.False(notesPanel.IsVisible);
            Assert.Equal(1, provider.ConnectionCalls);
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
    public void ProductionWindowOpensTheNotesPanelFromTheMainView()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        try
        {
            window.Width = 560;
            window.Height = 400;
            window.Show();
            Layout(window);

            var toggle = window.FindControl<Button>("NotesToggle")!;
            var panel = window.FindControl<Border>("NotesPanel")!;
            var view = window.FindControl<NotesView>("NotesView")!;
            Assert.True(toggle.IsVisible);
            Assert.True(toggle.Bounds.Width > 0);
            Assert.True(toggle.Bounds.Height > 0);
            Assert.False(panel.IsVisible);
            Assert.Same(view.ViewModel, view.DataContext);
            Assert.Equal(view.ViewModel!.Copy.Heading, Assert.IsType<TextBlock>(toggle.Content).Text);

            PressEnter(window, toggle);
            Layout(window);
            Assert.True(panel.IsVisible);
            Assert.True(view.IsVisible);
            Assert.Equal("Kein Arbeitsbereich geöffnet.", view.FindControl<TextBlock>("NotesStatus")!.Text);
            Assert.True(view.FindControl<Button>("NotesNewButton")!.IsVisible);

            var setupEntry = window.FindControl<Button>("SetupEntryButton")!;
            var setupOverlay = window.FindControl<Border>("SetupOverlay")!;
            var setupClose = window.FindControl<Button>("SetupCloseButton")!;
            PressEnter(window, setupEntry);
            Layout(window);
            Assert.True(setupOverlay.IsVisible);
            Assert.False(panel.IsVisible);
            Assert.False(toggle.IsEffectivelyEnabled);

            PressEnter(window, setupClose);
            Layout(window);
            Assert.False(setupOverlay.IsVisible);
            Assert.True(toggle.IsEffectivelyEnabled);
            PressEnter(window, toggle);
            Layout(window);
            Assert.True(panel.IsVisible);
            Assert.True(view.FindControl<Button>("NotesExportButton")!.IsVisible);

            PressEnter(window, window.FindControl<Button>("LanguageButton")!);
            Assert.Equal("Notes", Assert.IsType<TextBlock>(toggle.Content).Text);
            PressEnter(window, window.FindControl<Button>("LanguageButton")!);
            Assert.Equal("Notizen", Assert.IsType<TextBlock>(toggle.Content).Text);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task NotesExportWaitsForExplicitDestinationAndLeavesExistingOrManagedFilesAlone()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspaceRoot = Path.Combine(root.Path, "workspace");
        var sourceRoot = Path.Combine(root.Path, "source");
        var outputRoot = Path.Combine(root.Path, "output");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(outputRoot);
        var managedSourceTarget = Path.Combine(sourceRoot, "managed-source.md");
        const string sourceContent = "preserve known managed source";
        await File.WriteAllTextAsync(managedSourceTarget, sourceContent);
        const string noteContent = "# synthetic export\n\nUnicode: Grüße 世界\n";
        await SeedWorkspaceAsync(workspaceRoot, noteContent);
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspaceRoot, CancellationToken.None);
        var store = await WorkspaceStore.OpenAsync(workspaceRoot, identity.Id);
        await store.GrantSourceAsync(Guid.NewGuid().ToString("N"), sourceRoot);

        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        window.Width = 900;
        window.Height = 640;
        var view = window.FindControl<NotesView>("NotesView")!;
        var picker = new SyntheticMarkdownNoteSaveFilePicker();
        view.SavePickerFactory = _ => picker;
        try
        {
            window.Show();
            Layout(window);
            var workspace = window.ViewModel!.Workspace;
            await workspace.OpenWorkspaceAsync(workspaceRoot);
            PressEnter(window, window.FindControl<Button>("NotesToggle")!);
            Layout(window);
            var export = view.FindControl<Button>("NotesExportButton")!;
            var notes = window.ViewModel.Notes!;
            Assert.False(export.IsEnabled);
            Assert.Equal(0, picker.Calls);

            await ExecuteButtonAsync(view.FindControl<Button>("NotesRefreshButton")!);
            view.FindControl<ListBox>("NotesList")!.SelectedItem = Assert.Single(notes.Notes);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.True(export.IsEnabled);

            var cancelledPath = Path.Combine(outputRoot, "cancelled.md");
            picker.Enqueue(null);
            await ExecuteButtonAsync(export);
            Assert.False(File.Exists(cancelledPath));
            Assert.Empty(Directory.GetFiles(outputRoot));
            Assert.Equal(notes.Copy.ExportCancelled, view.FindControl<TextBlock>("NotesStatus")!.Text);
            Assert.Equal(1, picker.Calls);

            var destination = Path.Combine(outputRoot, "selected.md");
            picker.Enqueue(destination);
            await ExecuteButtonAsync(export);
            Assert.Equal(noteContent, await File.ReadAllTextAsync(destination, new System.Text.UTF8Encoding(false, true)));
            Assert.Equal(notes.Copy.Exported, view.FindControl<TextBlock>("NotesStatus")!.Text);

            var existing = Path.Combine(outputRoot, "existing.md");
            const string preserved = "leave this synthetic destination untouched";
            await File.WriteAllTextAsync(existing, preserved);
            picker.Enqueue(existing);
            await ExecuteButtonAsync(export);
            Assert.Equal(preserved, await File.ReadAllTextAsync(existing));
            Assert.Equal(notes.Copy.ExportDestinationExists, view.FindControl<TextBlock>("NotesStatus")!.Text);

            picker.Enqueue(managedSourceTarget);
            await ExecuteButtonAsync(export);
            Assert.Equal(sourceContent, await File.ReadAllTextAsync(managedSourceTarget));
            Assert.Equal(notes.Copy.ExportDestinationNotAllowed, view.FindControl<TextBlock>("NotesStatus")!.Text);
            Assert.Equal(4, picker.Calls);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var resources = window.ViewModel!.Presentation.CaptureOwner().Resources;
            if (resources is not null) await resources.DisposeAsync();
        }
    }

    private static void Layout(Window window)
    {
        var size = new Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Rect(0, 0, size.Width, size.Height));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
    }

    private static void PressEnter(Window window, Button button)
    {
        Layout(window);
        Assert.True(button.Focus(NavigationMethod.Tab, KeyModifiers.None));
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private static async Task OpenRecentWorkspaceAsync(ComboBox recent, Button openRecent,
        WorkspaceViewModel workspace, string root)
    {
        SelectRecentWorkspace(recent, workspace, root);
        await ExecuteButtonAsync(openRecent);
        Assert.Equal(Path.GetFullPath(root), workspace.WorkspacePath);
    }

    private static void SelectRecentWorkspace(ComboBox recent, WorkspaceViewModel workspace, string root)
    {
        recent.SelectedItem = Assert.Single(workspace.RecentWorkspaces, item =>
            string.Equals(item.Root, Path.GetFullPath(root), StringComparison.Ordinal));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Same(recent.SelectedItem, workspace.SelectedRecentWorkspace);
    }

    private static Task<Unit> ExecuteButtonAsync(Button button)
    {
        var command = Assert.IsType<ReactiveCommand<Unit, Unit>>(button.Command);
        Assert.True(button.IsEnabled);
        return command.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task SeedWorkspaceAsync(string path, string noteContent)
    {
        Directory.CreateDirectory(path);
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(path, CancellationToken.None);
        var store = await WorkspaceStore.OpenAsync(path, identity.Id);
        await store.CreateNoteAsync(WorkspaceNote.Create(noteContent), CancellationToken.None);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }

    private sealed class SyntheticMarkdownNoteSaveFilePicker : IMarkdownNoteSaveFilePicker
    {
        private readonly Queue<string?> _selections = new();
        public int Calls { get; private set; }
        public void Enqueue(string? selection) => _selections.Enqueue(selection);

        public MarkdownNoteFilePickerOperation PickFileAsync(string title, CancellationToken cancellationToken)
        {
            Assert.NotEmpty(title);
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return new MarkdownNoteFilePickerOperation(Task.FromResult(_selections.Dequeue()));
        }
    }

    private sealed class BlockingSyntheticProvider : ITextModelProvider
    {
        private readonly TaskCompletionSource _releaseConnection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string ProviderId => "synthetic-headless";
        public bool BlockConnection { get; set; }
        public int ConnectionCalls { get; private set; }
        public int ModelCalls { get; private set; }
        public int StreamCalls { get; private set; }
        public TaskCompletionSource ConnectionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ConnectionCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectionCalls++;
            if (BlockConnection)
            {
                ConnectionStarted.TrySetResult();
                try { await _releaseConnection.Task.WaitAsync(cancellationToken); }
                catch (OperationCanceledException)
                {
                    ConnectionCancelled.TrySetResult();
                    throw;
                }
            }
            return new TextModelProviderStatus(true, 1);
        }

        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ModelCalls++;
            return Task.FromResult<IReadOnlyList<TextModel>>([]);
        }

        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StreamCalls++;
            await Task.CompletedTask;
            yield break;
        }
    }
}
