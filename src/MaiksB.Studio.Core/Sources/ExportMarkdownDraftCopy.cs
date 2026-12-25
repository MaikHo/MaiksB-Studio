using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Separate user-selected copy outcome. No result authorizes overwriting the source.</summary>
public enum MarkdownDraftCopyStatus
{
    /// <summary>A new file was published without replacing an existing entry.</summary>
    Exported,
    /// <summary>The destination already exists and was not replaced.</summary>
    DestinationExists,
    /// <summary>The destination is not an allowed separate local copy.</summary>
    DestinationNotAllowed,
    /// <summary>The owning workspace or write grant is no longer current, or intent is missing.</summary>
    NotAuthorized,
    /// <summary>The raw draft cannot be encoded losslessly under the original policy.</summary>
    Unsupported,
    /// <summary>The user cancelled before publication.</summary>
    Cancelled,
    /// <summary>A copy could not be published safely.</summary>
    Failed,
    /// <summary>Publication occurred but visible destination verification failed. Do not retry blindly.</summary>
    OutcomeUnknown
}

/// <summary>Workspace-scoped publication of raw draft bytes as a distinct, new file only.</summary>
public interface IWorkspaceMarkdownDraftCopyStore
{
    /// <summary>Owner workspace identifier.</summary>
    string WorkspaceId { get; }

    /// <summary>Must verify grant and host admission immediately before no-replace publication.</summary>
    Task<MarkdownDraftCopyStatus> ExportDraftCopyAsync(SourceGrant expected, byte[] rawBytes,
        string destination, Func<bool> isCurrent, CancellationToken cancellationToken);
}

/// <summary>Explicit copy escape hatch even when the file changed. Never writes the original or clears its dirty state.</summary>
public sealed class ExportMarkdownDraftCopy
{
    /// <summary>Validates owner, grant and exact text encoding before handing off to the copy-only port.</summary>
    public async Task<MarkdownDraftCopyStatus> ExecuteAsync(IWorkspaceSourceGrantReader session,
        IWorkspaceMarkdownDraftCopyStore store, MarkdownEditSnapshot snapshot, string draft,
        string destination, bool explicitlyRequested, Func<bool> isCurrent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(isCurrent);
        if (cancellationToken.IsCancellationRequested) return MarkdownDraftCopyStatus.Cancelled;
        if (!explicitlyRequested || !isCurrent() || !snapshot.Grant.PermitsExplicitWrite ||
            store.WorkspaceId != snapshot.Identity.WorkspaceId || session.WorkspaceId != store.WorkspaceId)
            return MarkdownDraftCopyStatus.NotAuthorized;
        try
        {
            var scope = await session.ReadSourceGrantsAsync(store.WorkspaceId, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested) return MarkdownDraftCopyStatus.Cancelled;
            if (!isCurrent() || scope.Where(g => g.SourceId == snapshot.Grant.SourceId).ToArray() is not [var grant] ||
                grant != snapshot.Grant) return MarkdownDraftCopyStatus.NotAuthorized;
            var bytes = MarkdownDraftEncoding.TryEncode(draft, snapshot.HasUtf8Bom);
            if (bytes is null) return MarkdownDraftCopyStatus.Unsupported;
            if (cancellationToken.IsCancellationRequested) return MarkdownDraftCopyStatus.Cancelled;
            if (!isCurrent()) return MarkdownDraftCopyStatus.NotAuthorized;
            // Do not re-read/reinterpret the original text: the user is deliberately exporting a separate copy of the draft.
            return await store.ExportDraftCopyAsync(snapshot.Grant, bytes, destination, isCurrent, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return MarkdownDraftCopyStatus.Cancelled; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
        { return MarkdownDraftCopyStatus.Failed; }
    }
}
