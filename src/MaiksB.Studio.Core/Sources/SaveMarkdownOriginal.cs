using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Publication outcomes distinguish no effect from an observed or uncertain exchange.</summary>
public enum MarkdownOriginalSaveStatus
{
    /// <summary>The new original and displaced recovery entry were verified.</summary>
    Saved,
    /// <summary>No text change and no publication.</summary>
    Unchanged,
    /// <summary>Human intent or current authority is missing.</summary>
    NotAuthorized,
    /// <summary>Pre-exchange conflict; no publication was attempted.</summary>
    Conflict,
    /// <summary>Platform, file identity, metadata or format not supported.</summary>
    Unsupported,
    /// <summary>Cancelled before the exchange.</summary>
    Cancelled,
    /// <summary>The publication could not be completed.</summary>
    Failed,
    /// <summary>Exchange occurred; displaced revision did not match. Do not retry or rollback blindly.</summary>
    ConflictAfterExchange,
    /// <summary>Exchange occurred but the visible outcome could not be confirmed.</summary>
    OutcomeUnknown
}

/// <summary>Recovery entry is relative to the private workspace storage, never an arbitrary source path.</summary>
public sealed record MarkdownOriginalSaveResult(MarkdownOriginalSaveStatus Status,
    string? RecoveryEntry = null, MarkdownNativeEditIdentity? NativeIdentity = null, MarkdownEditSnapshot? ConfirmedSnapshot = null, string? UnsupportedReason = null);

/// <summary>Human-only workspace-bound capability for a prepared original-file publication.</summary>
public interface IWorkspaceMarkdownOriginalSaveStore
{
    /// <summary>Opaque owning workspace identifier.</summary>
    string WorkspaceId { get; }
    /// <summary>Checks authority and publishes the prepared candidate with recovery evidence.</summary>
    Task<MarkdownOriginalSaveResult> SaveOriginalAsync(PreparedMarkdownSave candidate,
        Func<bool> isCurrent, CancellationToken cancellationToken);
}

/// <summary>Revalidates the opened bytes and grant before offering a prepared candidate to the native writer.</summary>
public sealed class SaveMarkdownOriginal(PrepareMarkdownSave prepare)
{
    /// <summary>Requires explicit intent and a current owner; stale candidates must not be published.</summary>
    public async Task<MarkdownOriginalSaveResult> ExecuteAsync(IWorkspaceSourceGrantReader session,
        IWorkspaceMarkdownOriginalSaveStore store, MarkdownEditSnapshot snapshot,
        IReadOnlyList<SourceGrant> scope, string draft, bool explicitlyRequested,
        Func<bool> isCurrent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!explicitlyRequested || store.WorkspaceId != session.WorkspaceId ||
            store.WorkspaceId != snapshot.Identity.WorkspaceId || !isCurrent())
            return new(MarkdownOriginalSaveStatus.NotAuthorized);
        if (snapshot.NativeIdentity is null) return new(MarkdownOriginalSaveStatus.Unsupported);
        var prepared = await prepare.ExecuteAsync(session, store.WorkspaceId, snapshot, scope, draft,
            explicitlyRequested, isCurrent, cancellationToken).ConfigureAwait(false);
        if (prepared.Candidate is not { } candidate)
            return new(prepared.Disposition switch
            {
                MarkdownSavePreparationDisposition.Unchanged => MarkdownOriginalSaveStatus.Unchanged,
                MarkdownSavePreparationDisposition.NotAuthorized => MarkdownOriginalSaveStatus.NotAuthorized,
                MarkdownSavePreparationDisposition.Conflict => MarkdownOriginalSaveStatus.Conflict,
                MarkdownSavePreparationDisposition.Unsupported => MarkdownOriginalSaveStatus.Unsupported,
                MarkdownSavePreparationDisposition.Cancelled => MarkdownOriginalSaveStatus.Cancelled,
                _ => MarkdownOriginalSaveStatus.Failed
            });
        if (cancellationToken.IsCancellationRequested) return new(MarkdownOriginalSaveStatus.Cancelled);
        if (!isCurrent()) return new(MarkdownOriginalSaveStatus.NotAuthorized);
        var result = await store.SaveOriginalAsync(candidate, isCurrent, cancellationToken).ConfigureAwait(false);
        if (result.Status != MarkdownOriginalSaveStatus.Saved) return result;
        if (result.NativeIdentity is not { } native || result.RecoveryEntry is null ||
            !OpenedSourceDocumentIdentity.TryCreateFromContent(snapshot.Identity.WorkspaceId,
                snapshot.Identity.SourceId, snapshot.Identity.RelativePath,
                (snapshot.HasUtf8Bom ? "\uFEFF" : "") + draft, out var identity))
            return result with { Status = MarkdownOriginalSaveStatus.OutcomeUnknown, NativeIdentity = null };
        return result with { ConfirmedSnapshot = new MarkdownEditSnapshot(identity!, snapshot.Grant, draft,
            candidate.NewByteRevision, snapshot.HasUtf8Bom, native) };
    }
}
