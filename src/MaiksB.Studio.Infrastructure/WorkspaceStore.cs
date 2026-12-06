using Microsoft.Data.Sqlite;
using MaiksB.Studio.Core;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Persistence;

/// <summary>Small local store with separate authoritative workspace and rebuildable index files.</summary>
internal sealed class WorkspaceStore : IWorkspaceSession
{
    private const int MaxSourcesPerWorkspace = 512;
    private readonly WorkspaceDatabaseFiles _databases;
    private readonly WorkspaceId _workspaceId;
    private readonly WorkspaceValuesStore _values;
    private readonly DerivedIndexStore _derivedIndex;

    internal Func<CancellationToken, Task>? SearchQueryCompletedOverride { get; set; }

    private WorkspaceStore(WorkspaceDatabaseFiles databases, WorkspaceId workspaceId)
    {
        _databases = databases;
        _workspaceId = workspaceId;
        _values = new WorkspaceValuesStore(databases);
        _derivedIndex = new DerivedIndexStore(databases);
    }

    /// <summary>Opaque identity of the workspace to which this store is bound.</summary>
    public string Id => _workspaceId.Value;

    /// <summary>Opens or creates files under an explicit local data root and opaque ID.</summary>
    internal static Task<WorkspaceStore> OpenAsync(string localDataRoot, WorkspaceId workspaceId,
        CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var databases = WorkspaceDatabaseFiles.OpenAndInitialize(localDataRoot, workspaceId, cancellationToken);
        return new WorkspaceStore(databases, workspaceId);
    }, cancellationToken);

    /// <summary>Writes one authoritative key/value in a short transaction.</summary>
    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => _values.SetAsync(key, value, cancellationToken);

    /// <summary>Reads only the explicitly opened workspace; there is no default/global store.</summary>
    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => _values.GetAsync(key, cancellationToken);

    /// <summary>Executes caller writes atomically in the authoritative file; exceptions roll back.</summary>
    public Task WriteAsync(Action<WorkspaceWriteSession> write, CancellationToken cancellationToken = default) =>
        _values.WriteAsync(write, cancellationToken);

    /// <summary>Adds or replaces one derived index entry, never workspace content.</summary>
    public Task SetIndexEntryAsync(string key, string value, CancellationToken cancellationToken = default) => _derivedIndex.SetEntryAsync(key, value, cancellationToken);

    /// <summary>Reads one derived index entry.</summary>
    public Task<string?> GetIndexEntryAsync(string key, CancellationToken cancellationToken = default) => _derivedIndex.GetEntryAsync(key, cancellationToken);

    /// <summary>Clears only derived entries atomically; workspace data remains untouched.</summary>
    public Task RebuildIndexAsync(CancellationToken cancellationToken = default) => _derivedIndex.RebuildAsync(cancellationToken);

    /// <summary>Explicitly grants one source root in authoritative workspace storage.</summary>
    public Task GrantSourceAsync(string sourceId, string root, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var grant = _values.BeginGrant(sourceId, root, MaxSourcesPerWorkspace, cancellationToken);
        if (!grant.Existed) return;
        cancellationToken.ThrowIfCancellationRequested();
        _derivedIndex.DeleteSearchRows(sourceId);
        cancellationToken.ThrowIfCancellationRequested();
        _values.EnableGrant(sourceId, grant.Root, cancellationToken);
    }, cancellationToken);

    /// <summary>Disables one source in the authoritative workspace database.</summary>
    public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try { cancellationToken.ThrowIfCancellationRequested(); _values.DisableGrant(sourceId); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Removes stale derived records after authoritative revocation; safe to retry.</summary>
    public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_values.IsGrantEnabled(sourceId)) return SourceIndexCleanupDisposition.SkippedAfterReauthorization;
            _derivedIndex.DeleteSearchRows(sourceId);
            return SourceIndexCleanupDisposition.Completed;
        }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    });

    /// <summary>Reads source IDs with indexed rows from the explicitly bound derived database.</summary>
    public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId,
        CancellationToken cancellationToken = default) => Task.Run<IReadOnlyCollection<string>>(() =>
    {
        EnsureSearchWorkspace(workspaceId);
        try { return _derivedIndex.GetIndexedSourceIds(cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Replaces one source's derived records only after a complete scan of that same root.</summary>
    public Task IndexCompleteSourceAsync(string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        if (scan.Status != ScanStatus.Complete || scan.SourcePath is null) throw new InvalidOperationException("Nur ein vollständiger Scan darf abgeglichen werden.");
        var root = _values.GetEnabledRoot(sourceId);
        if (!SourcePathRules.SamePath(root, scan.SourcePath)) throw new InvalidOperationException("Scan und Freigabequelle stimmen nicht überein.");
        _derivedIndex.IndexCompleteSource(sourceId, scan, cancellationToken);
    }, cancellationToken);

    Task<IReadOnlyList<SourceGrant>> ISourceGrantStore.GetSourceGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) => Task.Run<IReadOnlyList<SourceGrant>>(() =>
    {
        EnsureWorkspace(workspaceId);
        return _values.GetGrants(cancellationToken);
    }, cancellationToken);

    Task ISourceGrantStore.GrantSourceAsync(string workspaceId, string sourceId, string root,
        CancellationToken cancellationToken)
    {
        EnsureWorkspace(workspaceId);
        return GrantSourceAsync(sourceId, root, cancellationToken);
    }

    async Task ISourceIndexer.IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
        CancellationToken cancellationToken)
    {
        EnsureWorkspace(workspaceId);
        try { await IndexCompleteSourceAsync(sourceId, scan, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException error)
        {
            throw new SourceIndexUnavailableException(error);
        }
    }

    /// <summary>Returns active grants from this workspace after checking the requested identity.</summary>
    public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => Task.Run<IReadOnlyCollection<string>>(() =>
    {
        EnsureSearchWorkspace(workspaceId);
        return GetEnabledSourceIds(cancellationToken);
    }, cancellationToken);

    /// <summary>Runs a bounded AND search within an explicit scope and rechecks active grants after querying.</summary>
    public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
        IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => Task.Run<IReadOnlyList<SearchHit>>(async () =>
    {
        EnsureSearchWorkspace(workspaceId);
        ArgumentNullException.ThrowIfNull(sourceScope);
        var expression = SearchExpression(query);
        SearchQueryRules.ValidateLimit(limit);
        var scope = sourceScope.ToHashSet(StringComparer.Ordinal);
        if (scope.Count == 0) return Array.Empty<SearchHit>();
        var initiallyEnabled = GetEnabledSourceIds(cancellationToken).Where(scope.Contains).ToArray();
        if (initiallyEnabled.Length == 0) return Array.Empty<SearchHit>();
        var hits = _derivedIndex.Search(_workspaceId.Value, expression, limit, initiallyEnabled);
        if (SearchQueryCompletedOverride is { } queryCompleted)
            await queryCompleted(cancellationToken).ConfigureAwait(false);
        var currentlyEnabled = GetEnabledSourceIds(cancellationToken).ToHashSet(StringComparer.Ordinal);
        return hits.Where(hit => scope.Contains(hit.SourceId) && currentlyEnabled.Contains(hit.SourceId)).Take(limit).ToArray();
    }, cancellationToken);

    private void EnsureWorkspace(string workspaceId)
    {
        if (!string.Equals(_workspaceId.Value, workspaceId, StringComparison.Ordinal))
            throw new InvalidOperationException("Der Suchadapter ist an einen anderen Workspace gebunden.");
    }

    private void EnsureSearchWorkspace(string workspaceId)
    {
        if (!string.Equals(_workspaceId.Value, workspaceId, StringComparison.Ordinal))
            throw new SearchWorkspaceMismatchException();
    }

    /// <summary>Returns enabled sources only; path remains local and is not suitable for logs.</summary>
    public Task<IReadOnlyList<SourceGrant>> GetEnabledSourcesAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<SourceGrant>>(() =>
        _values.GetEnabledGrants(cancellationToken), cancellationToken);

    private IReadOnlyList<string> GetEnabledSourceIds(CancellationToken cancellationToken) =>
        _values.GetEnabledSourceIds(MaxSourcesPerWorkspace, cancellationToken);
    private static string SearchExpression(string query) =>
        string.Join(" AND ", SearchQueryRules.ValidateQuery(query).Select(term => "\"" + term + "\""));

    /// <summary>Runs database I/O off the caller/UI thread through Task.Run APIs.</summary>
    internal string WorkspaceFilePath => _databases.WorkspaceFilePath;

    private static void ValidateKey(string key) => WorkspaceDatabaseFiles.ValidateKey(key);


    /// <summary>Test-only restricted writer callback; SQL and transaction ownership remain in WorkspaceValuesStore.</summary>
    public sealed class WorkspaceWriteSession
    {
        private readonly Action<string, string> _set;
        internal WorkspaceWriteSession(Action<string, string> set) => _set = set;
        public void Set(string key, string value) => _set(key, value);
    }
}
