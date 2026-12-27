using Microsoft.Extensions.DependencyInjection;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class ResearchExperimentsPanelHeadlessTests
{
    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DesktopEntryBindsOnlyTheCurrentWorkspaceAndDropsDraftsOnAdoption()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var a = root.CreateSubdirectory("a").FullName;
        var b = root.CreateSubdirectory("b").FullName;
        var toggle = window.FindControl<Button>("ResearchToggle")!;
        var host = window.FindControl<ContentControl>("ResearchHost")!;
        try
        {
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Show();
            Assert.False(toggle.IsVisible);
            await shell.Workspace.OpenWorkspaceAsync(a);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Forschung", toggle.Content);
            Assert.Equal("Forschungsexperimente", Avalonia.Automation.AutomationProperties.GetName(toggle));
            Assert.True(toggle.Focus(NavigationMethod.Tab));
            Assert.True(toggle.TranslatePoint(new Point(toggle.Bounds.Width, 0), window)!.Value.X <= window.MinWidth);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await WaitForAsync(() => shell.Research?.CanCreate == true);
            var view = Assert.IsType<ResearchExperimentsView>(host.Content);
            var editor = Assert.IsType<ResearchExperimentsViewModel>(view.DataContext);
            Click(window, window.FindControl<Button>("LanguageButton")!);
            Assert.Equal("Research experiments", Avalonia.Automation.AutomationProperties.GetName(toggle));
            Assert.Equal("Research", toggle.Content);
            Assert.Equal(Avalonia.Automation.AutomationProperties.GetName(toggle), editor.Copy.Heading);

            EnterValidDraft(editor);
            view.FindControl<TextBox>("ResearchExperimentQuestionInput")!.Text = "Only A";
            var created = WaitForCommandFinish(editor.CreateCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentCreateButton")!);
            await created;
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            view.FindControl<TextBox>("ResearchExperimentQuestionDraft")!.Text = "Saved A";
            await WaitForAsync(() => editor.CanSaveQuestion);
            var saved = WaitForCommandFinish(editor.SaveQuestionCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentSaveQuestionButton")!);
            await saved;
            Click(window, view.FindControl<Button>("ResearchExperimentPrepareExportButton")!);
            await WaitForAsync(() => editor.ExportText.Contains("Saved A", StringComparison.Ordinal));
            editor.NewQuestion = "Draft A";
            editor.QuestionDraft = "Edit A";

            await shell.Workspace.OpenWorkspaceAsync(b);
            Assert.Null(host.Content);
            Assert.False(editor.IsActive);
            Assert.Empty(editor.ExportText);
            Click(window, toggle);
            await WaitForAsync(() => shell.Research?.CanCreate == true);
            var other = shell.Research!;
            Assert.Empty(other.Experiments);
            Assert.Empty(other.NewQuestion);
            Assert.Empty(other.QuestionDraft);
            Assert.Empty(other.ExportText);
            other.NewQuestion = "Draft B";

            await shell.Workspace.OpenWorkspaceAsync(a);
            Assert.False(other.IsActive);
            Assert.Null(host.Content);
            Click(window, toggle);
            await WaitForAsync(() => shell.Research?.CanCreate == true);
            var reopened = shell.Research!;
            Assert.Equal("Saved A", Assert.Single(reopened.Experiments).Question);
            Assert.Empty(reopened.NewQuestion);
            Assert.Empty(reopened.ExportText);
            Click(window, toggle);
            Assert.Null(host.Content);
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
    public async Task BoundKindFilterSeparatesKindsAndClearsHiddenSelectionAcrossRefreshAndLocaleChanges()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var experiments = new[]
        {
            Create(ResearchExperimentKind.Example, "Example row"),
            Create(ResearchExperimentKind.Simulation, "Simulation row"),
            Create(ResearchExperimentKind.Measurement, "Measurement row")
        };
        var store = new WritableResearchStore(id.Value);
        foreach (var experiment in experiments) await store.CreateResearchExperimentAsync(experiment);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand);
        window.Show();
        await loaded;
        try
        {
            var filter = view.FindControl<ComboBox>("ResearchExperimentKindFilterInput")!;
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Assert.Equal("Filter experiments", filter.GetValue(Avalonia.Automation.AutomationProperties.NameProperty));
            Assert.Equal(3, store.CreateCalls);
            Assert.Equal(3, list.ItemCount);

            Click(window, await FindListItemAsync(window, list, 0));
            vm.QuestionDraft = "unsaved example draft";
            await WaitForAsync(() => vm.CanPrepareExport);
            var preparedExport = WaitForCommandFinish(vm.PrepareExportCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentPrepareExportButton")!);
            await preparedExport;
            Assert.Contains("Example row", vm.ExportText);

            filter.SelectedIndex = 1;
            Assert.Equal(["Example row"], list.Items.Cast<ResearchExperimentListItem>().Select(row => row.Question));
            Assert.Equal("All", vm.AvailableKindFilters[0].Text);
            Assert.Same(vm.Experiments[0], vm.SelectedItem);
            Assert.Equal("unsaved example draft", vm.QuestionDraft);
            Assert.Contains("Example row", vm.ExportText);

            filter.SelectedIndex = 2;
            Assert.Equal(["Simulation row"], list.Items.Cast<ResearchExperimentListItem>().Select(row => row.Question));
            Assert.Null(vm.SelectedItem); // the old example is hidden; no replacement is selected
            Assert.False(vm.CanPrepareExport);
            Assert.False(vm.CanCopyExport);
            Assert.Equal(string.Empty, vm.QuestionDraft);
            Assert.Equal(string.Empty, vm.ExportText);

            filter.SelectedIndex = 3;
            Assert.Equal(["Measurement row"], list.Items.Cast<ResearchExperimentListItem>().Select(row => row.Question));
            filter.SelectedIndex = 0;
            Assert.Equal(3, list.ItemCount);

            filter.SelectedIndex = 2;
            var refresh = WaitForCommandFinish(vm.RefreshCommand);
            view.FindControl<Button>("ResearchExperimentsRefreshButton")!.Command!.Execute(null);
            await refresh;
            Assert.Equal(ResearchExperimentKind.Simulation, vm.KindFilter);
            Assert.Equal("Simulation row", vm.SelectedItem!.Question);

            vm.NewKind = ResearchExperimentKind.Measurement;
            vm.ExportFormat = ResearchExperimentExportFormat.JsonWithRawObservations;
            vm.Language = UiLanguage.Deutsch;
            Assert.Equal(ResearchExperimentKind.Simulation, vm.KindFilter);
            Assert.Equal(2, filter.SelectedIndex);
            Assert.Equal(ResearchExperimentKind.Measurement, vm.NewKind);
            Assert.Equal(ResearchExperimentExportFormat.JsonWithRawObservations, vm.ExportFormat);
            Assert.Equal("Simulation", vm.SelectedKindFilter!.Text);
            Assert.Equal("Experimente filtern", filter.GetValue(Avalonia.Automation.AutomationProperties.NameProperty));
            Assert.Equal("Alle", vm.AvailableKindFilters[0].Text);
            vm.Language = UiLanguage.English;
            Assert.Equal("Filter experiments", filter.GetValue(Avalonia.Automation.AutomationProperties.NameProperty));

            window.Content = null;
            await WaitForAsync(() => !vm.IsActive);
            window.Content = view;
            await WaitForAsync(() => vm.IsActive && !vm.IsBusy && vm.Experiments.Count == 3);
            Assert.Null(vm.KindFilter);
            Assert.Equal(3, list.ItemCount);
            Assert.Equal(3, store.CreateCalls);
            Assert.Equal(ResearchExperimentKind.Example, vm.Experiments[0].Experiment.Kind);
            Assert.Equal(ResearchExperimentKind.Simulation, vm.Experiments[1].Experiment.Kind);
            Assert.Equal(ResearchExperimentKind.Measurement, vm.Experiments[2].Experiment.Kind);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task NoMatchFilterStatusIsDistinctFromAnEmptyWorkspaceAndLocalized()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var vm = new ResearchExperimentsViewModel(id,
            new FakeResearchStore(id.Value, [Create(ResearchExperimentKind.Example, "Only example")]), UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        window.Show();
        await WaitForAsync(() => !vm.IsBusy && vm.Experiments.Count == 1);
        try
        {
            var filter = view.FindControl<ComboBox>("ResearchExperimentKindFilterInput")!;
            var status = view.FindControl<TextBlock>("ResearchExperimentsStatus")!;
            filter.SelectedIndex = 2;
            Assert.Empty(vm.VisibleExperiments);
            Assert.Equal(vm.Copy.FilterNoMatches, status.Text);
            Assert.NotEqual(vm.Copy.Empty, status.Text);
            vm.Language = UiLanguage.Deutsch;
            Assert.Equal("Keine Experimente entsprechen diesem Filter.", status.Text);
            filter.SelectedIndex = 0;
            Assert.Equal(vm.Copy.Ready, status.Text);
        }
        finally { window.Close(); }

        var emptyId = WorkspaceId.Create();
        var emptyVm = new ResearchExperimentsViewModel(emptyId,
            new FakeResearchStore(emptyId.Value, []), UiLanguage.English);
        var emptyView = new ResearchExperimentsView { DataContext = emptyVm };
        var emptyWindow = new Window { Content = emptyView, Width = 900, Height = 900 };
        emptyWindow.Show();
        await WaitForAsync(() => !emptyVm.IsBusy && emptyVm.Experiments.Count == 0);
        try
        {
            Assert.Equal(emptyVm.Copy.Empty, emptyView.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
        }
        finally { emptyWindow.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RawObservationDraftCannotOverwriteAValueReturnedByAnotherFieldSave()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var created = Create(ResearchExperimentKind.Measurement, "stale raw draft");
        Assert.True(ResearchExperiment.TryRestore(created.Id, created.Kind, created.Question, created.Setup,
            created.SoftwareVersion, created.DataVersion, created.ReproductionSteps, created.SourceReferences,
            created.Measures, "observations A", out var original));
        await store.CreateResearchExperimentAsync(original!);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            vm.SelectedItem = vm.Experiments.Single();
            var rawEditor = view.FindControl<TextBox>("ResearchExperimentRawObservationsDraft")!;
            rawEditor.Text = "draft X";
            var setupEditor = view.FindControl<TextBox>("ResearchExperimentSetupDraft")!;
            setupEditor.Text = "setup changed";
            var setupSave = view.FindControl<Button>("ResearchExperimentSaveSetupButton")!;
            store.Update = (experimentId, setup) =>
            {
                Assert.Equal(original!.Id, experimentId);
                Assert.Equal("setup changed", setup);
                Assert.True(ResearchExperiment.TryRestore(original.Id, original.Kind, original.Question, setup,
                    original.SoftwareVersion, original.DataVersion, original.ReproductionSteps,
                    original.SourceReferences, original.Measures, "observations B", out var updated));
                store.Replace(updated!);
                return Task.FromResult(updated);
            };
            var completed = WaitForCommandFinish(vm.SaveSetupCommand);
            Click(window, setupSave); await completed;

            Assert.Equal("observations B", vm.SelectedExperiment!.RawObservations);
            Assert.Equal("draft X", rawEditor.Text);
            Assert.False(vm.CanSaveRawObservations);
            Assert.False(view.FindControl<Button>("ResearchExperimentSaveRawObservationsButton")!.IsEnabled);
            Assert.Equal(vm.Copy.RawObservationsConflict, vm.RawObservationsStatus);

            var refreshDone = WaitForCommandFinish(vm.RefreshCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentsRefreshButton")!);
            await refreshDone;
            Assert.Equal("observations B", vm.SelectedExperiment!.RawObservations);
            Assert.Equal("observations B", rawEditor.Text);
            Assert.Equal(string.Empty, vm.RawObservationsStatus);
            Assert.False(vm.CanSaveRawObservations);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task UnchangedRawObservationBaselineRemainsEditableAfterSetupSave()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var created = Create(ResearchExperimentKind.Measurement, "unchanged raw baseline");
        Assert.True(ResearchExperiment.TryRestore(created.Id, created.Kind, created.Question, created.Setup,
            created.SoftwareVersion, created.DataVersion, created.ReproductionSteps, created.SourceReferences,
            created.Measures, "observations A", out var original));
        await store.CreateResearchExperimentAsync(original!);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            vm.SelectedItem = vm.Experiments.Single();
            var rawEditor = view.FindControl<TextBox>("ResearchExperimentRawObservationsDraft")!;
            rawEditor.Text = "draft X";
            var setupEditor = view.FindControl<TextBox>("ResearchExperimentSetupDraft")!;
            setupEditor.Text = "setup changed";
            store.Update = (_, setup) =>
            {
                Assert.True(ResearchExperiment.TryRestore(original!.Id, original.Kind, original.Question, setup,
                    original.SoftwareVersion, original.DataVersion, original.ReproductionSteps,
                    original.SourceReferences, original.Measures, "observations A", out var updated));
                return Task.FromResult(updated);
            };
            var setupDone = WaitForCommandFinish(vm.SaveSetupCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentSaveSetupButton")!); await setupDone;

            Assert.Equal("observations A", vm.SelectedExperiment!.RawObservations);
            Assert.Equal("draft X", rawEditor.Text);
            Assert.True(vm.CanSaveRawObservations);
            string? expectedRaw = null;
            ResearchExperiment? savedRaw = null;
            store.RawObservationsUpdate = (experimentId, expected, text) =>
            {
                Assert.Equal(original!.Id, experimentId);
                expectedRaw = expected;
                Assert.True(ResearchExperiment.TryRestore(original.Id, original.Kind, original.Question,
                    vm.SelectedExperiment.Setup, original.SoftwareVersion, original.DataVersion,
                    original.ReproductionSteps, original.SourceReferences, original.Measures, text, out var updated));
                savedRaw = updated;
                return Task.FromResult(savedRaw);
            };
            var rawDone = WaitForCommandFinish(vm.SaveRawObservationsCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentSaveRawObservationsButton")!); await rawDone;
            Assert.Equal("observations A", expectedRaw);
            Assert.Equal("draft X", savedRaw?.RawObservations);
            Assert.Equal("draft X", vm.SelectedExperiment?.RawObservations);
            Assert.Equal(vm.Copy.RawObservationsSaved, vm.RawObservationsStatus);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateRawObservationOutcomesAfterAtoBtoASelectionDoNotReplaceDraftOrStatus()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Example, "roundtrip A");
        var second = Create(ResearchExperimentKind.Simulation, "roundtrip B");
        await store.CreateResearchExperimentAsync(first);
        await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            var rowA = vm.Experiments.Single(item => item.Experiment.Id == first.Id);
            var rowB = vm.Experiments.Single(item => item.Experiment.Id == second.Id);
            vm.SelectedItem = rowA;
            var editor = view.FindControl<TextBox>("ResearchExperimentRawObservationsDraft")!;
            var save = view.FindControl<Button>("ResearchExperimentSaveRawObservationsButton")!;
            var lateSuccess = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.RawObservationsUpdate = (_, expected, text) =>
            {
                Assert.Equal(string.Empty, expected);
                Assert.Equal("submitted before return", text);
                return lateSuccess.Task;
            };
            editor.Text = "submitted before return";
            await WaitForAsync(() => save.IsEnabled);
            var successfulCommand = WaitForCommandFinish(vm.SaveRawObservationsCommand);
            Click(window, save); await WaitForAsync(() => vm.IsBusy);
            vm.SelectedItem = rowB;
            vm.SelectedItem = rowA;
            editor.Text = "new draft after return";
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup,
                first.SoftwareVersion, first.DataVersion, first.ReproductionSteps, first.SourceReferences,
                first.Measures, "submitted before return", out var updated));
            lateSuccess.TrySetResult(updated);
            await successfulCommand;
            Assert.Equal("new draft after return", editor.Text);
            Assert.Equal(string.Empty, vm.RawObservationsStatus);
            Assert.Equal(string.Empty, vm.SelectedExperiment!.RawObservations);
            Assert.True(vm.CanSaveRawObservations);

            var lateFailure = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.RawObservationsUpdate = (_, _, _) => lateFailure.Task;
            editor.Text = "submitted before failed return";
            await WaitForAsync(() => save.IsEnabled);
            var failedCommand = WaitForCommandFinish(vm.SaveRawObservationsCommand);
            Click(window, save); await WaitForAsync(() => vm.IsBusy);
            vm.SelectedItem = rowB;
            vm.SelectedItem = rowA;
            editor.Text = "draft after failed return";
            lateFailure.TrySetException(new InvalidOperationException("synthetic delayed failure"));
            await failedCommand;
            Assert.Equal("draft after failed return", editor.Text);
            Assert.Equal(string.Empty, vm.RawObservationsStatus);
            Assert.True(vm.CanSaveRawObservations);

            var ownSave = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.RawObservationsUpdate = (_, expected, text) =>
            {
                Assert.Equal(string.Empty, expected);
                Assert.Equal("own save snapshot", text);
                return ownSave.Task;
            };
            editor.Text = "own save snapshot";
            await WaitForAsync(() => save.IsEnabled);
            var ownSaveCommand = WaitForCommandFinish(vm.SaveRawObservationsCommand);
            Click(window, save); await WaitForAsync(() => vm.IsBusy);
            editor.Text = "newer input while save is pending";
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup,
                first.SoftwareVersion, first.DataVersion, first.ReproductionSteps, first.SourceReferences,
                first.Measures, "own save snapshot", out var ownSaveResult));
            ownSave.TrySetResult(ownSaveResult);
            await ownSaveCommand;
            Assert.Equal("newer input while save is pending", editor.Text);
            Assert.Equal("own save snapshot", vm.SelectedExperiment!.RawObservations);
            Assert.Equal(string.Empty, vm.RawObservationsStatus);
            Assert.True(vm.CanSaveRawObservations);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RawObservationsRoundTripThroughTheExistingResearchPanelAndCanBeExplicitlyCleared()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N")));
        root.Create();
        var id = WorkspaceId.Create();
        try
        {
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            var original = Create(ResearchExperimentKind.Measurement, "raw observations panel");
            await store.CreateResearchExperimentAsync(original);
            Assert.Equal(string.Empty, (await store.GetResearchExperimentAsync(original.Id))!.RawObservations);
            var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
            var view = new ResearchExperimentsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 900 };
            var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
            try
            {
                Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
                var editor = view.FindControl<TextBox>("ResearchExperimentRawObservationsDraft")!;
                var save = view.FindControl<Button>("ResearchExperimentSaveRawObservationsButton")!;
                Assert.Contains("JSON (v1)", vm.Copy.RawObservationsExportNotice, StringComparison.Ordinal);
                Assert.False(save.IsEnabled);
                const string raw = "  first\r\n\tsecond  \n雪だるま ☃ — café 😀  ";
                editor.Text = raw;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(raw, editor.Text);
                Assert.True(save.IsEnabled);
                var completion = WaitForCommandFinish(vm.SaveRawObservationsCommand);
                Click(window, save); await completion;
                Assert.Equal(raw, (await store.GetResearchExperimentAsync(original.Id))!.RawObservations);
                Assert.Equal(vm.Copy.RawObservationsSaved,
                    view.FindControl<TextBlock>("ResearchExperimentRawObservationsStatus")!.Text);

                editor.Text = new string('x', ResearchExperiment.MaximumRawObservationsLength + 1);
                Dispatcher.UIThread.RunJobs();
                Assert.False(save.IsEnabled);
                Assert.Equal(raw, (await store.GetResearchExperimentAsync(original.Id))!.RawObservations);
                editor.Text = raw;
                Dispatcher.UIThread.RunJobs();
                editor.Text = string.Empty;
                Dispatcher.UIThread.RunJobs();
                Assert.True(save.IsEnabled);
                completion = WaitForCommandFinish(vm.SaveRawObservationsCommand);
                Click(window, save); await completion;
                Assert.Equal(string.Empty, (await store.GetResearchExperimentAsync(original.Id))!.RawObservations);
                Assert.Equal(original.Measures, (await store.GetResearchExperimentAsync(original.Id))!.Measures);

                editor.Text = raw;
                Dispatcher.UIThread.RunJobs();
                completion = WaitForCommandFinish(vm.SaveRawObservationsCommand);
                Click(window, save); await completion;
                var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
                var persisted = (await reopened.GetResearchExperimentAsync(original.Id))!;
                Assert.Equal(raw, persisted.RawObservations);
                Assert.Equal(ResearchExperimentMarkdown.Render(original), ResearchExperimentMarkdown.Render(persisted));
                Assert.Equal(ResearchExperimentJson.Export([original]), ResearchExperimentJson.Export([persisted]));
                Assert.Equal(ResearchExperimentCsv.Export([original]), ResearchExperimentCsv.Export([persisted]));
            }
            finally { window.Close(); }
        }
        finally { root.Delete(recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedRawObservationSaveDoesNotReplaceAnotherSelectionDraftOrStatus()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Example, "raw A");
        var second = Create(ResearchExperimentKind.Simulation, "raw B");
        await store.CreateResearchExperimentAsync(first);
        await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            vm.SelectedItem = vm.Experiments.Single(item => item.Experiment.Id == first.Id);
            var editor = view.FindControl<TextBox>("ResearchExperimentRawObservationsDraft")!;
            var save = view.FindControl<Button>("ResearchExperimentSaveRawObservationsButton")!;
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.RawObservationsUpdate = (_, expected, text) =>
            {
                Assert.Equal(string.Empty, expected);
                Assert.Equal("submitted A observations", text);
                return release.Task;
            };
            editor.Text = "submitted A observations";
            await WaitForAsync(() => save.IsEnabled);
            var finished = WaitForCommandFinish(vm.SaveRawObservationsCommand);
            Click(window, save);
            await WaitForAsync(() => vm.IsBusy);
            vm.SelectedItem = vm.Experiments.Single(item => item.Experiment.Id == second.Id);
            Assert.Equal(string.Empty, editor.Text);
            Assert.Equal(string.Empty, vm.RawObservationsStatus);
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup,
                first.SoftwareVersion, first.DataVersion, first.ReproductionSteps, first.SourceReferences,
                first.Measures, "submitted A observations", out var updated));
            release.TrySetResult(updated);
            await finished;
            Assert.Equal(second.Id, vm.SelectedExperiment!.Id);
            Assert.Equal(string.Empty, editor.Text);
            Assert.Equal(string.Empty, vm.RawObservationsStatus);
            Assert.Equal(string.Empty, vm.Experiments.Single(item => item.Experiment.Id == first.Id).Experiment.RawObservations);

            vm.SelectedItem = vm.Experiments.Single(item => item.Experiment.Id == first.Id);
            var lateRelease = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.RawObservationsUpdate = (_, expected, text) =>
            {
                Assert.Equal(string.Empty, expected);
                Assert.Equal("late after deactivation", text);
                return lateRelease.Task;
            };
            editor.Text = "late after deactivation";
            await WaitForAsync(() => save.IsEnabled);
            finished = WaitForCommandFinish(vm.SaveRawObservationsCommand);
            Click(window, save);
            await WaitForAsync(() => vm.IsBusy);
            window.Content = null;
            await WaitForAsync(() => !vm.IsActive);
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup,
                first.SoftwareVersion, first.DataVersion, first.ReproductionSteps, first.SourceReferences,
                first.Measures, "late after deactivation", out var lateUpdated));
            lateRelease.TrySetResult(lateUpdated);
            await finished;
            Assert.Equal(string.Empty, vm.Experiments.Single(item => item.Experiment.Id == first.Id).Experiment.RawObservations);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task AppendMeasureUsesItsOwnFieldsAndExplicitActionInGermanAndEnglish()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N")));
        root.Create();
        var id = WorkspaceId.Create();
        try
        {
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            var original = Create(ResearchExperimentKind.Measurement, "append a measure");
            await store.CreateResearchExperimentAsync(original);
            var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
            var view = new ResearchExperimentsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 900 };
            var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
            try
            {
                Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
                var existingEditor = view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!;
                existingEditor.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                var existingDraft = view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!;
                existingDraft.Text = "unrelated measure edit draft";
                var name = view.FindControl<TextBox>("ResearchExperimentAppendMeasureNameDraft")!;
                var value = view.FindControl<TextBox>("ResearchExperimentAppendMeasureValueDraft")!;
                var unit = view.FindControl<TextBox>("ResearchExperimentAppendMeasureUnitDraft")!;
                var save = view.FindControl<Button>("ResearchExperimentAppendMeasureButton")!;
                name.Text = "duration";
                value.Text = " 12.50 ";
                unit.Text = "";
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(original.Measures.Count, (await store.GetResearchExperimentAsync(original.Id))!.Measures.Count);
                Assert.True(save.IsEnabled);
                Assert.Equal("Add measure", save.Content);
                var completion = WaitForCommandFinish(vm.AppendMeasureCommand);
                Click(window, save); await completion;
                Assert.Equal(vm.Copy.AppendMeasureSaved, view.FindControl<TextBlock>("ResearchExperimentAppendMeasureStatus")!.Text);
                Assert.Equal("unrelated measure edit draft", existingDraft.Text);
                Assert.Equal(vm.Copy.MeasureConflict, vm.MeasureStatus);
                var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
                var persisted = (await reopened.GetResearchExperimentAsync(original.Id))!;
                Assert.Equal(original.Measures.Append(new ResearchExperimentMeasure("duration", " 12.50 ")).ToArray(), persisted.Measures);
                Assert.Empty(name.Text!);
                vm.Language = UiLanguage.Deutsch;
                Assert.Equal("Messgröße hinzufügen", view.FindControl<Button>("ResearchExperimentAppendMeasureButton")!.Content);
                Assert.Equal("Messgröße wurde angehängt.", view.FindControl<TextBlock>("ResearchExperimentAppendMeasureStatus")!.Text);
            }
            finally { window.Close(); }
        }
        finally { root.Delete(recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedAppendSuccessForPriorExperimentDoesNotReplaceNewSelectionDraftOrStatus()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Measurement, "append A");
        var second = Create(ResearchExperimentKind.Measurement, "append B");
        await store.CreateResearchExperimentAsync(first); await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureNameDraft")!.Text = "added A";
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureValueDraft")!.Text = "1";
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.MeasureAppend = (_, _, _) => release.Task;
            var save = WaitForCommandFinish(vm.AppendMeasureCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentAppendMeasureButton")!);
            await WaitForAsync(() => vm.IsBusy);
            Click(window, await FindListItemAsync(window, list, 1));
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureNameDraft")!.Text = "pending B";
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureValueDraft")!.Text = "2";
            Dispatcher.UIThread.RunJobs();
            release.SetResult(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup,
                first.SoftwareVersion, first.DataVersion, first.ReproductionSteps, first.SourceReferences,
                first.Measures.Append(new ResearchExperimentMeasure("added A", "1")), out var updated) ? updated : null);
            await save;
            Assert.Same(vm.Experiments[1], vm.SelectedItem);
            Assert.Equal("pending B", vm.AppendMeasureNameDraft);
            Assert.Equal("2", vm.AppendMeasureValueDraft);
            Assert.Empty(vm.AppendMeasureStatus);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedAppendRejectionForPriorExperimentDoesNotReplaceNewSelectionDraftOrStatus()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Measurement, "reject A");
        var second = Create(ResearchExperimentKind.Measurement, "reject B");
        await store.CreateResearchExperimentAsync(first); await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureNameDraft")!.Text = "added A";
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureValueDraft")!.Text = "1";
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.MeasureAppend = (_, _, _) => release.Task;
            var save = WaitForCommandFinish(vm.AppendMeasureCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentAppendMeasureButton")!);
            await WaitForAsync(() => vm.IsBusy);
            Click(window, await FindListItemAsync(window, list, 1));
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureNameDraft")!.Text = "pending B";
            view.FindControl<TextBox>("ResearchExperimentAppendMeasureValueDraft")!.Text = "2";
            Dispatcher.UIThread.RunJobs();
            release.SetResult(null);
            await save;
            Assert.Same(vm.Experiments[1], vm.SelectedItem);
            Assert.Equal("pending B", vm.AppendMeasureNameDraft);
            Assert.Equal("2", vm.AppendMeasureValueDraft);
            Assert.Empty(vm.AppendMeasureStatus);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task AppendRejectionKeepsTheDraftAndShowsLocalizedStatus()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var experiment = Create(ResearchExperimentKind.Measurement, "stale append");
        await store.CreateResearchExperimentAsync(experiment);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
            vm.AppendMeasureNameDraft = "new row";
            vm.AppendMeasureValueDraft = "exact value";
            store.MeasureAppend = (_, _, _) => Task.FromResult<ResearchExperiment?>(null);
            var save = WaitForCommandFinish(vm.AppendMeasureCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentAppendMeasureButton")!);
            await save;
            Assert.Equal("new row", vm.AppendMeasureNameDraft);
            Assert.Equal("exact value", vm.AppendMeasureValueDraft);
            Assert.Equal("Save not confirmed. Refresh and check the measures.", vm.AppendMeasureStatus);
            vm.Language = UiLanguage.Deutsch;
            Assert.Equal("Speichern nicht bestätigt. Bitte aktualisieren und die Messgrößen prüfen.", vm.AppendMeasureStatus);
            Assert.Equal(experiment.Measures, (await store.GetResearchExperimentAsync(experiment.Id))!.Measures);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SelectedMeasureIsEditedAndSavedThroughThePanel()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N")));
        root.Create();
        var id = WorkspaceId.Create();
        try
        {
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, "measure edit", "setup", "tool", "data",
                ["step"], ["source"], [new("duplicate", "1"), new("duplicate", "2", "unit")], out var original));
            await store.CreateResearchExperimentAsync(original!);
            var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
            var view = new ResearchExperimentsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 900 };
            var loaded = WaitForCommandFinish(vm.RefreshCommand);
            window.Show(); await loaded;
            try
            {
                await WaitForAsync(() => vm.Experiments.Count == 1 && !vm.IsBusy);
                Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
                var selector = view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!;
                selector.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("2", view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text);
                view.FindControl<TextBox>("ResearchExperimentMeasureNameDraft")!.Text = "changed,\nname";
                view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text = "line 1\nline 2";
                view.FindControl<TextBox>("ResearchExperimentMeasureUnitDraft")!.Text = "";
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("changed,\nname", vm.MeasureNameDraft);
                Assert.Equal("line 1\nline 2", vm.MeasureValueDraft);
                var save = view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!;
                await WaitForAsync(() => save.IsEnabled);
                var completed = WaitForCommandFinish(vm.SaveMeasureCommand);
                Click(window, save); await completed;
                Assert.Equal(vm.Copy.MeasureSaved, view.FindControl<TextBlock>("ResearchExperimentMeasureStatus")!.Text);
                view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text = "second saved edit";
                Dispatcher.UIThread.RunJobs();
                await WaitForAsync(() => save.IsEnabled);
                var savedAgain = WaitForCommandFinish(vm.SaveMeasureCommand);
                Click(window, save); await savedAgain;
                Assert.Equal(vm.Copy.MeasureSaved, view.FindControl<TextBlock>("ResearchExperimentMeasureStatus")!.Text);
                var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
                var persisted = (await reopened.GetResearchExperimentAsync(original!.Id))!;
                Assert.Equal(new ResearchExperimentMeasure("changed,\nname", "second saved edit"), persisted.Measures[1]);
                Assert.Equal(original.Measures[0], persisted.Measures[0]);
                Assert.Contains("second saved edit", ResearchExperimentJson.Export([persisted]));
                Assert.Contains("second saved edit", ResearchExperimentMarkdown.Render(persisted));
                Assert.Contains("second saved edit", ResearchExperimentCsv.Export([persisted]));
                vm.Language = UiLanguage.Deutsch;
                Assert.Equal("Messgröße speichern", view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!.Content);
            }
            finally { window.Close(); }
        }
        finally { root.Delete(recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task OtherFieldSaveCannotRebaseAnOldMeasureDraftOntoExternalMeasures()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N")));
        root.Create();
        var id = WorkspaceId.Create();
        try
        {
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            var original = Create(ResearchExperimentKind.Measurement, "question A");
            await store.CreateResearchExperimentAsync(original);
            var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
            var view = new ResearchExperimentsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 900 };
            var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
            try
            {
                Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
                var selector = view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!;
                selector.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text = "unpersisted old draft";
                Dispatcher.UIThread.RunJobs();
                var other = new ResearchExperimentMeasure("duration", "externally updated", "ms");
                Assert.NotNull(await store.UpdateResearchExperimentMeasureAsync(original.Id, 0, original.Measures, other));

                view.FindControl<TextBox>("ResearchExperimentQuestionDraft")!.Text = "question saved through panel";
                Dispatcher.UIThread.RunJobs();
                var questionSave = view.FindControl<Button>("ResearchExperimentSaveQuestionButton")!;
                await WaitForAsync(() => questionSave.IsEnabled);
                var completed = WaitForCommandFinish(vm.SaveQuestionCommand);
                Click(window, questionSave); await completed;
                await WaitForAsync(() => vm.MeasureStatus == vm.Copy.MeasureConflict);
                Assert.Null(vm.SelectedMeasureIndex);
                Assert.False(view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!.IsEnabled);
                selector.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("externally updated", vm.MeasureValueDraft);
                Assert.Equal("externally updated", (await store.GetResearchExperimentAsync(original.Id))!.Measures[0].Value);
            }
            finally { window.Close(); }
        }
        finally { root.Delete(recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ChangingExperimentClearsMeasureDraftAndLateSaveFeedback()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Example, "A");
        var second = Create(ResearchExperimentKind.Measurement, "B");
        await store.CreateResearchExperimentAsync(first); await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            var selector = view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!;
            selector.SelectedIndex = 0;
            view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text = "pending A";
            Dispatcher.UIThread.RunJobs();
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.MeasureUpdate = (_, _, _, _) => release.Task;
            await WaitForAsync(() => view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!.IsEnabled);
            var save = WaitForCommandFinish(vm.SaveMeasureCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!);
            await WaitForAsync(() => vm.IsBusy);
            Click(window, await FindListItemAsync(window, list, 1));
            Assert.Null(vm.SelectedMeasureIndex);
            Assert.Empty(vm.MeasureNameDraft);
            Assert.Empty(vm.MeasureValueDraft);
            Assert.Empty(vm.MeasureUnitDraft);
            Assert.Empty(vm.MeasureStatus);
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup,
                first.SoftwareVersion, first.DataVersion, first.ReproductionSteps, first.SourceReferences,
                [new("duration", "pending A", "ms")], out var updated));
            release.SetResult(updated);
            await save;
            Assert.Same(vm.Experiments[1], vm.SelectedItem);
            Assert.Empty(vm.MeasureNameDraft);
            Assert.Empty(vm.MeasureStatus);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateMeasureRejectionForADoesNotAffectB()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Measurement, "A");
        var second = Create(ResearchExperimentKind.Measurement, "B");
        await store.CreateResearchExperimentAsync(first); await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text = "pending A";
            Dispatcher.UIThread.RunJobs();
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.MeasureUpdate = (_, _, _, _) => release.Task;
            await WaitForAsync(() => view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!.IsEnabled);
            var save = WaitForCommandFinish(vm.SaveMeasureCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!);
            await WaitForAsync(() => vm.IsBusy);

            vm.SelectedItem = vm.Experiments[1];
            view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text = "pending B";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("pending B", vm.MeasureValueDraft);

            release.SetResult(null);
            await save;
            await WaitForAsync(() => !vm.IsBusy);
            Assert.Same(vm.Experiments[1], vm.SelectedItem);
            Assert.Equal(0, vm.SelectedMeasureIndex);
            Assert.Equal("pending B", vm.MeasureValueDraft);
            Assert.Empty(vm.MeasureStatus);
            Assert.True(vm.CanSaveMeasure);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedMeasureRejectionStillReportsConflictForTheSameSelection()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var experiment = Create(ResearchExperimentKind.Measurement, "A");
        await store.CreateResearchExperimentAsync(experiment);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
        try
        {
            Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
            view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text = "draft A";
            Dispatcher.UIThread.RunJobs();
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.MeasureUpdate = (_, _, _, _) => release.Task;
            var save = WaitForCommandFinish(vm.SaveMeasureCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentSaveMeasureButton")!);
            await WaitForAsync(() => vm.IsBusy);
            release.SetResult(null);
            await save;
            Assert.Same(vm.Experiments[0], vm.SelectedItem);
            Assert.Equal(vm.Copy.MeasureConflict, vm.MeasureStatus);
            Assert.Null(vm.SelectedMeasureIndex);
            Assert.Equal("draft A", vm.MeasureValueDraft);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task CRLFMeasureTextRemainsExactWhenOnlyAnotherFieldIsSaved()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N")));
        root.Create();
        var id = WorkspaceId.Create();
        try
        {
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, "question", "setup", "tool", "data",
                ["step"], ["source"], [new("duration\r\nlegacy", "12\r\nms", "unit\r\nold")], out var original));
            await store.CreateResearchExperimentAsync(original!);
            var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
            var view = new ResearchExperimentsView { DataContext = vm };
            var window = new Window { Content = view, Width = 900, Height = 900 };
            var loaded = WaitForCommandFinish(vm.RefreshCommand); window.Show(); await loaded;
            try
            {
                Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
                view.FindControl<ComboBox>("ResearchExperimentMeasureSelector")!.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("duration\r\nlegacy", view.FindControl<TextBox>("ResearchExperimentMeasureNameDraft")!.Text);
                Assert.Equal("12\r\nms", view.FindControl<TextBox>("ResearchExperimentMeasureValueDraft")!.Text);
                Assert.Equal("unit\r\nold", view.FindControl<TextBox>("ResearchExperimentMeasureUnitDraft")!.Text);
                view.FindControl<TextBox>("ResearchExperimentQuestionDraft")!.Text = "updated question";
                Dispatcher.UIThread.RunJobs();
                var button = view.FindControl<Button>("ResearchExperimentSaveQuestionButton")!;
                await WaitForAsync(() => button.IsEnabled);
                var completed = WaitForCommandFinish(vm.SaveQuestionCommand); Click(window, button); await completed;
                var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
                Assert.Equal(original!.Measures[0], (await reopened.GetResearchExperimentAsync(original.Id))!.Measures[0]);
            }
            finally { window.Close(); }
        }
        finally { root.Delete(recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ExplicitQuestionSaveUpdatesDetailsAndAllExportsAndSurvivesWorkspaceReopen() =>
        CheckStoredEditAsync("Question");

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ExplicitSetupSaveUpdatesDetailsAndAllExportsAndSurvivesWorkspaceReopen() =>
        CheckStoredEditAsync("Setup");

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ExplicitVersionSavePreservesOtherDraftsAndExportsStoredPair() =>
        CheckStoredEditAsync("SoftwareVersion");

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ExplicitReproductionStepsSaveKeepsOrderDuplicatesAndUpdatesExports() =>
        CheckStoredEditAsync("ReproductionSteps");

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ExplicitSourceReferenceSaveKeepsOrderDuplicatesAndUpdatesExports() =>
        CheckStoredEditAsync("SourceReferences");

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedReproductionStepSaveDoesNotReplaceAnotherSelectionDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Example, "A");
        var second = Create(ResearchExperimentKind.Simulation, "B");
        await store.CreateResearchExperimentAsync(first);
        await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand);
        window.Show();
        await loaded;
        try
        {
            await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.Update = (_, _) => release.Task;
            var editor = view.FindControl<TextBox>("ResearchExperimentReproductionStepsDraft")!;
            var save = view.FindControl<Button>("ResearchExperimentSaveReproductionStepsButton")!;
            editor.Text = "saved A steps\nrepeat\nsaved A steps";
            await WaitForAsync(() => save.IsEnabled);
            var completed = WaitForCommandFinish(vm.SaveReproductionStepsCommand);
            Click(window, save);
            await WaitForAsync(() => vm.IsBusy);
            Click(window, await FindListItemAsync(window, list, 1));
            editor.Text = "independent B draft";
            await WaitForAsync(() => vm.ReproductionStepsDraft == "independent B draft");
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup, first.SoftwareVersion,
                first.DataVersion, ["saved A steps", "repeat", "saved A steps"], first.SourceReferences, first.Measures, out var updated));
            release.SetResult(updated);
            await completed;
            Assert.Same(vm.Experiments[1], vm.SelectedItem);
            Assert.Equal("independent B draft", vm.ReproductionStepsDraft);
            Assert.Equal(["saved A steps", "repeat", "saved A steps"], vm.Experiments[0].Experiment.ReproductionSteps);
            Assert.Empty(vm.ReproductionStepsStatus);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedSourceReferenceSaveDoesNotReplaceAnotherSelectionDraft()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Example, "A");
        var second = Create(ResearchExperimentKind.Simulation, "B");
        await store.CreateResearchExperimentAsync(first);
        await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand);
        window.Show();
        await loaded;
        try
        {
            await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            store.Update = (_, _) => release.Task;
            var editor = view.FindControl<TextBox>("ResearchExperimentSourceReferencesDraft")!;
            var save = view.FindControl<Button>("ResearchExperimentSaveSourceReferencesButton")!;
            editor.Text = "saved A source\nrepeat\nsaved A source";
            await WaitForAsync(() => save.IsEnabled);
            var completed = WaitForCommandFinish(vm.SaveSourceReferencesCommand);
            Click(window, save);
            await WaitForAsync(() => vm.IsBusy);
            Click(window, await FindListItemAsync(window, list, 1));
            editor.Text = "independent B source draft";
            await WaitForAsync(() => vm.SourceReferencesDraft == "independent B source draft");
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, first.Question, first.Setup, first.SoftwareVersion,
                first.DataVersion, first.ReproductionSteps, ["saved A source", "repeat", "saved A source"], first.Measures, out var updated));
            release.SetResult(updated);
            await completed;
            Assert.Same(vm.Experiments[1], vm.SelectedItem);
            Assert.Equal("independent B source draft", vm.SourceReferencesDraft);
            Assert.Equal(["saved A source", "repeat", "saved A source"], vm.Experiments[0].Experiment.SourceReferences);
            Assert.Empty(vm.SourceReferencesStatus);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LegacyStepContainingNewlineKeepsStoredStepsAndExportsUnchanged()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory("MaiksB-Research-legacy-steps-");
        var window = new Window { Width = 900, Height = 900 };
        try
        {
            var view = new ResearchExperimentsView();
            window.Content = view;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var id = WorkspaceId.Create();
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Example, "legacy step", "setup", "tool", "data",
                ["one stored step\nwith second line"], ["synthetic source"], [new ResearchExperimentMeasure("m", "1")], out var original));
            await store.CreateResearchExperimentAsync(original!);
            var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
            var loaded = WaitForCommandFinish(vm.RefreshCommand);
            view.DataContext = vm;
            await loaded;
            await WaitForAsync(() => vm.Experiments.Count == 1 && !vm.IsBusy);
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            var save = view.FindControl<Button>("ResearchExperimentSaveReproductionStepsButton")!;
            Assert.False(save.IsEnabled);
            Assert.Contains("cannot be edited unambiguously", vm.ReproductionStepsEditNotice, StringComparison.Ordinal);
            Assert.Equal(vm.Copy.ReproductionStepsEditUnavailable,
                view.FindControl<TextBlock>("ResearchExperimentReproductionStepsEditNotice")!.Text);
            Assert.Equal("one stored step\nwith second line", vm.ReproductionStepsDraft);
            var beforeExports = new[] { ResearchExperimentMarkdown.Render(original!), ResearchExperimentJson.Export([original!]),
                ResearchExperimentCsv.Export([original!]) };
            var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            var persisted = (await reopened.GetResearchExperimentAsync(original!.Id))!;
            Assert.Equal(["one stored step\nwith second line"], persisted.ReproductionSteps);
            Assert.Equal(beforeExports, new[] { ResearchExperimentMarkdown.Render(persisted), ResearchExperimentJson.Export([persisted]),
                ResearchExperimentCsv.Export([persisted]) });
        }
        finally { window.Close(); root.Delete(recursive: true); }
    }

    [AvaloniaTheory]
    [InlineData(UiLanguage.English, "cannot be edited unambiguously")]
    [InlineData(UiLanguage.Deutsch, "nicht eindeutig bearbeiten")]
    [Trait("Suite", "Headless")]
    public async Task LegacySourceReferenceContainingNewlineKeepsStoredValueAndDisablesSave(UiLanguage language, string notice)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory("MaiksB-Research-legacy-source-");
        var window = new Window { Width = 900, Height = 900 };
        try
        {
            var view = new ResearchExperimentsView();
            window.Content = view;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var id = WorkspaceId.Create();
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Example, "legacy source", "setup", "tool", "data",
                ["one stored step\nwith second line"], ["one stored source\nwith second line"], [new ResearchExperimentMeasure("m", "1")], out var original));
            await store.CreateResearchExperimentAsync(original!);
            var vm = new ResearchExperimentsViewModel(id, store, language);
            var loaded = WaitForCommandFinish(vm.RefreshCommand);
            view.DataContext = vm;
            await loaded;
            await WaitForAsync(() => vm.Experiments.Count == 1 && !vm.IsBusy);
            Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
            Assert.False(view.FindControl<Button>("ResearchExperimentSaveSourceReferencesButton")!.IsEnabled);
            Assert.Contains(notice, vm.SourceReferencesEditNotice, StringComparison.Ordinal);
            Assert.Equal(vm.Copy.SourceReferencesEditUnavailable,
                view.FindControl<TextBlock>("ResearchExperimentSourceReferencesEditNotice")!.Text);
            Assert.False(view.FindControl<Button>("ResearchExperimentSaveReproductionStepsButton")!.IsEnabled);
            Assert.Equal(vm.Copy.ReproductionStepsEditUnavailable,
                view.FindControl<TextBlock>("ResearchExperimentReproductionStepsEditNotice")!.Text);
            vm.Language = language == UiLanguage.English ? UiLanguage.Deutsch : UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.Copy.SourceReferencesEditUnavailable,
                view.FindControl<TextBlock>("ResearchExperimentSourceReferencesEditNotice")!.Text);
            Assert.Equal(vm.Copy.ReproductionStepsEditUnavailable,
                view.FindControl<TextBlock>("ResearchExperimentReproductionStepsEditNotice")!.Text);
            vm.Language = language;
            Dispatcher.UIThread.RunJobs();
            var editor = view.FindControl<TextBox>("ResearchExperimentSourceReferencesDraft")!;
            Assert.Equal("one stored source\nwith second line", editor.Text);
            var replacement = editor.Text!.Replace("source", "reference", StringComparison.Ordinal);
            editor.Text = replacement;
            Assert.False(view.FindControl<Button>("ResearchExperimentSaveSourceReferencesButton")!.IsEnabled);
            var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            var persisted = (await reopened.GetResearchExperimentAsync(original!.Id))!;
            Assert.Equal(["one stored source\nwith second line"], persisted.SourceReferences);
            Assert.Equal(ResearchExperimentJson.Export([original!]), ResearchExperimentJson.Export([persisted]));
        }
        finally { window.Close(); root.Delete(recursive: true); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ApplyingUpdatedExperimentRefreshesBothOrderedTextEditNotices()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var original = Create(ResearchExperimentKind.Example, "notice update");
        await store.CreateResearchExperimentAsync(original);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand);
        window.Show();
        await loaded;
        try
        {
            await WaitForAsync(() => vm.SelectedItem is not null && !vm.IsBusy);
            Click(window, await FindListItemAsync(window, view.FindControl<ListBox>("ResearchExperimentsList")!, 0));
            Assert.Empty(vm.ReproductionStepsEditNotice);
            Assert.Empty(vm.SourceReferencesEditNotice);
            store.Update = (_, setup) =>
            {
                Assert.True(ResearchExperiment.TryRestore(original.Id, original.Kind, original.Question, setup,
                    original.SoftwareVersion, original.DataVersion, ["stored step\ncontinuation"],
                    ["stored source\ncontinuation"], original.Measures, out var updated));
                return Task.FromResult<ResearchExperiment?>(updated);
            };
            vm.SetupDraft = "updated setup";
            var completed = WaitForCommandFinish(vm.SaveSetupCommand);
            Click(window, view.FindControl<Button>("ResearchExperimentSaveSetupButton")!);
            await completed;
            Assert.Contains("cannot be edited unambiguously", vm.ReproductionStepsEditNotice, StringComparison.Ordinal);
            Assert.Contains("cannot be edited unambiguously", vm.SourceReferencesEditNotice, StringComparison.Ordinal);
            Assert.Equal(vm.Copy.ReproductionStepsEditUnavailable,
                view.FindControl<TextBlock>("ResearchExperimentReproductionStepsEditNotice")!.Text);
            Assert.Equal(vm.Copy.SourceReferencesEditUnavailable,
                view.FindControl<TextBlock>("ResearchExperimentSourceReferencesEditNotice")!.Text);
        }
        finally { window.Close(); }
    }

    private static async Task CheckStoredEditAsync(string field)
    {
        var versions = field == "SoftwareVersion";
        var setup = field == "Setup";
        var reproductionSteps = field == "ReproductionSteps";
        var sourceReferences = field == "SourceReferences";
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory("MaiksB-Research-");
        var window = new Window { Width = 900, Height = 900 };
        try
        {
            // Attach the view to the headless dispatcher before yielding to SQLite work.
            var view = new ResearchExperimentsView();
            window.Content = view;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var id = WorkspaceId.Create();
            var store = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            var original = Create(ResearchExperimentKind.Measurement, "previous synthetic question");
            await store.CreateResearchExperimentAsync(original);
            var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
            var loaded = WaitForCommandFinish(vm.RefreshCommand);
            view.DataContext = vm;
            await loaded;
            await WaitForAsync(() => vm.SelectedItem != null && !vm.IsBusy);
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            Click(window, await FindListItemAsync(window, list, 0));
            var prepare = view.FindControl<Button>("ResearchExperimentPrepareExportButton")!;
            var copy = view.FindControl<Button>("ResearchExperimentCopyExportButton")!;
            var initialPreview = WaitForCommandFinish(vm.PrepareExportCommand);
            Click(window, prepare);
            await initialPreview;
            await WaitForAsync(() => copy.IsEnabled);
            var action = versions ? "Versions" : field;
            if (versions)
            {
                vm.QuestionDraft = "independent question draft";
                vm.SetupDraft = "independent setup draft";
                vm.NewDataVersion = "creation data";
            }
            if (setup) vm.QuestionDraft = "independent question draft";
            var editor = view.FindControl<TextBox>($"ResearchExperiment{(sourceReferences ? "SourceReferences" : field)}Draft")!;
            var save = view.FindControl<Button>($"ResearchExperimentSave{(sourceReferences ? "SourceReferences" : action)}Button")!;
            var create = view.FindControl<TextBox>($"ResearchExperiment{(versions ? "Software" : reproductionSteps || sourceReferences ? "Question" : field)}Input")!;
            create.Text = "separate creation draft";
            Assert.Equal(versions ? original.SoftwareVersion : setup ? original.Setup : reproductionSteps ? string.Join("\n", original.ReproductionSteps) : sourceReferences ? string.Join("\n", original.SourceReferences) : original.Question, editor.Text);
            Assert.Equal(versions ? "Save versions" : setup ? "Save setup" : reproductionSteps ? "Save reproduction steps" : sourceReferences ? "Save source references" : "Save question", save.Content);
            Assert.False(save.IsEnabled);
            editor.Text = "   ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(save.IsEnabled);
            if (sourceReferences)
            {
                editor.Text = "valid reference\n\nsecond reference";
                Dispatcher.UIThread.RunJobs();
                Assert.False(save.IsEnabled);
                Assert.Equal(original.SourceReferences, (await store.GetResearchExperimentAsync(original.Id))!.SourceReferences);
            }
            if (field == "Question")
            {
                editor.Text = "invalid\uD800";
                await WaitForAsync(() => save.IsEnabled);
                Assert.Equal("invalid\uD800", vm.QuestionDraft);
                var rejected = WaitForCommandFinish(vm.SaveQuestionCommand);
                Click(window, save);
                await rejected;
                Assert.Equal(vm.Copy.QuestionFailure, vm.QuestionStatus);
                Assert.Equal(original.Question, (await store.GetResearchExperimentAsync(original.Id))!.Question);
            }
            var changed = versions ? "nightly tool" : setup ? "Updated setup\nline two" : reproductionSteps ? "step B\r\nstep A\nstep B" : sourceReferences ? "source B\r\nsource A\nsource B" : "Updated synthetic question? 😀\uFFFD";
            editor.Text = changed;
            await WaitForAsync(() => save.IsEnabled);
            var before = (await store.GetResearchExperimentAsync(original.Id))!;
            Assert.Equal(original.SoftwareVersion, before.SoftwareVersion);
            Assert.Equal(original.Setup, before.Setup);
            if (versions)
            {
                var data = view.FindControl<TextBox>("ResearchExperimentDataVersionDraft")!;
                data.Text = " ";
                await WaitForAsync(() => !save.IsEnabled);
                data.Text = original.DataVersion;
                await WaitForAsync(() => save.IsEnabled);
            }
            Assert.Equal(original.Question, before.Question);
            var completed = WaitForCommandFinish(versions ? vm.SaveVersionsCommand : setup ? vm.SaveSetupCommand : reproductionSteps ? vm.SaveReproductionStepsCommand : sourceReferences ? vm.SaveSourceReferencesCommand : vm.SaveQuestionCommand);
            Click(window, save);
            await completed;
            Assert.False(vm.IsBusy);
            Assert.Equal(versions ? vm.Copy.VersionsSaved : setup ? vm.Copy.SetupSaved : reproductionSteps ? vm.Copy.ReproductionStepsSaved : sourceReferences ? vm.Copy.SourceReferencesSaved : vm.Copy.QuestionSaved,
                versions ? vm.VersionsStatus : setup ? vm.SetupStatus : reproductionSteps ? vm.ReproductionStepsStatus : sourceReferences ? vm.SourceReferencesStatus : vm.QuestionStatus);
            if (versions)
            {
                Assert.Equal("independent setup draft", vm.SetupDraft);
                Assert.Equal("creation data", vm.NewDataVersion);
            }
            if (setup || versions) Assert.Equal("independent question draft", vm.QuestionDraft);
            if (!reproductionSteps && !sourceReferences) Assert.Equal(changed, view.FindControl<TextBlock>($"ResearchExperiment{field}")!.Text);
            else if (reproductionSteps) Assert.Equal(new[] { "step B", "step A", "step B" }, vm.SelectedExperiment!.ReproductionSteps);
            else if (sourceReferences) Assert.Equal(new[] { "source B", "source A", "source B" }, vm.SelectedExperiment!.SourceReferences);
            var item = await FindListItemAsync(window, list, 0);
            Assert.Contains(item.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == (setup || versions || reproductionSteps || sourceReferences ? original.Question : changed));
            Assert.Equal("separate creation draft", create.Text);
            Assert.False(save.IsEnabled);
            Assert.Empty(vm.ExportText);
            Assert.Empty(vm.ExportStatus);
            Assert.False(copy.IsEnabled);

            var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root.FullName, id);
            var updated = Assert.IsType<ResearchExperiment>(await reopened.GetResearchExperimentAsync(original.Id));
            Assert.Equal(setup || versions || reproductionSteps || sourceReferences ? original.Question : changed, updated.Question);
            Assert.Equal(versions ? changed : original.SoftwareVersion, updated.SoftwareVersion);
            Assert.Equal(original.DataVersion, updated.DataVersion);
            Assert.Equal(setup ? changed : original.Setup, updated.Setup);
            Assert.Equal(reproductionSteps ? new[] { "step B", "step A", "step B" } : original.ReproductionSteps, updated.ReproductionSteps);
            Assert.Equal(sourceReferences ? new[] { "source B", "source A", "source B" } : original.SourceReferences, updated.SourceReferences);
            var selector = view.FindControl<ComboBox>("ResearchExperimentExportFormatInput")!;
            string[] expected = [ResearchExperimentMarkdown.Render(updated), ResearchExperimentJson.Export([updated]),
                ResearchExperimentCsv.Export([updated])];
            for (var i = 0; i < expected.Length; i++)
            {
                selector.SelectedIndex = i;
                await WaitForAsync(() => prepare.IsEnabled);
                var prepared = WaitForCommandFinish(vm.PrepareExportCommand);
                Click(window, prepare);
                await prepared;
                await WaitForAsync(() => copy.IsEnabled);
                Assert.Equal(expected[i], view.FindControl<TextBox>("ResearchExperimentExportPreview")!.Text);
            }

            var fresh = new ResearchExperimentsViewModel(id, reopened);
            var reloaded = WaitForCommandFinish(fresh.RefreshCommand);
            view.DataContext = fresh;
            await reloaded;
            await WaitForAsync(() => fresh.SelectedItem != null && !fresh.IsBusy);
            Assert.Equal(reproductionSteps || sourceReferences ? changed.Replace("\r\n", "\n", StringComparison.Ordinal) : changed, editor.Text);
            Assert.Equal(versions ? "Versionen speichern" : setup ? "Versuchsaufbau speichern" : reproductionSteps ? "Reproduktionsschritte speichern" : sourceReferences ? "Quellenhinweise speichern" : "Fragestellung speichern", save.Content);
            Assert.False(save.IsEnabled);
        }
        finally
        {
            window.Close();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingQuestionTargetAndStoreFailureKeepDraftWithoutSuccess()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        await store.CreateResearchExperimentAsync(Create(ResearchExperimentKind.Example, "original"));
        var vm = new ResearchExperimentsViewModel(id, store);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        window.Show();
        await WaitForAsync(() => vm.SelectedItem != null && !vm.IsBusy);
        var editor = view.FindControl<TextBox>("ResearchExperimentQuestionDraft")!;
        var save = view.FindControl<Button>("ResearchExperimentSaveQuestionButton")!;
        foreach (var missing in new[] { true, false })
        {
            store.Update = (_, _) => missing ? Task.FromResult<ResearchExperiment?>(null)
                : throw new InvalidOperationException("synthetic private detail");
            editor.Text = missing ? "missing" : "error";
            await WaitForAsync(() => save.IsEnabled);
            Click(window, save);
            await WaitForAsync(() => !vm.IsBusy && vm.QuestionStatus == vm.Copy.QuestionFailure);
            Assert.Equal("original", vm.SelectedExperiment!.Question);
            Assert.Equal(missing ? "missing" : "error", editor.Text);
            Assert.Equal(vm.Copy.QuestionFailure, view.FindControl<TextBlock>("ResearchExperimentQuestionStatus")!.Text);
        }
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ReturningToQuestionBeforeSaveCompletesRefreshesUntouchedDraft() =>
        CheckEditRoundTripAsync(editAfterReturn: false);

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ReturningToQuestionBeforeSaveCompletesKeepsNewDraft() =>
        CheckEditRoundTripAsync(editAfterReturn: true);

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ReturningToSetupRefreshesOnlyUntouchedDraft() =>
        CheckEditRoundTripAsync(false, setup: true);

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ReturningToSetupKeepsNewDraft() =>
        CheckEditRoundTripAsync(true, setup: true);

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public Task ReturningToVersionsPreservesNewSoftwareDraftAndAdoptsConfirmedData() =>
        CheckEditRoundTripAsync(true, versions: true);

    private static async Task CheckEditRoundTripAsync(bool editAfterReturn, bool setup = false, bool versions = false)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new WritableResearchStore(id.Value) { Update = (_, _) => release.Task };
        var first = Create(ResearchExperimentKind.Example, "A", "setup A");
        await store.CreateResearchExperimentAsync(first);
        await store.CreateResearchExperimentAsync(Create(ResearchExperimentKind.Simulation, "B", "setup B"));
        var vm = new ResearchExperimentsViewModel(id, store);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand);
        Task completed = Task.CompletedTask;
        window.Show();
        try
        {
            await loaded;
            await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);
            var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
            var field = versions ? "SoftwareVersion" : setup ? "Setup" : "Question";
            var editor = view.FindControl<TextBox>($"ResearchExperiment{field}Draft")!;
            var save = view.FindControl<Button>($"ResearchExperimentSave{(versions ? "Versions" : field)}Button")!;
            const string submitted = "submitted roundtrip";
            if (versions) vm.DataVersionDraft = "submitted data";
            editor.Text = submitted;
            await WaitForAsync(() => save.IsEnabled);
            completed = WaitForCommandFinish(versions ? vm.SaveVersionsCommand : setup ? vm.SaveSetupCommand : vm.SaveQuestionCommand);
            Click(window, save);
            await WaitForAsync(() => vm.IsBusy);
            list.SelectedIndex = 1;
            Assert.Equal(versions ? first.SoftwareVersion : setup ? "setup B" : "B", editor.Text);
            list.SelectedIndex = 0;
            Assert.Equal(versions ? first.SoftwareVersion : setup ? "setup A" : "A", editor.Text);
            if (editAfterReturn) editor.Text = "new draft A";

            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, setup || versions ? first.Question : submitted, setup ? submitted : first.Setup,
                versions ? submitted : first.SoftwareVersion, versions ? "submitted data" : first.DataVersion,
                first.ReproductionSteps, first.SourceReferences, first.Measures, out var updated));
            release.SetResult(updated);
            await completed;
            if (versions) Assert.Equal("submitted data", vm.DataVersionDraft);
            Assert.Equal(0, list.SelectedIndex);
            Assert.Equal(submitted, view.FindControl<TextBlock>($"ResearchExperiment{field}")!.Text);
            Assert.Equal(editAfterReturn ? "new draft A" : submitted, editor.Text);
            Assert.Equal(editAfterReturn, save.IsEnabled);
            Assert.Empty(versions ? vm.VersionsStatus : setup ? vm.SetupStatus : vm.QuestionStatus);
        }
        finally
        {
            release.TrySetResult(null);
            await completed;
            window.Close();
        }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateVersionSaveCannotPublishIntoAnotherWorkspaceOrActivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var original = Create(ResearchExperimentKind.Example, "A");
        await store.CreateResearchExperimentAsync(original);
        var vm = new ResearchExperimentsViewModel(id, store);
        var view = new ResearchExperimentsView();
        var window = new Window { Content = view, Width = 900, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var loaded = WaitForCommandFinish(vm.RefreshCommand);
        view.DataContext = vm;
        try
        {
            await loaded;
            foreach (var replaceWorkspace in new[] { false, true })
            {
                var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
                store.Update = (_, _) => release.Task;
                vm.DataVersionDraft = "submitted data";
                var save = view.FindControl<Button>("ResearchExperimentSaveVersionsButton")!;
                await WaitForAsync(() => save.IsEnabled);
                var saved = WaitForCommandFinish(vm.SaveVersionsCommand);
                Task refresh = Task.CompletedTask;
                try
                {
                    Click(window, save);
                    await WaitForAsync(() => vm.IsBusy);
                    window.Content = null;
                    await WaitForAsync(() => !vm.IsActive);
                    var otherId = WorkspaceId.Create();
                    var other = new WritableResearchStore(otherId.Value);
                    await other.CreateResearchExperimentAsync(Create(ResearchExperimentKind.Simulation, "B"));
                    var active = replaceWorkspace ? new ResearchExperimentsViewModel(otherId, other) : vm;
                    refresh = WaitForCommandFinish(active.RefreshCommand);
                    view.DataContext = active;
                    window.Content = view;
                    await WaitForAsync(() => active.IsActive);
                    Assert.True(ResearchExperiment.TryRestore(original.Id, original.Kind, original.Question, original.Setup,
                        original.SoftwareVersion, "submitted data", original.ReproductionSteps,
                        original.SourceReferences, original.Measures, out var updated));
                    release.SetResult(updated);
                    await Task.WhenAll(saved, refresh);
                    Assert.False(vm.IsBusy);
                    Assert.Equal(replaceWorkspace ? "B" : "A", active.SelectedExperiment?.Question);
                    Assert.Equal(original.DataVersion, active.DataVersionDraft);
                    Assert.Empty(active.VersionsStatus);
                    Assert.Empty(vm.VersionsStatus);
                }
                finally
                {
                    release.TrySetResult(null);
                    await Task.WhenAll(saved, refresh);
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task DelayedQuestionSavePreservesAnotherSelectionOrNoSelectionAndIgnoresOldActivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var first = Create(ResearchExperimentKind.Example, "A");
        await store.CreateResearchExperimentAsync(first);
        await store.CreateResearchExperimentAsync(Create(ResearchExperimentKind.Simulation, "B"));
        var vm = new ResearchExperimentsViewModel(id, store);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        var loaded = WaitForCommandFinish(vm.RefreshCommand);
        window.Show();
        await loaded;
        await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);
        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        var editor = view.FindControl<TextBox>("ResearchExperimentQuestionDraft")!;
        var save = view.FindControl<Button>("ResearchExperimentSaveQuestionButton")!;
        foreach (var target in new[] { "B", "none", "same", "reactivate" })
        {
            list.SelectedIndex = 0;
            var release = new TaskCompletionSource<ResearchExperiment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            string? submittedId = null, submittedQuestion = null;
            store.Update = (key, question) =>
            {
                submittedId = key;
                submittedQuestion = question;
                return release.Task;
            };
            editor.Text = "submitted " + target;
            await WaitForAsync(() => save.IsEnabled);
            var completed = WaitForCommandFinish(vm.SaveQuestionCommand);
            Task refreshed = Task.CompletedTask;
            Click(window, save);
            await WaitForAsync(() => vm.IsBusy);
            Assert.False(save.IsEnabled);
            Assert.Equal(first.Id, submittedId);
            Assert.Equal("submitted " + target, submittedQuestion);
            if (target == "same")
                editor.Text = "new draft A";
            else if (target == "reactivate")
            {
                window.Content = null;
                await WaitForAsync(() => !vm.IsActive);
                refreshed = WaitForCommandFinish(vm.RefreshCommand);
                window.Content = view;
                await WaitForAsync(() => vm.IsActive && vm.SelectedItem == null);
            }
            else
            {
                list.SelectedIndex = target == "B" ? 1 : -1;
                if (target == "B")
                {
                    Assert.Equal("B", editor.Text);
                    editor.Text = "new draft B";
                }
            }
            Assert.True(ResearchExperiment.TryRestore(first.Id, first.Kind, "submitted " + target, first.Setup,
                first.SoftwareVersion, first.DataVersion, first.ReproductionSteps, first.SourceReferences, first.Measures, out var updated));
            release.SetResult(updated);
            await Task.WhenAll(completed, refreshed);
            await WaitForAsync(() => !vm.IsBusy && vm.Experiments.Count == 2);
            Assert.Empty(vm.QuestionStatus);
            Assert.Equal(target == "reactivate" ? "A" : "submitted " + target, vm.Experiments[0].Question);
            Assert.Equal(target switch { "B" => "B", "none" => null, "same" => "submitted same", _ => "A" },
                vm.SelectedExperiment?.Question);
            Assert.Equal(target switch { "B" => "new draft B", "none" => "", "same" => "new draft A", _ => "A" }, editor.Text);
        }
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ClickingEmptyListBackgroundDoesNotConfirmTheDefaultSelectedExperiment()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        for (var index = 0; index < 2; index++)
            await store.CreateResearchExperimentAsync(Create(ResearchExperimentKind.Measurement, $"synthetic scrollbar row {index}"));
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);

        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        list.Height = 180;
        list.Background = Avalonia.Media.Brushes.Transparent;
        window.Measure(new Size(900, 700));
        window.Arrange(new Rect(0, 0, 900, 700));
        window.UpdateLayout();
        list.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var origin = list.TranslatePoint(new Point(0, 0), window)!.Value;
        var bottom = origin.Y + list.Bounds.Height - 3;
        var emptyPoint = new Point(origin.X + 30, bottom);
        window.MouseMove(emptyPoint, RawInputModifiers.None);
        window.MouseDown(emptyPoint, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(emptyPoint, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.CanPrepareExport);
        Assert.False(view.FindControl<Button>("ResearchExperimentPrepareExportButton")!.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ExplicitSelectionPreparesCoreExactSingleExperimentTextAndCopiesOnlyOnClick()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var first = Create(ResearchExperimentKind.Measurement, "synthetic <question>", "synthetic setup",
            "  beobachtung 🧪\r\nzweite Zeile\nende  ");
        var second = Create(ResearchExperimentKind.Example, "another experiment", "other setup");
        var store = new WritableResearchStore(id.Value);
        await store.CreateResearchExperimentAsync(first);
        await store.CreateResearchExperimentAsync(second);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var copied = new List<string>();
        var view = new ResearchExperimentsView { DataContext = vm, ClipboardWriter = text => { copied.Add(text); return Task.FromResult(true); } };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);

        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        var prepare = view.FindControl<Button>("ResearchExperimentPrepareExportButton")!;
        var copy = view.FindControl<Button>("ResearchExperimentCopyExportButton")!;
        Assert.False(prepare.IsEnabled); // Refresh display selection is not an explicit user selection.
        Click(window, await FindListItemAsync(window, list, 0));
        await WaitForAsync(() => vm.CanPrepareExport);
        Click(window, await FindListItemAsync(window, list, 1));
        Assert.Empty(vm.ExportText);
        Click(window, await FindListItemAsync(window, list, 0));
        Assert.Empty(vm.ExportText); // Actual item clicks exercise A→B→A without closing the panel.
        var explicitlySelected = vm.SelectedExperiment!;
        var formatSelector = view.FindControl<ComboBox>("ResearchExperimentExportFormatInput")!;
        Assert.Equal(4, formatSelector.ItemCount);
        Assert.Contains(vm.AvailableExportFormats,
            option => option.Format == ResearchExperimentExportFormat.JsonWithRawObservations &&
                option.Text == "JSON with raw observations (v2)");
        view.FindControl<TextBox>("ResearchExperimentRawObservationsDraft")!.Text = "unsaved editor draft";
        Dispatcher.UIThread.RunJobs();
        var formats = new[] { ResearchExperimentExportFormat.Markdown, ResearchExperimentExportFormat.Json,
            ResearchExperimentExportFormat.Csv, ResearchExperimentExportFormat.JsonWithRawObservations };
        for (var formatIndex = 0; formatIndex < formats.Length; formatIndex++)
        {
            var format = formats[formatIndex];
            formatSelector.SelectedIndex = formatIndex;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(format, vm.ExportFormat);
            Assert.Empty(vm.ExportText);
            await WaitForAsync(() => vm.CanPrepareExport && prepare.IsEnabled);
            Assert.True(prepare.IsEnabled);
            var prepared = WaitForCommandFinish(vm.PrepareExportCommand);
            Click(window, prepare);
            await prepared;
            Assert.False(string.IsNullOrEmpty(vm.ExportText), $"Prepare failed for {format}: {vm.ExportStatus}");
            var expected = format switch
            {
                ResearchExperimentExportFormat.Markdown => ResearchExperimentMarkdown.Render(explicitlySelected),
                ResearchExperimentExportFormat.Json => ResearchExperimentJson.Export([explicitlySelected]),
                ResearchExperimentExportFormat.JsonWithRawObservations =>
                    ResearchExperimentJson.ExportWithRawObservations([explicitlySelected]),
                _ => ResearchExperimentCsv.Export([explicitlySelected])
            };
            Assert.Equal(expected, vm.ExportText);
            if (format == ResearchExperimentExportFormat.JsonWithRawObservations)
            {
                using var preview = System.Text.Json.JsonDocument.Parse(vm.ExportText);
                Assert.Equal("  beobachtung 🧪\r\nzweite Zeile\nende  ", preview.RootElement
                    .GetProperty("experiments")[0].GetProperty("rawObservations").GetString());
                Assert.DoesNotContain("unsaved editor draft", vm.ExportText, StringComparison.Ordinal);
            }
            Assert.Equal(expected, view.FindControl<TextBox>("ResearchExperimentExportPreview")!.Text);
            Assert.Empty(copied);
            Assert.True(copy.IsEnabled);
            var copyFinished = WaitForCommandFinish(vm.CopyExportCommand);
            Click(window, copy);
            await copyFinished;
            Assert.Equal(expected, Assert.Single(copied));
            copied.Clear();
        }

        view.ClipboardWriter = _ => Task.FromResult(false);
        var failedCopy = WaitForCommandFinish(vm.CopyExportCommand);
        Click(window, copy);
        await failedCopy;
        Assert.Equal(vm.Copy.ClipboardUnavailable, vm.ExportStatus);
        Assert.DoesNotContain("copied", vm.ExportStatus, StringComparison.OrdinalIgnoreCase);
        view.ClipboardWriter = _ => Task.FromException<bool>(new InvalidOperationException("synthetic clipboard failure"));
        failedCopy = WaitForCommandFinish(vm.CopyExportCommand);
        Click(window, copy);
        await failedCopy;
        Assert.Equal(vm.Copy.ClipboardUnavailable, vm.ExportStatus);

        Click(window, await FindListItemAsync(window, list, 1));
        Assert.Empty(vm.ExportText);
        Assert.False(copy.IsEnabled);
        Assert.False(vm.CanCopyExport);
        Assert.Empty(copied);

        store.FailNextList = true;
        var refreshFinished = WaitForCommandFinish(vm.RefreshCommand);
        Click(window, view.FindControl<Button>("ResearchExperimentsRefreshButton")!);
        await refreshFinished;
        Assert.Empty(vm.ExportText);
        Assert.Empty(copied);

        Click(window, await FindListItemAsync(window, list, 0));
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(vm.ExportText);
        Assert.False(copy.IsEnabled);
        window.Close();
    }

    [Fact]
    public void ResearchExperimentExportFormatKeepsExistingNumericValues()
    {
        Assert.Equal(0, (int)ResearchExperimentExportFormat.Markdown);
        Assert.Equal(1, (int)ResearchExperimentExportFormat.Json);
        Assert.Equal(2, (int)ResearchExperimentExportFormat.Csv);
        Assert.Equal(3, (int)ResearchExperimentExportFormat.JsonWithRawObservations);
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task RawObservationsExportPreviewIsClearedOnDeactivationAndRequiresExplicitPreparationAgain()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var experiment = Create(ResearchExperimentKind.Measurement, "saved question", "saved setup", "stored raw 🧪\r\nline two");
        var store = new WritableResearchStore(id.Value);
        await store.CreateResearchExperimentAsync(experiment);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var copied = new List<string>();
        var view = new ResearchExperimentsView
        {
            DataContext = vm,
            ClipboardWriter = text => { copied.Add(text); return Task.FromResult(true); }
        };
        var window = new Window { Content = view, Width = 900, Height = 900 };
        window.Show();
        await WaitForAsync(() => vm.Experiments.Count == 1 && !vm.IsBusy);

        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        var selector = view.FindControl<ComboBox>("ResearchExperimentExportFormatInput")!;
        var prepare = view.FindControl<Button>("ResearchExperimentPrepareExportButton")!;
        var copy = view.FindControl<Button>("ResearchExperimentCopyExportButton")!;
        Click(window, await FindListItemAsync(window, list, 0));
        selector.SelectedIndex = 3;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ResearchExperimentExportFormat.JsonWithRawObservations, vm.ExportFormat);
        var prepared = WaitForCommandFinish(vm.PrepareExportCommand);
        Click(window, prepare);
        await prepared;
        Assert.True(vm.CanCopyExport);
        Assert.Contains("rawObservations", vm.ExportText, StringComparison.Ordinal);

        window.Content = null;
        await WaitForAsync(() => !vm.IsActive);
        Assert.Empty(vm.ExportText);
        Assert.False(vm.CanCopyExport);

        window.Content = view;
        await WaitForAsync(() => vm.IsActive && !vm.IsBusy && vm.Experiments.Count == 1);
        Assert.Empty(vm.ExportText);
        Assert.False(vm.CanCopyExport);
        Assert.False(copy.IsEnabled);
        Assert.Empty(copied);

        Click(window, await FindListItemAsync(window, list, 0));
        await WaitForAsync(() => vm.CanPrepareExport && prepare.IsEnabled);
        Assert.Empty(vm.ExportText);
        var explicitlyPrepared = WaitForCommandFinish(vm.PrepareExportCommand);
        Click(window, prepare);
        await explicitlyPrepared;
        Assert.True(vm.CanCopyExport);
        Assert.Contains("rawObservations", vm.ExportText, StringComparison.Ordinal);
        var explicitlyCopied = WaitForCommandFinish(vm.CopyExportCommand);
        Click(window, copy);
        await explicitlyCopied;
        Assert.Equal(vm.ExportText, Assert.Single(copied));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateStoredExperimentReadAfterDeactivationCannotRestorePreviewOrCopy()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var experiment = Create(ResearchExperimentKind.Measurement, "synthetic delayed record");
        var other = Create(ResearchExperimentKind.Example, "synthetic other record");
        var store = new DelayedGetResearchStore(id.Value, experiment, other);
        var clipboardCalls = 0;
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm, ClipboardWriter = _ => { clipboardCalls++; return Task.FromResult(true); } };
        var window = new Window { Content = view, Width = 900, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);
        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        Click(window, await FindListItemAsync(window, list, 0));
        var finished = WaitForCommandFinish(vm.PrepareExportCommand);
        Click(window, view.FindControl<Button>("ResearchExperimentPrepareExportButton")!);
        await store.GetStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var formatSelector = view.FindControl<ComboBox>("ResearchExperimentExportFormatInput")!;
        formatSelector.SelectedIndex = 1;
        formatSelector.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        store.ReleaseGet.TrySetResult(experiment);
        await finished;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(vm.ExportText);
        Assert.Empty(vm.ExportStatus);
        Assert.Equal(0, clipboardCalls);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateReadFailureAfterSelectionChangeCannotReplaceCurrentExportStatus()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var selected = Create(ResearchExperimentKind.Measurement, "synthetic delayed failure");
        var other = Create(ResearchExperimentKind.Example, "synthetic selected after failure");
        var store = new DelayedGetResearchStore(id.Value, selected, other);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);
        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        Click(window, await FindListItemAsync(window, list, 0));
        var finished = WaitForCommandFinish(vm.PrepareExportCommand);
        Click(window, view.FindControl<Button>("ResearchExperimentPrepareExportButton")!);
        await store.GetStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Click(window, await FindListItemAsync(window, list, 1));
        store.ReleaseGet.SetException(new InvalidOperationException("synthetic delayed read failure"));
        await finished;
        Assert.Empty(vm.ExportText);
        Assert.Empty(vm.ExportStatus);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task MissingOrForeignStoredExperimentFailsClosedWithoutPreviewOrClipboard()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var selected = Create(ResearchExperimentKind.Measurement, "synthetic selected");
        var foreign = Create(ResearchExperimentKind.Example, "synthetic foreign");
        var store = new MutableGetResearchStore(id.Value, selected, foreign) { GetResult = foreign };
        var copies = 0;
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm, ClipboardWriter = _ => { copies++; return Task.FromResult(true); } };
        var window = new Window { Content = view, Width = 900, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Experiments.Count == 2 && !vm.IsBusy);
        var list = view.FindControl<ListBox>("ResearchExperimentsList")!;
        Click(window, await FindListItemAsync(window, list, 0));
        var prepare = view.FindControl<Button>("ResearchExperimentPrepareExportButton")!;
        var finished = WaitForCommandFinish(vm.PrepareExportCommand);
        Click(window, prepare);
        await finished;
        Assert.Empty(vm.ExportText);
        Assert.Equal(vm.Copy.ExportUnavailable, vm.ExportStatus);

        store.GetResult = null;
        list.SelectedItem = vm.Experiments[1];
        list.SelectedItem = vm.Experiments[0];
        finished = WaitForCommandFinish(vm.PrepareExportCommand);
        Click(window, prepare);
        await finished;
        Assert.Empty(vm.ExportText);
        Assert.Equal(vm.Copy.ExportUnavailable, vm.ExportStatus);
        Assert.Equal(0, copies);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task BoundEditorRejectsInvalidInputAndCreatesInExplicitCapability()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 700, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Status == vm.Copy.Empty);

        var save = view.FindControl<Button>("ResearchExperimentCreateButton")!;
        Assert.Null(vm.NewKind);
        Assert.Equal("Question", Avalonia.Automation.AutomationProperties.GetName(
            view.FindControl<TextBox>("ResearchExperimentQuestionInput")!));
        Assert.Equal("Create", Avalonia.Automation.AutomationProperties.GetName(save));
        Assert.True(save.IsTabStop);
        Click(window, save);
        await WaitForAsync(() => vm.Status == vm.Copy.InvalidInput);
        Assert.Equal(0, store.CreateCalls);
        Assert.Equal("Complete every required field; enter one step or source per line.", vm.Status);

        view.FindControl<ComboBox>("ResearchExperimentKindInput")!.SelectedItem =
            vm.AvailableKinds.Single(option => option.Kind == ResearchExperimentKind.Measurement);
        view.FindControl<TextBox>("ResearchExperimentQuestionInput")!.Text = "Q";
        view.FindControl<TextBox>("ResearchExperimentSetupInput")!.Text = "setup";
        view.FindControl<TextBox>("ResearchExperimentSoftwareInput")!.Text = "tool v1";
        view.FindControl<TextBox>("ResearchExperimentDataInput")!.Text = "data v1";
        view.FindControl<TextBox>("ResearchExperimentStepsInput")!.Text = "step one\nstep two";
        view.FindControl<TextBox>("ResearchExperimentSourcesInput")!.Text = "source:manual";
        view.FindControl<TextBox>("ResearchExperimentMeasureNameInput")!.Text = "latency";
        view.FindControl<TextBox>("ResearchExperimentMeasureValueInput")!.Text = "42";
        Assert.True(save.IsEnabled);
        Click(window, save);
        await WaitForAsync(() => store.CreateCalls == 1 && !vm.IsBusy);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, store.CreateCalls);
        Assert.Single(vm.Experiments);
        Assert.Equal("Q", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
        Assert.Equal("Measurement", view.FindControl<TextBlock>("ResearchExperimentKind")!.Text);
        Assert.Equal("step one\nstep two", vm.NewReproductionSteps);
        Assert.Equal(["step one", "step two"], vm.SelectedExperiment!.ReproductionSteps);
        Assert.Equal("42", vm.SelectedExperiment.Measures.Single().Value);
        Assert.Equal("Experiment saved.", view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
        Click(window, save);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, store.CreateCalls);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateCreateCompletionAfterDeactivationDoesNotPublishSuccess()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new DelayedCreateResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 700, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Status == vm.Copy.Empty);
        vm.NewKind = ResearchExperimentKind.Example;
        vm.NewQuestion = "late";
        vm.NewSetup = "setup";
        vm.NewSoftwareVersion = "tool";
        vm.NewDataVersion = "data";
        vm.NewReproductionSteps = "step";
        vm.NewSourceReferences = "reference";
        vm.NewMeasureName = "value";
        vm.NewMeasureValue = "1";
        var createFinished = vm.CreateCommand.IsExecuting.Where(running => running)
            .SelectMany(_ => vm.CreateCommand.IsExecuting.Where(running => !running).Take(1))
            .FirstAsync().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Click(window, view.FindControl<Button>("ResearchExperimentCreateButton")!);
        await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var oldStatus = vm.Status;
        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        store.Release.TrySetResult();
        await store.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await createFinished;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(oldStatus, vm.Status);
        Assert.Empty(vm.Experiments);
        Assert.Equal(1, store.CreateCalls);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ForeignCapabilityCannotBeUsedByCreateEditor()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var store = new WritableResearchStore(WorkspaceId.Create().Value);
        var vm = new ResearchExperimentsViewModel(WorkspaceId.Create(), store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 700, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Status == vm.Copy.Unavailable);
        var save = view.FindControl<Button>("ResearchExperimentCreateButton")!;
        Assert.False(save.IsEnabled);
        Assert.Equal(0, store.CreateCalls);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SecondSaveWhileFirstIsBlockedIsNotQueued()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new DelayedCreateResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 1400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Status == vm.Copy.Empty);
        EnterValidDraft(vm);
        var save = view.FindControl<Button>("ResearchExperimentCreateButton")!;
        var refresh = view.FindControl<Button>("ResearchExperimentsRefreshButton")!;
        var finished = WaitForCommandFinish(vm.CreateCommand);
        Click(window, save);
        await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(save.IsEnabled);
        Click(window, save);
        Click(window, refresh);
        Assert.Equal(1, store.CreateCalls);
        Assert.Equal(1, store.ListCalls);
        store.Release.TrySetResult();
        await finished;
        Assert.Single(vm.Experiments);
        Assert.Equal(1, store.CreateCalls);
        Assert.Equal(1, store.ListCalls);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task SaveDuringBlockedRefreshIsRejectedWithoutLaterWrite()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new DelayedResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 1400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        EnterValidDraft(vm);
        var save = view.FindControl<Button>("ResearchExperimentCreateButton")!;
        Assert.False(save.IsEnabled);
        Click(window, save);
        Assert.Equal(0, store.CreateCalls);
        store.Release.TrySetResult([]);
        await WaitForAsync(() => vm.Status == vm.Copy.Empty);
        Assert.Equal(0, store.CreateCalls);
        window.Close();
    }

    [Fact]
    [Trait("Suite", "Headless")]
    public async Task DeactivationBeforeStoreCallCancelsAdmittedCreate()
    {
        var id = WorkspaceId.Create();
        var store = new WritableResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var dispatcher = new InlineAdmissionDispatcher();
        vm.AttachDispatcher(dispatcher);
        var activation = vm.Activator.Activate();
        await WaitForConditionAsync(() => vm.Status == vm.Copy.Empty);
        EnterValidDraft(vm);
        dispatcher.PauseNextInvokeCompletion();
        vm.CreateCommand.Execute(Unit.Default).Subscribe();
        await dispatcher.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        activation.Dispose();
        dispatcher.Release.TrySetResult();
        await WaitForConditionAsync(() => !vm.IsBusy);
        Assert.Equal(0, store.CreateCalls);
        Assert.Empty(vm.Experiments);
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task LateCreateFailureAfterDataContextChangeCannotPublishIntoNewPanel()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var oldId = WorkspaceId.Create();
        var oldStore = new DelayedCreateResearchStore(oldId.Value);
        var oldVm = new ResearchExperimentsViewModel(oldId, oldStore, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = oldVm };
        var window = new Window { Content = view, Width = 900, Height = 1400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => oldVm.Status == oldVm.Copy.Empty);
        EnterValidDraft(oldVm);
        var finished = WaitForCommandFinish(oldVm.CreateCommand);
        Click(window, view.FindControl<Button>("ResearchExperimentCreateButton")!);
        await oldStore.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var newId = WorkspaceId.Create();
        var newVm = new ResearchExperimentsViewModel(newId,
            new WritableResearchStore(newId.Value), UiLanguage.English);
        await Dispatcher.UIThread.InvokeAsync(() => view.DataContext = newVm);
        await WaitForAsync(() => newVm.Status == newVm.Copy.Empty);
        oldStore.ReleaseWithError.TrySetResult(new InvalidOperationException("synthetic late failure"));
        await finished;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("No experiments are saved in this workspace yet.", view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
        Assert.Empty(newVm.Experiments);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task ReactivatedSameViewModelRunsFreshReadAfterOldBlockedReadCompletes()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new ReactivatedResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 700, Height = 500 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await store.FirstReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Dispatcher.UIThread.InvokeAsync(() => window.Content = null);
        await Dispatcher.UIThread.InvokeAsync(() => window.Content = view);
        Assert.Equal(1, store.ListCalls);
        store.ReleaseFirstRead.TrySetResult([Create(ResearchExperimentKind.Example, "stale old read")]);
        await WaitForAsync(() => store.ListCalls == 2 && vm.Experiments.Count == 1);

        Assert.Equal("current activation read", vm.SelectedExperiment!.Question);
        Assert.Equal("Experiments are ready.", vm.Status);
        Assert.DoesNotContain(vm.Experiments, item => item.Question == "stale old read");
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Suite", "Headless")]
    public async Task UncertainCreateRequiresSuccessfulRefreshAndExplicitDraftUse()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var id = WorkspaceId.Create();
        var store = new DelayedCreateResearchStore(id.Value);
        var vm = new ResearchExperimentsViewModel(id, store, UiLanguage.English);
        var view = new ResearchExperimentsView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 1400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await WaitForAsync(() => vm.Status == vm.Copy.Empty);
        EnterValidDraft(vm);
        var save = view.FindControl<Button>("ResearchExperimentCreateButton")!;
        var finished = WaitForCommandFinish(vm.CreateCommand);
        Click(window, save);
        await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        store.ReleaseWithError.TrySetResult(new InvalidOperationException("synthetic uncertain write"));
        await finished;
        Assert.Equal(vm.Copy.OutcomeUnknown, vm.Status);
        Assert.False(save.IsEnabled);
        Assert.Equal(1, store.CreateCalls);

        var refresh = view.FindControl<Button>("ResearchExperimentsRefreshButton")!;
        Click(window, refresh);
        await WaitForAsync(() => vm.Status == vm.Copy.OutcomeUnknownRefreshed);
        Assert.False(save.IsEnabled);
        Assert.True(view.FindControl<Button>("ResearchExperimentUseDraftButton")!.IsVisible);
        Assert.Equal(2, store.ListCalls);
        window.Close();
    }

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
        Assert.Same(vm.VisibleExperiments, list.ItemsSource);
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
        vm.NewKind = ResearchExperimentKind.Measurement;
        vm.NewQuestion = "old unsaved draft";

        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        window.Content = view;
        Dispatcher.UIThread.RunJobs();
        try
        {
            await store.SecondReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(vm.Experiments);
            Assert.Null(vm.SelectedExperiment);
            Assert.Null(vm.NewKind);
            Assert.Equal(string.Empty, vm.NewQuestion);
            Assert.Equal("Loading experiments.", view.FindControl<TextBlock>("ResearchExperimentsStatus")!.Text);
            Assert.DoesNotContain("Previously visible details", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);

            // Finish the pending UI dispatch while this test still owns its headless dispatcher.
            var refreshed = WaitForCommandFinish(vm.RefreshCommand);
            store.ReleaseSecondRead.TrySetResult([Create(ResearchExperimentKind.Simulation, "Updated details")]);
            await refreshed;
            Assert.Equal("Updated details", view.FindControl<TextBlock>("ResearchExperimentQuestion")!.Text);
        }
        finally
        {
            store.ReleaseSecondRead.TrySetResult([]);
            window.Close();
        }
    }

    private static ResearchExperiment Create(ResearchExperimentKind kind, string question, string? setup = null,
        string rawObservations = "")
    {
        Assert.True(ResearchExperiment.TryCreate(kind, question, setup ?? "synthetic setup", "tool 1", "data 1",
            ["step one", "step <two>"], ["source:reference"], [new ResearchExperimentMeasure("duration", "12", "ms")], out var experiment));
        if (rawObservations.Length > 0)
        {
            Assert.True(ResearchExperiment.TryRestore(experiment!.Id, experiment.Kind, experiment.Question,
                experiment.Setup, experiment.SoftwareVersion, experiment.DataVersion, experiment.ReproductionSteps,
                experiment.SourceReferences, experiment.Measures, rawObservations, out experiment));
        }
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

    private static async Task WaitForConditionAsync(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("The research operation did not reach the expected state.");
            await Task.Delay(10);
        }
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

    private static async Task<ListBoxItem> FindListItemAsync(Window window, ListBox list, int index) =>
        await Dispatcher.UIThread.InvokeAsync(() =>
    {
        list.Template = new FuncControlTemplate<ListBox>((_, _) => new ItemsPresenter());
        window.Measure(new Size(900, 1400));
        window.Arrange(new Rect(0, 0, 900, 1400));
        window.UpdateLayout();
        list.ApplyTemplate();
        list.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var items = list.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
        return index >= 0 && index < items.Length
            ? items[index]
            : throw new Xunit.Sdk.XunitException($"Expected ListBoxItem {index}; realized {items.Length}.");
    });

    private sealed class FakeResearchStore(string workspaceId, IReadOnlyList<ResearchExperiment> experiments) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public int ListCalls { get; private set; }
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult(experiments);
        }
    }

    private sealed class WritableResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        private readonly List<ResearchExperiment> _experiments = [];
        public bool FailNextList { get; set; }
        public string WorkspaceId { get; } = workspaceId;
        public int CreateCalls { get; private set; }
        public void Replace(ResearchExperiment experiment)
        {
            var index = _experiments.FindIndex(item => item.Id == experiment.Id);
            if (index >= 0) _experiments[index] = experiment;
        }
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); CreateCalls++; _experiments.Add(experiment); return Task.CompletedTask; }
        public Func<string, string, Task<ResearchExperiment?>> Update { get; set; } = (_, _) => throw new NotSupportedException();
        public Func<string, string, string, Task<ResearchExperiment?>> RawObservationsUpdate { get; set; } = (_, _, _) => throw new NotSupportedException();
        public Func<string, int, IReadOnlyList<ResearchExperimentMeasure>, ResearchExperimentMeasure, Task<ResearchExperiment?>> MeasureUpdate { get; set; } = (_, _, _, _) => throw new NotSupportedException();
        public Func<string, IReadOnlyList<ResearchExperimentMeasure>, ResearchExperimentMeasure, Task<ResearchExperiment?>> MeasureAppend { get; set; } = (_, _, _) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentMeasureAsync(string experimentId, int measureIndex,
            IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
            CancellationToken cancellationToken = default) => MeasureUpdate(experimentId, measureIndex, expectedMeasures, measure);
        public Task<ResearchExperiment?> AppendResearchExperimentMeasureAsync(string experimentId,
            IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
            CancellationToken cancellationToken = default) => MeasureAppend(experimentId, expectedMeasures, measure);
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question,
            CancellationToken cancellationToken = default) => Update(experimentId, question);
        public Task<ResearchExperiment?> UpdateResearchExperimentRawObservationsAsync(string experimentId,
            string expectedRawObservations, string rawObservations, CancellationToken cancellationToken = default) =>
            RawObservationsUpdate(experimentId, expectedRawObservations, rawObservations);
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => Update(experimentId, softwareVersion);
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup,
            CancellationToken cancellationToken = default) => Update(experimentId, setup);
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => Update(experimentId, string.Join("\n", reproductionSteps));
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => Update(experimentId, string.Join("\n", sourceReferences));
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_experiments.FirstOrDefault(item => item.Id == experimentId));
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        {
            if (FailNextList) { FailNextList = false; return Task.FromException<IReadOnlyList<ResearchExperiment>>(new InvalidOperationException("synthetic refresh failure")); }
            return Task.FromResult<IReadOnlyList<ResearchExperiment>>(_experiments.ToArray());
        }
    }

    private sealed class DelayedGetResearchStore(string workspaceId, ResearchExperiment experiment, ResearchExperiment other) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public TaskCompletionSource GetStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ResearchExperiment?> ReleaseGet { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateResearchExperimentAsync(ResearchExperiment value, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default)
        { GetStarted.TrySetResult(); return await ReleaseGet.Task; }
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ResearchExperiment>>([experiment, other]);
    }

    private sealed class MutableGetResearchStore(string workspaceId, ResearchExperiment experiment, ResearchExperiment other) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public ResearchExperiment? GetResult { get; set; }
        public Task CreateResearchExperimentAsync(ResearchExperiment value, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => Task.FromResult(GetResult);
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ResearchExperiment>>([experiment, other]);
    }

    private sealed class DelayedCreateResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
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

    private sealed class ReactivatedResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        private int _listCalls;
        public string WorkspaceId { get; } = workspaceId;
        public int ListCalls => Volatile.Read(ref _listCalls);
        public TaskCompletionSource FirstReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<ResearchExperiment>> ReleaseFirstRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) =>
            Task.FromException(new NotSupportedException());
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ResearchExperiment?>(null);
        public async Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _listCalls) == 1)
            {
                FirstReadStarted.TrySetResult();
                return await ReleaseFirstRead.Task;
            }
            return [Create(ResearchExperimentKind.Measurement, "current activation read")];
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class InlineAdmissionDispatcher : IUiDispatcher
    {
        private int _pauseNext;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action)
        {
            action();
            return Interlocked.Exchange(ref _pauseNext, 0) == 0 ? Task.CompletedTask : WaitForReleaseAsync();
        }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
        public void PauseNextInvokeCompletion() => Interlocked.Exchange(ref _pauseNext, 1);
        private async Task WaitForReleaseAsync()
        {
            Entered.TrySetResult();
            await Release.Task;
        }
    }

    private sealed class DelayedResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<ResearchExperiment>> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Exception> ReleaseWithError { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CreateCalls { get; private set; }
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default)
        { CreateCalls++; throw new NotSupportedException(); }
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ThrowingResearchStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _listCalls) == 1) return firstRead;
            SecondReadStarted.TrySetResult();
            return await ReleaseSecondRead.Task;
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
