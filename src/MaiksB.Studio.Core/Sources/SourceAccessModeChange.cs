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
