namespace MaiksB.Studio.Localization;

/// <summary>Localized labels and typed safe outcomes for the bookmark feature.</summary>
/// <param name="Heading">The bookmark view heading.</param>
/// <param name="Save">The action for the currently opened document.</param>
/// <param name="Refresh">The action for rereading the active workspace list.</param>
/// <param name="Open">The exact revision-checked reopen action.</param>
/// <param name="Remove">The action for removing a saved reference.</param>
/// <param name="NoWorkspace">The status shown when no workspace is active.</param>
/// <param name="NoOpenedDocument">The status shown when no verified open reference is available.</param>
/// <param name="Saved">The saved outcome.</param>
/// <param name="Removed">The removed outcome.</param>
/// <param name="Opened">The reopened outcome.</param>
/// <param name="Changed">The changed-revision outcome.</param>
/// <param name="Missing">The complete-list missing outcome.</param>
/// <param name="Revoked">The revoked-grant outcome.</param>
/// <param name="NotAuthorized">The unauthorized outcome.</param>
/// <param name="Unavailable">The unverified or incomplete source outcome.</param>
/// <param name="Cancelled">The cancellation outcome.</param>
/// <param name="WorkspaceMismatch">The workspace mismatch outcome.</param>
/// <param name="SaveRejected">The rejected save outcome.</param>
public sealed record BookmarkCopy(string Heading, string Save, string Refresh, string Open, string Remove,
    string NoWorkspace, string NoOpenedDocument, string Saved, string Removed, string Opened,
    string Changed, string Missing, string Revoked, string NotAuthorized, string Unavailable, string Cancelled,
    string WorkspaceMismatch, string SaveRejected)
{
    /// <summary>Gets the UI strings for the selected language.</summary>
    public static BookmarkCopy For(UiLanguage language)
    {
        var culture = language switch
        {
            UiLanguage.Deutsch => WorkspaceResources.GermanCulture,
            UiLanguage.English => WorkspaceResources.EnglishCulture,
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
        };
        string Get(string key) => WorkspaceResources.GetString(key, culture);
        return new BookmarkCopy(Get(nameof(Heading)), Get(nameof(Save)), Get(nameof(Refresh)), Get(nameof(Open)),
            Get(nameof(Remove)), Get(nameof(NoWorkspace)), Get(nameof(NoOpenedDocument)), Get(nameof(Saved)),
            Get(nameof(Removed)), Get(nameof(Opened)), Get(nameof(Changed)), Get(nameof(Missing)),
            Get(nameof(Revoked)), Get(nameof(NotAuthorized)), Get(nameof(Unavailable)), Get(nameof(Cancelled)),
            Get(nameof(WorkspaceMismatch)), Get(nameof(SaveRejected)));
    }
}
