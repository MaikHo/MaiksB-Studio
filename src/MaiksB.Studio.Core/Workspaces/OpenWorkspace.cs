using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Prepares one explicitly selected workspace without publishing it to a presentation host.</summary>
public sealed class OpenWorkspace
{
    private readonly IWorkspaceIdentityResolver _identities;
    private readonly IWorkspaceSessionFactory _sessions;
    private readonly IWorkspaceResourcesFactory _resources;

    /// <summary>Creates the UI-independent workspace-opening workflow from explicit identity and adapter ports.</summary>
    public OpenWorkspace(IWorkspaceIdentityResolver identities, IWorkspaceSessionFactory sessions,
        IWorkspaceResourcesFactory resources)
    {
        _identities = identities ?? throw new ArgumentNullException(nameof(identities));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
    }

    /// <summary>Resolves identity, opens the bound session, applies scope exclusions, and prepares host resources.</summary>
    public async Task<WorkspaceOpenPreparation> PrepareAsync(string selectedRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selectedRoot);
        cancellationToken.ThrowIfCancellationRequested();
        var identity = await _identities.ResolveAsync(selectedRoot, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SourcePathRules.SamePath(identity.Root, selectedRoot)) throw new WorkspaceOpenRejectedException();
        var session = await _sessions.OpenAsync(identity.Root, identity.Id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(session.Id, identity.Id.Value, StringComparison.Ordinal))
            throw new WorkspaceOpenRejectedException();

        var grants = await session.GetSourceGrantsAsync(session.Id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var visible = new List<SourceGrant>(grants.Count);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grant in grants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!grant.IsEnabled) continue;
            if (!SourcePathRules.Overlaps(identity.Root, grant.Root))
            {
                visible.Add(grant);
                continue;
            }

            excluded.Add(grant.SourceId);
            try
            {
                await session.DisableSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (WorkspacePersistenceException) { /* Keep the unsafe grant excluded; retry cleanup only after its owner drains. */ }
            cancellationToken.ThrowIfCancellationRequested();
        }

        var persistedGrants = await session.GetSourceGrantsAsync(session.Id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var disabled = persistedGrants.Where(grant => !grant.IsEnabled).ToArray();
        var cleanupStateUnknown = false;
        IReadOnlyList<SourceGrant> cleanupCandidates = [];
        if (disabled.Length > 0)
        {
            try
            {
                var indexedSources = await session.GetIndexedSourceIdsAsync(session.Id, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var indexedIds = indexedSources.ToHashSet(StringComparer.Ordinal);
                cleanupCandidates = disabled.Where(grant => indexedIds.Contains(grant.SourceId)).ToArray();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (WorkspacePersistenceException)
            {
                cleanupStateUnknown = true;
                cleanupCandidates = disabled;
            }
        }
        var resources = _resources.Create(session, Array.AsReadOnly(visible.ToArray()), cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(resources.Session, session)) throw new WorkspaceOpenRejectedException();
            return new WorkspaceOpenPreparation(identity.Root, identity.Id, Array.AsReadOnly(visible.ToArray()),
                Array.AsReadOnly(cleanupCandidates.ToArray()), cleanupStateUnknown,
                Array.AsReadOnly(excluded.ToArray()), resources);
        }
        catch
        {
            await resources.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
