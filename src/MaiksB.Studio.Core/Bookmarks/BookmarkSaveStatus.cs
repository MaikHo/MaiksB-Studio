namespace MaiksB.Studio.Core.Bookmarks;

/// <summary>Safe result of trying to persist one workspace-bound bookmark reference.</summary>
public enum BookmarkSaveStatus
{
    /// <summary>The reference was stored or updated in the authoritative workspace database.</summary>
    Saved,
    /// <summary>The active session is not the workspace that produced the opened-document reference.</summary>
    WorkspaceMismatch,
    /// <summary>The source grant was not active in the authoritative transaction.</summary>
    SourceNotAuthorized
}
