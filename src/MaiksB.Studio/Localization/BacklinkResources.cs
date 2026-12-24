using System.Globalization;
using System.Resources;

namespace MaiksB.Studio.Localization;

/// <summary>Looks up the small set of labels specific to backlink navigation.</summary>
internal static class BacklinkResources
{
    private static readonly ResourceManager Manager = new(
        "MaiksB.Studio.Localization.BacklinkCopy",
        typeof(BacklinkResources).Assembly);

    internal static string OpenLabel(CultureInfo culture) => Manager.GetString("OpenBacklink", culture) ?? "[[OpenBacklink]]";
}
