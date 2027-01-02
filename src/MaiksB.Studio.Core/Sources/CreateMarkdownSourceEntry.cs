using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>One human-requested new entry, never an overwrite or recursive creation.</summary>
public enum MarkdownSourceEntryKind
{
    /// <summary>A new empty Markdown document.</summary>
    MarkdownFile,
    /// <summary>A new empty directory.</summary>
    Directory
}

/// <summary>Actual creation outcome; uncertain visibility is not success.</summary>
public enum MarkdownSourceCreateStatus
{
    /// <summary>The new entry was created and the visible identity confirmed.</summary>
    Created,
    /// <summary>A destination entry already exists; it was not replaced.</summary>
    AlreadyExists,
    /// <summary>The request or current grant is not authorized.</summary>
    NotAuthorized,
    /// <summary>The path or platform is unsupported.</summary>
    Unsupported,
    /// <summary>Cancelled before the native create operation.</summary>
    Cancelled,
    /// <summary>Creation did not complete successfully.</summary>
    Failed,
    /// <summary>Creation occurred but the visible destination could not be verified.</summary>
    OutcomeUnknown
}

/// <summary>Explicit workspace-bound new-entry capability; not exposed to MCP or models.</summary>
public interface IWorkspaceMarkdownSourceCreateStore
{
    /// <summary>Owning workspace identifier.</summary>
    string WorkspaceId { get; }
    /// <summary>Revalidates the grant and creates exactly one entry without overwriting existing names.</summary>
    Task<MarkdownSourceCreateStatus> CreateEntryAsync(SourceGrant expected, string relativePath,
        MarkdownSourceEntryKind kind, Func<bool> isCurrent, CancellationToken token);
}

/// <summary>Source entry creation requires explicit human intent and an exact current grant.</summary>
public sealed class CreateMarkdownSourceEntry
{
    /// <summary>Validates the request before passing it to the workspace-bound native port.</summary>
    public async Task<MarkdownSourceCreateStatus> ExecuteAsync(IWorkspaceSourceGrantReader reader,
        IWorkspaceMarkdownSourceCreateStore store, string workspaceId, SourceGrant expected, string relativePath,
        MarkdownSourceEntryKind kind, bool explicitlyRequested, Func<bool> isCurrent, CancellationToken token = default)
    {
        if (token.IsCancellationRequested) return MarkdownSourceCreateStatus.Cancelled;
        if (!explicitlyRequested || !isCurrent() || reader.WorkspaceId != workspaceId ||
            store.WorkspaceId != workspaceId || !expected.PermitsExplicitWrite)
            return MarkdownSourceCreateStatus.NotAuthorized;
        if (!Enum.IsDefined(kind) || !MarkdownEditPathPolicy.IsAllowedRoot(expected.Root) ||
            !(kind == MarkdownSourceEntryKind.MarkdownFile ? MarkdownEditPathPolicy.IsAllowed(relativePath)
                : MarkdownEditPathPolicy.IsAllowedDirectory(relativePath)))
            return MarkdownSourceCreateStatus.Unsupported;
        try
        {
            var grants = await reader.ReadSourceGrantsAsync(workspaceId, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return MarkdownSourceCreateStatus.Cancelled;
            if (!isCurrent() || grants.Where(g => g.SourceId == expected.SourceId).ToArray() is not [var current] || current != expected)
                return MarkdownSourceCreateStatus.NotAuthorized;
            return await store.CreateEntryAsync(expected, relativePath, kind, isCurrent, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        { return MarkdownSourceCreateStatus.Cancelled; }
    }
}
