using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>One human-confirmed relocation of an exact Markdown snapshot within its original grant.</summary>
public enum MarkdownSourceMoveStatus
{
    /// <summary>Destination confirmed to name the original object and bytes.</summary>
    Moved,
    /// <summary>Destination collision: no replacement occurred.</summary>
    AlreadyExists,
    /// <summary>Expected origin or parent no longer matches.</summary>
    Conflict,
    /// <summary>Human confirmation or current authority is missing.</summary>
    NotAuthorized,
    /// <summary>Unsupported path, identity, platform or filesystem.</summary>
    Unsupported,
    /// <summary>Cancelled before the rename.</summary>
    Cancelled,
    /// <summary>Could not perform the rename.</summary>
    Failed,
    /// <summary>Rename occurred but its result could not be confirmed; do not retry blindly.</summary>
    OutcomeUnknown
}

/// <summary>Explicit human-only relocation port, not reachable from models or MCP.</summary>
public interface IWorkspaceMarkdownSourceMoveStore
{
    /// <summary>The owning workspace.</summary>
    string WorkspaceId { get; }
    /// <summary>Revalidates and relocates one bound Markdown file, never replacing a destination.</summary>
    Task<MarkdownSourceMoveStatus> MoveFileAsync(MarkdownEditSnapshot snapshot, string destination,
        Func<bool> isCurrent, CancellationToken token);
}

/// <summary>Renaming and moving a Markdown file share the same no-replace authority boundary.</summary>
public sealed class MoveMarkdownSourceFile
{
    /// <summary>Requires confirmation of both paths, the observed source revision and current write grant.</summary>
    public async Task<MarkdownSourceMoveStatus> ExecuteAsync(IWorkspaceSourceGrantReader reader,
        IWorkspaceMarkdownSourceMoveStore store, MarkdownEditSnapshot snapshot, string destination,
        bool explicitlyConfirmed, Func<bool> isCurrent, CancellationToken token = default)
    {
        if (token.IsCancellationRequested) return MarkdownSourceMoveStatus.Cancelled;
        if (!explicitlyConfirmed || !isCurrent() || reader.WorkspaceId != store.WorkspaceId ||
            snapshot.Identity.WorkspaceId != store.WorkspaceId || snapshot.Identity.SourceId != snapshot.Grant.SourceId ||
            !snapshot.Grant.PermitsExplicitWrite) return MarkdownSourceMoveStatus.NotAuthorized;
        if (snapshot.NativeIdentity is null || !MarkdownEditPathPolicy.IsAllowedRoot(snapshot.Grant.Root) ||
            !MarkdownEditPathPolicy.IsAllowed(snapshot.Identity.RelativePath) || !MarkdownEditPathPolicy.IsAllowed(destination) ||
            string.Equals(destination, snapshot.Identity.RelativePath, StringComparison.Ordinal))
            return MarkdownSourceMoveStatus.Unsupported;
        try
        {
            var grants = await reader.ReadSourceGrantsAsync(store.WorkspaceId, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return MarkdownSourceMoveStatus.Cancelled;
            if (!isCurrent() || grants.Where(g => g.SourceId == snapshot.Grant.SourceId).ToArray() is not [var grant] ||
                grant != snapshot.Grant) return MarkdownSourceMoveStatus.NotAuthorized;
            return await store.MoveFileAsync(snapshot, destination, isCurrent, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return MarkdownSourceMoveStatus.Cancelled; }
    }
}
