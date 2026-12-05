using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

/// <summary>Checks language state and activation subscription lifetime.</summary>
public sealed class WorkspaceViewModelTests
{
    /// <summary>Checks that activating subscribes to language changes and disposing detaches it.</summary>
    [Fact]
    [Trait("Suite", "Unit")]
    public void LanguageSubscriptionFollowsActivationLifetime()
    {
        var viewModel = new WorkspaceViewModel();
        Assert.Equal("Noch kein Arbeitsbereich geöffnet", viewModel.Copy.EmptyTitle);

        using (viewModel.Activator.Activate())
        {
            viewModel.Language = UiLanguage.English;
            Assert.Equal("No workspace is open yet", viewModel.Copy.EmptyTitle);
        }

        viewModel.Language = UiLanguage.Deutsch;
        Assert.Equal("No workspace is open yet", viewModel.Copy.EmptyTitle);

        using (viewModel.Activator.Activate())
        {
            Assert.Equal("Noch kein Arbeitsbereich geöffnet", viewModel.Copy.EmptyTitle);
            viewModel.ToggleLanguage.Execute().Subscribe();
            Assert.Equal(UiLanguage.English, viewModel.Language);
            Assert.Equal("No workspace is open yet", viewModel.Copy.EmptyTitle);
        }
    }
}
