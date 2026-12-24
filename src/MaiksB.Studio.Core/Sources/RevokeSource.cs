using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Result of the final adapter check and derived-index cleanup decision.</summary>
public enum SourceIndexCleanupDisposition
{
    /// <summary>The derived rows were removed, or there were no matching rows.</summary>
    Completed,
    /// <summary>The adapter found that the same source grant was active again and preserved its index.</summary>
    SkippedAfterReauthorization
}

/// <summary>Whether the authoritative workspace grant is known to be disabled.</summary>
public enum SourceRevocationCommitState
{
    /// <summary>No authoritative change was requested.</summary>
    NotAttempted,
    /// <summary>The selected grant was active and disabling it was acknowledged or verified.</summary>
    Confirmed,
    /// <summary>The grant was already disabled; cleanup can safely be resumed.</summary>
    AlreadyDisabled,
    /// <summary>The adapter confirms the grant remains enabled.</summary>
    NotCommitted,
    /// <summary>The adapter failed and a readback could not determine the authoritative state.</summary>
    Unknown
}

/// <summary>Derived index cleanup status after a source grant is disabled.</summary>
public enum SourceRevocationCleanupState
{
    /// <summary>No cleanup was safe or required.</summary>
    NotAttempted,
    /// <summary>The source owner drained and the derived index cleanup completed.</summary>
    Completed,
    /// <summary>Cleanup remains safe to retry after a known disable.</summary>
    Pending,
    /// <summary>A same-ID grant became active again, so deleting its index would be unsafe.</summary>
    SkippedAfterReauthorization,
    /// <summary>The owner could not confirm source quiescence; no index cleanup was attempted.</summary>
    QuiescenceUnconfirmed
}

/// <summary>Safe classification of an expected, cancelled, or unexpected failure in a revocation attempt.</summary>
public enum SourceRevocationFailureKind
{
    /// <summary>No failure occurred.</summary>
    None,
    /// <summary>A workspace persistence operation failed for a known storage reason.</summary>
    ExpectedPersistence,
    /// <summary>The caller requested cancellation.</summary>
    Cancelled,
    /// <summary>An unexpected adapter or program failure occurred.</summary>
    Unexpected
}

/// <summary>Typed result preserving separate grant and derived-index commit states.</summary>
public sealed record SourceRevocationResult(SourceRevocationCommitState CommitState,
    SourceRevocationCleanupState CleanupState, SourceRevocationFailureKind FailureKind,
    bool ScopeMatched = true, bool PresentationBoundaryFailed = false);

/// <summary>Coordinates one explicit workspace-bound grant revocation and its separately committed index cleanup.</summary>
public sealed class RevokeSource
{
    /// <summary>Disables the selected grant, asks the host to hide it, drains its captured owner, then cleans its derived index.</summary>
    /// <param name="session">The explicitly selected workspace session.</param>
    /// <param name="owner">The resource owner captured with that session; it is never replaced with a later workspace owner.</param>
    /// <param name="selectedGrant">The exact source grant selected by the host.</param>
    /// <param name="publishRevocation">UI boundary called immediately after disable is confirmed or its state is uncertain.</param>
    /// <param name="cancellationToken">Cancels grant persistence and derived cleanup. Owner drain remains awaited after revocation.</param>
    /// <returns>Commit and failure states without exposing adapter messages or paths.</returns>
    public async Task<SourceRevocationResult> ExecuteAsync(IWorkspaceSession session, IWorkspaceResources owner,
        SourceGrant selectedGrant, Func<SourceRevocationCommitState, Task> publishRevocation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(selectedGrant);
        ArgumentNullException.ThrowIfNull(publishRevocation);
        if (!ReferenceEquals(owner.Session, session))
            return new(SourceRevocationCommitState.NotAttempted, SourceRevocationCleanupState.NotAttempted,
                SourceRevocationFailureKind.None, ScopeMatched: false);
        if (cancellationToken.IsCancellationRequested)
            return new(SourceRevocationCommitState.NotAttempted, SourceRevocationCleanupState.NotAttempted,
                SourceRevocationFailureKind.Cancelled);

        IReadOnlyList<SourceGrant> grants;
        try
        {
            grants = await session.GetSourceGrantsAsync(session.Id, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(SourceRevocationCommitState.NotAttempted, SourceRevocationCleanupState.NotAttempted,
                SourceRevocationFailureKind.Cancelled);
        }
        catch (WorkspacePersistenceException)
        {
            return new(SourceRevocationCommitState.NotAttempted, SourceRevocationCleanupState.NotAttempted,
                SourceRevocationFailureKind.ExpectedPersistence);
        }
        catch
        {
            return new(SourceRevocationCommitState.NotAttempted, SourceRevocationCleanupState.NotAttempted,
                SourceRevocationFailureKind.Unexpected);
        }

        var storedGrant = grants.FirstOrDefault(grant => string.Equals(grant.SourceId, selectedGrant.SourceId, StringComparison.Ordinal));
        if (storedGrant is null || (storedGrant.IsEnabled && !storedGrant.SameVersion(selectedGrant)) || !SourcePathRules.SamePath(storedGrant.Root, selectedGrant.Root))
            return new(SourceRevocationCommitState.NotAttempted, SourceRevocationCleanupState.NotAttempted,
                SourceRevocationFailureKind.None, ScopeMatched: false);
        if (!selectedGrant.IsEnabled && storedGrant.IsEnabled)
            return new(SourceRevocationCommitState.NotAttempted, SourceRevocationCleanupState.SkippedAfterReauthorization,
                SourceRevocationFailureKind.None);

        var commitState = storedGrant.IsEnabled
            ? SourceRevocationCommitState.Confirmed
            : SourceRevocationCommitState.AlreadyDisabled;
        var failureKind = SourceRevocationFailureKind.None;
        if (storedGrant.IsEnabled)
        {
            try
            {
                if (session is IVersionedSourceGrantStore versioned)
                    await versioned.DisableGrantAsync(storedGrant, cancellationToken).ConfigureAwait(false);
                else
                    await session.DisableSourceAsync(selectedGrant.SourceId, cancellationToken).ConfigureAwait(false);
                commitState = SourceRevocationCommitState.Confirmed;
            }
            catch (Exception error)
            {
                failureKind = ClassifyFailure(error, cancellationToken);
                commitState = await ResolveCommitStateAsync(session, selectedGrant.SourceId).ConfigureAwait(false);
                if (commitState == SourceRevocationCommitState.NotCommitted)
                    return new(commitState, SourceRevocationCleanupState.NotAttempted, failureKind);
                if (commitState == SourceRevocationCommitState.Unknown)
                {
                    var callbackFailed = await TryPublishAsync(publishRevocation, commitState).ConfigureAwait(false);
                    var drainConfirmed = await TryDrainAsync(owner, selectedGrant.SourceId).ConfigureAwait(false);
                    return new(commitState,
                        drainConfirmed ? SourceRevocationCleanupState.NotAttempted : SourceRevocationCleanupState.QuiescenceUnconfirmed,
                        failureKind == SourceRevocationFailureKind.None ? SourceRevocationFailureKind.Unexpected : failureKind,
                        PresentationBoundaryFailed: callbackFailed);
                }
            }
        }

        var presentationFailed = await TryPublishAsync(publishRevocation, commitState).ConfigureAwait(false);
        if (!await TryDrainAsync(owner, selectedGrant.SourceId).ConfigureAwait(false))
            return new(commitState, SourceRevocationCleanupState.QuiescenceUnconfirmed,
                SourceRevocationFailureKind.Unexpected, PresentationBoundaryFailed: presentationFailed);

        if (cancellationToken.IsCancellationRequested)
            return new(commitState, SourceRevocationCleanupState.Pending, SourceRevocationFailureKind.Cancelled,
                PresentationBoundaryFailed: presentationFailed);

        try
        {
            var currentGrants = await session.GetSourceGrantsAsync(session.Id, CancellationToken.None).ConfigureAwait(false);
            if (currentGrants.Any(grant => grant.IsEnabled &&
                    string.Equals(grant.SourceId, selectedGrant.SourceId, StringComparison.Ordinal)))
                return new(commitState, SourceRevocationCleanupState.SkippedAfterReauthorization,
                    failureKind, PresentationBoundaryFailed: presentationFailed);
        }
        catch (WorkspacePersistenceException)
        {
            return new(commitState, SourceRevocationCleanupState.Pending, SourceRevocationFailureKind.ExpectedPersistence,
                PresentationBoundaryFailed: presentationFailed);
        }
        catch
        {
            return new(commitState, SourceRevocationCleanupState.Pending, SourceRevocationFailureKind.Unexpected,
                PresentationBoundaryFailed: presentationFailed);
        }

        try
        {
            var cleanupDisposition = await session.CleanupRevokedSourceAsync(selectedGrant.SourceId, cancellationToken).ConfigureAwait(false);
            return new(commitState,
                cleanupDisposition == SourceIndexCleanupDisposition.SkippedAfterReauthorization
                    ? SourceRevocationCleanupState.SkippedAfterReauthorization
                    : SourceRevocationCleanupState.Completed, failureKind,
                PresentationBoundaryFailed: presentationFailed);
        }
        catch (Exception error)
        {
            var cleanupFailure = ClassifyFailure(error, cancellationToken);
            return new(commitState, SourceRevocationCleanupState.Pending,
                cleanupFailure == SourceRevocationFailureKind.None ? SourceRevocationFailureKind.Unexpected : cleanupFailure,
                PresentationBoundaryFailed: presentationFailed);
        }
    }

    private static async Task<SourceRevocationCommitState> ResolveCommitStateAsync(IWorkspaceSession session, string sourceId)
    {
        try
        {
            var grants = await session.GetSourceGrantsAsync(session.Id, CancellationToken.None).ConfigureAwait(false);
            var grant = grants.FirstOrDefault(item => string.Equals(item.SourceId, sourceId, StringComparison.Ordinal));
            return grant switch
            {
                { IsEnabled: false } => SourceRevocationCommitState.AlreadyDisabled,
                { IsEnabled: true } => SourceRevocationCommitState.NotCommitted,
                _ => SourceRevocationCommitState.Unknown
            };
        }
        catch { return SourceRevocationCommitState.Unknown; }
    }

    private static async Task<bool> TryPublishAsync(Func<SourceRevocationCommitState, Task> publish,
        SourceRevocationCommitState state)
    {
        try { await publish(state).ConfigureAwait(false); return false; }
        catch { return true; }
    }

    private static async Task<bool> TryDrainAsync(IWorkspaceResources owner, string sourceId)
    {
        try { await owner.StopAndDrainSourceAsync(sourceId).ConfigureAwait(false); return true; }
        catch { return false; }
    }

    private static SourceRevocationFailureKind ClassifyFailure(Exception error, CancellationToken cancellationToken) =>
        error is OperationCanceledException && cancellationToken.IsCancellationRequested
            ? SourceRevocationFailureKind.Cancelled
            : error is WorkspacePersistenceException
                ? SourceRevocationFailureKind.ExpectedPersistence
                : SourceRevocationFailureKind.Unexpected;
}
