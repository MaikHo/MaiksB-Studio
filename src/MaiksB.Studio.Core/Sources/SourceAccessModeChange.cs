namespace MaiksB.Studio.Core.Sources;

/// <summary>Result of a version-bound explicit source access change.</summary>
public enum SourceAccessModeChangeStatus
{
    /// <summary>Authority changed and the stored generation advanced.</summary>
    Changed,
    /// <summary>The exact current grant already has the confirmed mode.</summary>
    Unchanged,
    /// <summary>No current matching enabled authority; nothing changed.</summary>
    StaleOrUnavailable
}

/// <summary>The stored authority after a successful change or unchanged confirmation.</summary>
public sealed record SourceAccessModeChangeResult(SourceAccessModeChangeStatus Status, SourceGrant? Grant = null);

/// <summary>
/// Separate local human-action persistence capability, not part of the read, import, model or MCP contracts.
/// Callers must establish explicit UI confirmation, current workspace/session and refresh the source owner.
/// This port grants no filesystem operation.
/// </summary>
public interface ISourceAccessModeStore
{
    /// <summary>Updates only the exact active grant, using its current authority version; cancellation before commit leaves it unchanged.</summary>
    Task<SourceAccessModeChangeResult> ChangeAccessModeAsync(string workspaceId, SourceGrant expected,
        SourceAccessMode mode, CancellationToken cancellationToken);
}

/// <summary>Observed result of changing a local human-selected source and rebuilding its read owner.</summary>
public enum SourceAccessChangeDisposition
{
    /// <summary>No valid explicitly confirmed request; no storage or owner change.</summary>
    Rejected,
    /// <summary>Stored authority and matching source owner confirmed.</summary>
    Applied,
    /// <summary>Do not project a grant from this operation; reopen the workspace to verify its current authority.</summary>
    ReopenRequired
}

/// <summary>Safe outcome; only Applied exposes a grant ready for current presentation.</summary>
public sealed record SourceAccessChangeOutcome(SourceAccessChangeDisposition Disposition, SourceGrant? Grant = null);

/// <summary>Changes one explicitly confirmed local source's access mode, without touching source files or deleting index rows.</summary>
public sealed class ChangeSourceAccessMode
{
    /// <summary>
    /// Captures the selected workspace/owner, drains the old version's read resource, commits only the exact active
    /// grant and verifies the new owner. The host must hide old projections before calling and must recheck its
    /// activation/epochs before displaying the result. A rejected or unknown handoff is not an authorization.
    /// </summary>
    public async Task<SourceAccessChangeOutcome> ExecuteAsync(Workspaces.WorkspaceId selectedWorkspace,
        Workspaces.IWorkspaceSession session, Workspaces.IWorkspaceResources owner, SourceGrant selected,
        SourceAccessMode requestedMode, bool explicitlyConfirmed, Func<bool> isCurrent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(isCurrent);
        bool Current() => !cancellationToken.IsCancellationRequested && isCurrent() &&
            !owner.IsDisposed && owner is not Workspaces.IWorkspaceRetirementState { IsRetired: true };
        if (!explicitlyConfirmed || !ReferenceEquals(owner.Session, session) ||
            !string.Equals(selectedWorkspace.Value, session.Id, StringComparison.Ordinal) ||
            session is not ISourceAccessModeStore modeStore || !selected.IsEnabled ||
            selected.Generation < 0 || !Enum.IsDefined(selected.Formats) || !Enum.IsDefined(selected.AccessMode) ||
            !Enum.IsDefined(requestedMode) || selected.AccessMode == requestedMode || !Current() ||
            (requestedMode == SourceAccessMode.ReadWrite && owner.UnavailableSourceIds.Contains(selected.SourceId)))
            return new(SourceAccessChangeDisposition.Rejected);

        try
        {
            // An untrusted or ambiguous adapter projection must not cause a permission change.
            var before = (await session.GetSourceGrantsAsync(session.Id, cancellationToken).ConfigureAwait(false))
                .Where(grant => grant.SourceId == selected.SourceId).ToArray();
            if (before.Length != 1 || before[0] != selected || !Current())
                return new(SourceAccessChangeDisposition.ReopenRequired);
            await owner.StopAndDrainSourceAsync(selected.SourceId).ConfigureAwait(false);
            if (!Current()) return new(SourceAccessChangeDisposition.ReopenRequired);

            var changed = await modeStore.ChangeAccessModeAsync(session.Id, selected, requestedMode,
                cancellationToken).ConfigureAwait(false);
            var expected = selected with { AccessMode = requestedMode, Generation = checked(selected.Generation + 1) };
            if (changed.Status != SourceAccessModeChangeStatus.Changed || changed.Grant != expected || !Current())
                return new(SourceAccessChangeDisposition.ReopenRequired);

            var after = (await session.GetSourceGrantsAsync(session.Id, cancellationToken).ConfigureAwait(false))
                .Where(grant => grant.SourceId == selected.SourceId).ToArray();
            if (after.Length != 1 || after[0] != expected || !Current() || !owner.TryAddReconciler(expected))
                return new(SourceAccessChangeDisposition.ReopenRequired);
            if (!Current())
            {
                // A cancellation/retirement racing the re-add must not leave the hidden source's owner running.
                await owner.StopAndDrainSourceAsync(selected.SourceId).ConfigureAwait(false);
                return new(SourceAccessChangeDisposition.ReopenRequired);
            }
            return new(SourceAccessChangeDisposition.Applied, expected);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(SourceAccessChangeDisposition.ReopenRequired);
        }
        catch
        {
            // The grant may already be committed. Never infer the prior mode or re-enable an old resource.
            return new(SourceAccessChangeDisposition.ReopenRequired);
        }
    }
}
