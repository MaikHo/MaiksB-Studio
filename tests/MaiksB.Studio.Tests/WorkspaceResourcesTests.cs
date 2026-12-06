using System.Globalization;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

/// <summary>Checks resource lookup and culture fallback for workspace text.</summary>
public sealed class WorkspaceResourcesTests
{
    /// <summary>Checks the German and English resource sets used by the shell.</summary>
    [Theory]
    [InlineData(UiLanguage.Deutsch, "Arbeitsbereich", "English", "Noch kein Arbeitsbereich geöffnet")]
    [InlineData(UiLanguage.English, "Workspace", "Deutsch", "No workspace is open yet")]
    [Trait("Suite", "Unit")]
    public void WorkspaceCopyUsesSelectedLanguage(
        UiLanguage language,
        string workspaceLabel,
        string languageButton,
        string emptyTitle)
    {
        var copy = WorkspaceCopy.For(language);

        Assert.Equal("Maik’s B-Studio", copy.AppTitle);
        Assert.Equal(workspaceLabel, copy.WorkspaceLabel);
        Assert.Equal(languageButton, copy.LanguageButton);
        Assert.Equal(emptyTitle, copy.EmptyTitle);
        Assert.Contains(language == UiLanguage.Deutsch ? "Suchindex" : "search index", copy.IndexPending,
            StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(copy.EmptyDescription));
    }

    /// <summary>Checks that unsupported cultures use the neutral German resource set.</summary>
    [Fact]
    [Trait("Suite", "Unit")]
    public void UnsupportedCultureFallsBackToNeutralGerman()
    {
        var title = WorkspaceResources.GetString("EmptyTitle", CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Equal("Noch kein Arbeitsbereich geöffnet", title);
    }

    /// <summary>Checks that keys missing from every resource set have a visible deterministic fallback.</summary>
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    [Trait("Suite", "Unit")]
    public void MissingResourceKeyReturnsKeyMarker(string cultureName)
    {
        var value = WorkspaceResources.GetString("MissingKey", CultureInfo.GetCultureInfo(cultureName));

        Assert.Equal("[[MissingKey]]", value);
    }
}
