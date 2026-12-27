namespace MaiksB.Studio.Localization;

/// <summary>Selectable interface language for the desktop shell.</summary>
public enum UiLanguage
{
    /// <summary>German interface text.</summary>
    Deutsch,

    /// <summary>English interface text.</summary>
    English
}
/// <summary>Localized labels and notices displayed by the desktop shell.</summary>
/// <param name="AppTitle">The application title.</param>
/// <param name="WorkspaceLabel">The workspace section label.</param>
/// <param name="LanguageButton">The label for switching to the other language.</param>
/// <param name="EmptyTitle">The empty workspace heading.</param>
/// <param name="EmptyDescription">The explanation shown while no workspace is open.</param>
/// <param name="PreviewWithoutWorkspace">Explicitly reveals the non-persistent Markdown preview tools.</param>
/// <param name="NavigationTitle">The collapsible desktop navigation pane.</param>
/// <param name="SourceNavigationTitle">The sources section of navigation.</param>
/// <param name="DocumentNavigationTitle">The document section of navigation.</param>
/// <param name="ResearchNavigationTitle">Compact research navigation label.</param>
/// <param name="LearningNavigationTitle">Compact learning navigation label.</param>
/// <param name="ImportFolder">The explicit source folder picker label.</param>
/// <param name="SourceTrustNotice">The source trust reminder shown before opening the folder picker.</param>
/// <param name="ScanComplete">Complete scan message with a document count placeholder.</param>
/// <param name="ScanIncomplete">Incomplete scan message.</param>
/// <param name="ScanUnreachable">Unavailable source message.</param>
/// <param name="ScanExcluded">Message shown for a selected but excluded source.</param>
/// <param name="ScanFailed">Failed scan message.</param>
/// <param name="ScanCancelled">Cancelled scan message.</param>
/// <param name="IndexPending">Message shown after grant commit when indexing needs a retry.</param>
/// <param name="IndexUnexpected">Message shown after grant commit when an unexpected index defect occurred.</param>
/// <param name="ImportIndexedNoPreview">Message shown when indexing committed but cancellation suppressed the new preview.</param>
/// <param name="CancelImport">The active folder-picker cancel action.</param>
/// <param name="OpenWorkspace">The explicit workspace folder action.</param>
/// <param name="Search">The local full-text search action.</param>
/// <param name="SearchPlaceholder">The bounded query hint.</param>
/// <param name="Reindex">The selected-source reconciliation action.</param>
/// <param name="Revoke">The selected-source revocation action.</param>
/// <param name="RetryCleanup">The action to retry derived-index cleanup for a revoked source.</param>
/// <param name="RevocationComplete">The safe message shown when revocation and cleanup complete.</param>
/// <param name="RevocationPending">The safe message shown when cleanup remains pending after revocation.</param>
/// <param name="RevocationUnknown">The safe message shown when the authoritative grant state is unknown.</param>
/// <param name="RevocationFailed">The safe message shown when revocation did not commit.</param>
/// <param name="RevocationUnexpected">The safe message shown for an unexpected revocation failure.</param>
/// <param name="RevocationUnexpectedComplete">The safe message shown when an unexpected failure occurred but cleanup completed.</param>
/// <param name="RevocationCancelled">The safe message shown when revocation is cancelled before commit.</param>
/// <param name="RevocationReauthorized">The safe message shown when cleanup is skipped after reauthorization.</param>
/// <param name="RevocationIndexUnknown">The safe message shown when pending index state could not be read during workspace opening.</param>
/// <param name="OpenResult">The revision-checked result action.</param>
/// <param name="Sources">The granted-source list heading.</param>
/// <param name="WorkspaceClosed">The no-workspace status.</param>
/// <param name="SearchResults">Localized result count.</param>
/// <param name="SearchResultSource">Localized source context shown for each search result.</param>
/// <param name="IndexRefreshed">Localized stale-revision result.</param>
/// <param name="MarkdownTab">The source document tab.</param>
/// <param name="SearchResultsTab">The search result tab.</param>
/// <param name="MarkdownUnsupported">Fallback label for unsupported Markdown content.</param>
/// <param name="MarkdownLimitReached">Notice shown when safe rendering limits are reached.</param>
/// <param name="MarkdownImageNotLoaded">Label shown instead of loading an image.</param>
/// <param name="ShutdownWaiting">Safe status displayed while shutdown cleanup remains incomplete.</param>
/// <param name="ShutdownFailed">Safe status displayed when cleanup failed and shutdown is refused.</param>
/// <param name="BrowseDocuments">Action that lists documents in the selected authorized source.</param>
/// <param name="OpenDocument">Action that opens the selected listed document.</param>
/// <param name="BrowseLoading">Status while listing the selected source.</param>
/// <param name="BrowseEmpty">Status for a complete source with no Markdown documents.</param>
/// <param name="BrowseIncomplete">Status when configured listing bounds were reached.</param>
/// <param name="BrowseUnavailable">Status when the authorized source cannot be read.</param>
/// <param name="BrowseFailed">Status for an unexpected listing or open failure.</param>
/// <param name="BrowseCancelled">Status when listing or opening was cancelled.</param>
/// <param name="BrowseRevoked">Status after the selected source grant is revoked.</param>
/// <param name="BrowseUnselected">Status when a workspace is open but no source is selected.</param>
/// <param name="BrowseOpening">Status while the selected listed document is opened.</param>
/// <param name="BrowseOpenUnavailable">Status when the selected candidate is no longer readable.</param>
/// <param name="BackDocument">Action that returns to the previously opened document.</param>
/// <param name="MarkdownLinkUnavailable">Status shown when a Markdown link cannot be safely opened.</param>
/// <param name="BrowseSourcePrefix">Prefix for the safe source name shown above the document tree.</param>
/// <param name="BrowseSourceFallback">Safe source label when the granted root has no final path segment.</param>
/// <param name="SearchAllSources">Label for searching all currently granted sources.</param>
/// <param name="SearchSelectedSources">Label for restricting search to checked sources.</param>
/// <param name="SearchSourceFilterHeading">Heading for the source filter.</param>
/// <param name="SearchNoSourcesSelected">Status shown when selected-source mode has no checked source.</param>
/// <param name="ThemeLabel">Accessible label for the window theme selector.</param>
/// <param name="ThemeSystem">Label for following the system theme.</param>
/// <param name="ThemeLight">Label for the light theme.</param>
/// <param name="ThemeDark">Label for the dark theme.</param>
/// <param name="RecentWorkspaces">Heading for recently opened workspaces in this application session.</param>
/// <param name="OpenRecentWorkspace">Explicit action to open the selected recent workspace.</param>
/// <param name="SetupEntry">Action that opens the guided workspace setup.</param>
/// <param name="SetupTitle">Title of the setup overlay.</param>
/// <param name="SetupWorkspaceStep">Heading for explicit workspace selection.</param>
/// <param name="SetupSourcesStep">Heading for the optional local source step.</param>
/// <param name="SetupSourcesExplanation">Explains that completed operations are not rolled back by closing setup.</param>
/// <param name="SetupFinish">Action to finish optional setup.</param>
/// <param name="SetupCancel">Action to close the setup overlay.</param>
/// <param name="SetupCancelOperation">Action to cancel the active shared operation.</param>
/// <param name="PanelClose">Close the active module.</param>
/// <param name="PanelResize">Resize the module panel.</param>
/// <param name="BacklinksHeading">Heading for explicit incoming links.</param>
public sealed record WorkspaceCopy(
    string AppTitle,
    string WorkspaceLabel,
    string LanguageButton,
    string EmptyTitle,
    string EmptyDescription,
    string PreviewWithoutWorkspace,
    string NavigationTitle,
    string SourceNavigationTitle,
    string DocumentNavigationTitle,
    string ResearchNavigationTitle,
    string LearningNavigationTitle,
    string ImportFolder,
    string SourceTrustNotice,
    string ScanComplete,
    string ScanIncomplete,
    string ScanUnreachable,
    string ScanExcluded,
    string ScanFailed,
    string ScanCancelled,
    string IndexPending,
    string IndexUnexpected,
    string ImportIndexedNoPreview,
    string CancelImport,
    string OpenWorkspace,
    string Search,
    string SearchPlaceholder,
    string Reindex,
    string Revoke,
    string RetryCleanup,
    string RevocationComplete,
    string RevocationPending,
    string RevocationUnknown,
    string RevocationFailed,
    string RevocationUnexpected,
    string RevocationUnexpectedComplete,
    string RevocationCancelled,
    string RevocationReauthorized,
    string RevocationIndexUnknown,
    string OpenResult,
    string Sources,
    string WorkspaceClosed,
    string SearchResults,
    string SearchResultSource,
    string IndexRefreshed,
    string MarkdownTab,
    string SearchResultsTab,
    string MarkdownUnsupported,
    string MarkdownLimitReached,
    string MarkdownImageNotLoaded,
    string ShutdownWaiting,
    string ShutdownFailed,
    string BrowseDocuments,
    string OpenDocument,
    string BrowseLoading,
    string BrowseEmpty,
    string BrowseIncomplete,
    string BrowseUnavailable,
    string BrowseFailed,
    string BrowseCancelled,
    string BrowseRevoked,
    string BrowseUnselected,
    string BrowseOpening,
    string BrowseOpenUnavailable,
    string BackDocument,
    string MarkdownLinkUnavailable,
    string BrowseSourcePrefix,
    string BrowseSourceFallback,
    string SearchAllSources,
    string SearchSelectedSources,
    string SearchSourceFilterHeading,
    string SearchNoSourcesSelected,
    string ThemeLabel,
    string ThemeSystem,
    string ThemeLight,
    string ThemeDark,
    string RecentWorkspaces,
    string OpenRecentWorkspace,
    string SetupEntry,
    string SetupTitle,
    string SetupWorkspaceStep,
    string SetupSourcesStep,
    string SetupSourcesExplanation,
    string SetupFinish,
    string SetupCancel,
    string SetupCancelOperation,
    string PanelClose,
    string PanelResize,
    string BacklinksHeading)
{
    /// <summary>Returns the shell text from the localized resources for the requested language.</summary>
    /// <param name="language">The selected interface language.</param>
    /// <returns>Localized labels for the workspace shell.</returns>
    public static WorkspaceCopy For(UiLanguage language)
    {
        var culture = language switch
        {
            UiLanguage.Deutsch => WorkspaceResources.GermanCulture,
            UiLanguage.English => WorkspaceResources.EnglishCulture,
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
        };

        return new WorkspaceCopy(
            WorkspaceResources.GetString(nameof(AppTitle), culture),
            WorkspaceResources.GetString(nameof(WorkspaceLabel), culture),
            WorkspaceResources.GetString(nameof(LanguageButton), culture),
            WorkspaceResources.GetString(nameof(EmptyTitle), culture),
            WorkspaceResources.GetString(nameof(EmptyDescription), culture),
            WorkspaceResources.GetString(nameof(PreviewWithoutWorkspace), culture),
            WorkspaceResources.GetString(nameof(NavigationTitle), culture),
            WorkspaceResources.GetString(nameof(SourceNavigationTitle), culture),
            WorkspaceResources.GetString(nameof(DocumentNavigationTitle), culture),
            WorkspaceResources.GetString(nameof(ResearchNavigationTitle), culture),
            WorkspaceResources.GetString(nameof(LearningNavigationTitle), culture),
            WorkspaceResources.GetString(nameof(ImportFolder), culture),
            WorkspaceResources.GetString(nameof(SourceTrustNotice), culture),
            WorkspaceResources.GetString(nameof(ScanComplete), culture),
            WorkspaceResources.GetString(nameof(ScanIncomplete), culture),
            WorkspaceResources.GetString(nameof(ScanUnreachable), culture),
            WorkspaceResources.GetString(nameof(ScanExcluded), culture),
            WorkspaceResources.GetString(nameof(ScanFailed), culture),
            WorkspaceResources.GetString(nameof(ScanCancelled), culture),
            WorkspaceResources.GetString(nameof(IndexPending), culture),
            WorkspaceResources.GetString(nameof(IndexUnexpected), culture),
            WorkspaceResources.GetString(nameof(ImportIndexedNoPreview), culture),
            WorkspaceResources.GetString(nameof(CancelImport), culture),
            WorkspaceResources.GetString(nameof(OpenWorkspace), culture),
            WorkspaceResources.GetString(nameof(Search), culture),
            WorkspaceResources.GetString(nameof(SearchPlaceholder), culture),
            WorkspaceResources.GetString(nameof(Reindex), culture),
            WorkspaceResources.GetString(nameof(Revoke), culture),
            WorkspaceResources.GetString(nameof(RetryCleanup), culture),
            WorkspaceResources.GetString(nameof(RevocationComplete), culture),
            WorkspaceResources.GetString(nameof(RevocationPending), culture),
            WorkspaceResources.GetString(nameof(RevocationUnknown), culture),
            WorkspaceResources.GetString(nameof(RevocationFailed), culture),
            WorkspaceResources.GetString(nameof(RevocationUnexpected), culture),
            WorkspaceResources.GetString(nameof(RevocationUnexpectedComplete), culture),
            WorkspaceResources.GetString(nameof(RevocationCancelled), culture),
            WorkspaceResources.GetString(nameof(RevocationReauthorized), culture),
            WorkspaceResources.GetString(nameof(RevocationIndexUnknown), culture),
            WorkspaceResources.GetString(nameof(OpenResult), culture),
            WorkspaceResources.GetString(nameof(Sources), culture),
            WorkspaceResources.GetString(nameof(WorkspaceClosed), culture),
            WorkspaceResources.GetString(nameof(SearchResults), culture),
            WorkspaceResources.GetString(nameof(SearchResultSource), culture),
            WorkspaceResources.GetString(nameof(IndexRefreshed), culture),
            WorkspaceResources.GetString(nameof(MarkdownTab), culture),
            WorkspaceResources.GetString(nameof(SearchResultsTab), culture),
            WorkspaceResources.GetString(nameof(MarkdownUnsupported), culture),
            WorkspaceResources.GetString(nameof(MarkdownLimitReached), culture),
            WorkspaceResources.GetString(nameof(MarkdownImageNotLoaded), culture),
            WorkspaceResources.GetString(nameof(ShutdownWaiting), culture),
            WorkspaceResources.GetString(nameof(ShutdownFailed), culture),
            WorkspaceResources.GetString(nameof(BrowseDocuments), culture),
            WorkspaceResources.GetString(nameof(OpenDocument), culture),
            WorkspaceResources.GetString(nameof(BrowseLoading), culture),
            WorkspaceResources.GetString(nameof(BrowseEmpty), culture),
            WorkspaceResources.GetString(nameof(BrowseIncomplete), culture),
            WorkspaceResources.GetString(nameof(BrowseUnavailable), culture),
            WorkspaceResources.GetString(nameof(BrowseFailed), culture),
            WorkspaceResources.GetString(nameof(BrowseCancelled), culture),
            WorkspaceResources.GetString(nameof(BrowseRevoked), culture),
            WorkspaceResources.GetString(nameof(BrowseUnselected), culture),
            WorkspaceResources.GetString(nameof(BrowseOpening), culture),
            WorkspaceResources.GetString(nameof(BrowseOpenUnavailable), culture),
            WorkspaceResources.GetString(nameof(BackDocument), culture),
            WorkspaceResources.GetString(nameof(MarkdownLinkUnavailable), culture),
            WorkspaceResources.GetString(nameof(BrowseSourcePrefix), culture),
            WorkspaceResources.GetString(nameof(BrowseSourceFallback), culture),
            WorkspaceResources.GetString(nameof(SearchAllSources), culture),
            WorkspaceResources.GetString(nameof(SearchSelectedSources), culture),
            WorkspaceResources.GetString(nameof(SearchSourceFilterHeading), culture),
            WorkspaceResources.GetString(nameof(SearchNoSourcesSelected), culture),
            WorkspaceResources.GetString(nameof(ThemeLabel), culture),
            WorkspaceResources.GetString(nameof(ThemeSystem), culture),
            WorkspaceResources.GetString(nameof(ThemeLight), culture),
            WorkspaceResources.GetString(nameof(ThemeDark), culture),
            WorkspaceResources.GetString(nameof(RecentWorkspaces), culture),
            WorkspaceResources.GetString(nameof(OpenRecentWorkspace), culture),
            WorkspaceResources.GetString(nameof(SetupEntry), culture),
            WorkspaceResources.GetString(nameof(SetupTitle), culture),
            WorkspaceResources.GetString(nameof(SetupWorkspaceStep), culture),
            WorkspaceResources.GetString(nameof(SetupSourcesStep), culture),
            WorkspaceResources.GetString(nameof(SetupSourcesExplanation), culture),
            WorkspaceResources.GetString(nameof(SetupFinish), culture),
            WorkspaceResources.GetString(nameof(SetupCancel), culture),
            WorkspaceResources.GetString(nameof(SetupCancelOperation), culture),
            WorkspaceResources.GetString(nameof(PanelClose), culture),
            WorkspaceResources.GetString(nameof(PanelResize), culture),
            WorkspaceResources.GetString(nameof(BacklinksHeading), culture));
    }
}
