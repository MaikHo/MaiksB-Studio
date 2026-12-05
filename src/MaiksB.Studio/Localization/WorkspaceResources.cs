using System.Globalization;
using System.Resources;

namespace MaiksB.Studio.Localization;

/// <summary>Looks up the desktop shell's localized text.</summary>
internal static class WorkspaceResources
{
    private static readonly ResourceManager Manager = new(
        "MaiksB.Studio.Localization.WorkspaceCopy",
        typeof(WorkspaceResources).Assembly);

    internal static CultureInfo GermanCulture { get; } = CultureInfo.GetCultureInfo("de");

    internal static CultureInfo EnglishCulture { get; } = CultureInfo.GetCultureInfo("en");

    internal static string GetString(string key, CultureInfo culture) =>
        Manager.GetString(key, culture) ?? $"[[{key}]]";
}
