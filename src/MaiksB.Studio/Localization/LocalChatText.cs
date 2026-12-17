using System.Globalization;
using System.Resources;

namespace MaiksB.Studio.Localization;

/// <summary>Looks up the local chat panel's dedicated DE/EN resources.</summary>
internal static class LocalChatText
{
    private static readonly ResourceManager Manager = new("MaiksB.Studio.Localization.LocalChatCopy", typeof(LocalChatText).Assembly);
    internal static string Get(string key, UiLanguage language) => Manager.GetString(key,
        language == UiLanguage.Deutsch ? CultureInfo.GetCultureInfo("de") : CultureInfo.GetCultureInfo("en")) ?? key;
}
