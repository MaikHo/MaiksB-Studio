namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Opaque identity resolved from the user's explicit workspace selection.</summary>
public sealed record WorkspaceIdentityResolution(string Root, WorkspaceId Id);

/// <summary>Resolves or atomically creates the identity marker for one explicitly selected root.</summary>
public interface IWorkspaceIdentityResolver
{
    /// <summary>Resolves the persisted identity or atomically creates its marker below the explicit root.</summary>
    Task<WorkspaceIdentityResolution> ResolveAsync(string selectedRoot, CancellationToken cancellationToken);
}
