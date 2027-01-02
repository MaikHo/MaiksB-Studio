using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>One human-confirmed removal of an exact Markdown file, with private retained recovery.</summary>
public enum MarkdownSourceDeleteStatus
{
    /// <summary>The observed file was removed from its source and verified in private recovery.</summary>
    Removed,
    /// <summary>Original no longer matches before removal.</summary>
    Conflict,
    /// <summary>Human confirmation or current authority is missing.</summary>
    NotAuthorized,
    /// <summary>Unsupported identity, path, platform, filesystem or permissions.</summary>
    Unsupported,
    /// <summary>Cancelled before the native removal.</summary>
    Cancelled,
    /// <summary>Removal could not be completed.</summary>
    Failed,
    /// <summary>Removal occurred but the retained file could not be verified. No automatic retry.</summary>
    OutcomeUnknown
}

/// <summary>Relative private recovery location, never a source path or automatic restoration instruction.</summary>
public sealed record MarkdownSourceDeleteResult(MarkdownSourceDeleteStatus Status, string? RecoveryEntry = null);

/// <summary>Human-only workspace-bound capability, not a model or MCP tool.</summary>
public interface IWorkspaceMarkdownSourceDeleteStore
{
    /// <summary>Owning workspace identifier.</summary>
    string WorkspaceId { get; }
    /// <summary>Removes the exact file from the source without permanently deleting its contents.</summary>
    Task<MarkdownSourceDeleteResult> DeleteFileAsync(MarkdownEditSnapshot snapshot, Func<bool> isCurrent, CancellationToken token);
}

/// <summary>Explicitly confirmed single-file removal. Directory operations are separate.</summary>
public sealed class DeleteMarkdownSourceFile
{
    /// <summary>Checks confirmation, workspace, grant, path and original native identity.</summary>
    public async Task<MarkdownSourceDeleteResult> ExecuteAsync(IWorkspaceSourceGrantReader reader,
        IWorkspaceMarkdownSourceDeleteStore store, MarkdownEditSnapshot snapshot, bool explicitlyConfirmed,
        Func<bool> isCurrent, CancellationToken token = default)
    {
        if (token.IsCancellationRequested) return new(MarkdownSourceDeleteStatus.Cancelled);
        if (!explicitlyConfirmed || !isCurrent() || reader.WorkspaceId != store.WorkspaceId ||
            snapshot.Identity.WorkspaceId != store.WorkspaceId || snapshot.Identity.SourceId != snapshot.Grant.SourceId ||
            !snapshot.Grant.PermitsExplicitWrite) return new(MarkdownSourceDeleteStatus.NotAuthorized);
        if (snapshot.NativeIdentity is null || !MarkdownEditPathPolicy.IsAllowedRoot(snapshot.Grant.Root) ||
            !MarkdownEditPathPolicy.IsAllowed(snapshot.Identity.RelativePath)) return new(MarkdownSourceDeleteStatus.Unsupported);
        try
        {
            var grants = await reader.ReadSourceGrantsAsync(store.WorkspaceId, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return new(MarkdownSourceDeleteStatus.Cancelled);
            if (!isCurrent() || grants.Where(g => g.SourceId == snapshot.Grant.SourceId).ToArray() is not [var grant] ||
                grant != snapshot.Grant) return new(MarkdownSourceDeleteStatus.NotAuthorized);
            return await store.DeleteFileAsync(snapshot, isCurrent, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(MarkdownSourceDeleteStatus.Cancelled); }
    }
}
