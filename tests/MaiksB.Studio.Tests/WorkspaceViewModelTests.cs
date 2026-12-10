using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using ReactiveUI.Reactive;
using ReactiveUI.Primitives.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace MaiksB.Studio.Tests;

/// <summary>Checks language state and activation subscription lifetime.</summary>
public sealed class WorkspaceViewModelTests
{
    /// <summary>Checks that activating subscribes to language changes and disposing detaches it.</summary>
    [Fact]
    [Trait("Suite", "Unit")]
    public void LanguageSubscriptionFollowsActivationLifetime()
    {
        var viewModelModules = WorkspaceViewModelFixture.Create();
        var viewModel = viewModelModules.Workspace;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var activatedCount = 0;
        var deactivatedCount = 0;
        var copyChangedCount = 0;
        using var activated = viewModel.Activator.Activated.Subscribe(_ => activatedCount++);
        using var deactivated = viewModel.Activator.Deactivated.Subscribe(_ => deactivatedCount++);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.Copy))
                copyChangedCount++;
        };

        Assert.Equal("Noch kein Arbeitsbereich geöffnet", viewModel.Copy.EmptyTitle);

        using (viewModel.Activator.Activate())
        {
            Assert.Equal(1, activatedCount);
            viewModel.Language = UiLanguage.English;
            Assert.Equal("No workspace is open yet", viewModel.Copy.EmptyTitle);
            Assert.Equal(2, copyChangedCount);
            viewModel.Language = UiLanguage.Deutsch;
            Assert.Equal("Noch kein Arbeitsbereich geöffnet", viewModel.Copy.EmptyTitle);
            Assert.Equal(3, copyChangedCount);
        }

        Assert.Equal(1, deactivatedCount);
        var copyAtDeactivation = viewModel.Copy;
        viewModel.Language = UiLanguage.English;
        Assert.NotSame(copyAtDeactivation, viewModel.Copy);
        Assert.Equal("No workspace is open yet", viewModel.Copy.EmptyTitle);
        Assert.Equal(3, copyChangedCount);

        using (viewModel.Activator.Activate())
        {
            Assert.Equal(2, activatedCount);
            Assert.Equal(1, deactivatedCount);
            Assert.Equal("No workspace is open yet", viewModel.Copy.EmptyTitle);
            Assert.Equal(4, copyChangedCount);
            viewModel.ToggleLanguage.Execute().Subscribe();
            Assert.Equal(UiLanguage.Deutsch, viewModel.Language);
            Assert.Equal("Noch kein Arbeitsbereich geöffnet", viewModel.Copy.EmptyTitle);
            Assert.Equal(5, copyChangedCount);
        }

        Assert.Equal(2, deactivatedCount);
        var inactiveCopy = viewModel.Copy;
        viewModel.Language = UiLanguage.English;
        Assert.NotSame(inactiveCopy, viewModel.Copy);
        Assert.Equal("No workspace is open yet", viewModel.Copy.EmptyTitle);
        Assert.Equal(5, copyChangedCount);
    }

    /// <summary>Proves that a repeated activation does not retain or multiply an activation subscription.</summary>
    [Fact]
    [Trait("Suite", "Unit")]
    public void ActivationSubscriptionIsDisposedAndRecreatedOnce()
    {
        var viewModel = new SubscriptionProbeViewModel();

        using (viewModel.Activator.Activate())
        {
            Assert.Equal(1, viewModel.DeliveredValues);
            using (viewModel.Activator.Activate())
            {
                viewModel.State = 1;
                Assert.Equal(2, viewModel.DeliveredValues);
            }

            viewModel.State = 4;
            Assert.Equal(3, viewModel.DeliveredValues);
        }

        viewModel.State = 2;
        Assert.Equal(3, viewModel.DeliveredValues);

        using (viewModel.Activator.Activate())
        {
            Assert.Equal(4, viewModel.DeliveredValues);
            viewModel.State = 3;
            Assert.Equal(5, viewModel.DeliveredValues);
        }

        Assert.Equal(5, viewModel.DeliveredValues);
    }

    internal sealed class SubscriptionProbeViewModel : ReactiveObject, IActivatableViewModel
    {
        private int _state;

        public SubscriptionProbeViewModel()
        {
            this.WhenActivated(disposables =>
                this.WhenAnyValue(viewModel => viewModel.State)
                    .Subscribe(_ => DeliveredValues++)
                    .DisposeWith(disposables));
        }

        public ViewModelActivator Activator { get; } = new();

        public int DeliveredValues { get; private set; }

        public int State
        {
            get => _state;
            set => this.RaiseAndSetIfChanged(ref _state, value);
        }
    }
}
