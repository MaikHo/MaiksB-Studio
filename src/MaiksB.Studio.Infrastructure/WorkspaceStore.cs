using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using MaiksB.Studio.Core;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Persistence;

/// <summary>Small local store with separate authoritative workspace and rebuildable index files.</summary>
public sealed class WorkspaceStore : IWorkspaceSession
{
    private const int SchemaVersion = 3;
    private const int MaxSourcesPerWorkspace = 512;
    private const int LegacySchemaVersion = 1;
    private static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(2);
    private readonly string _workspacePath;
    private readonly string _indexPath;
    private readonly WorkspaceId _workspaceId;

    internal Func<CancellationToken, Task>? SearchQueryCompletedOverride { get; set; }

    private WorkspaceStore(string workspacePath, string indexPath, WorkspaceId workspaceId)
    {
        _workspacePath = workspacePath;
        _indexPath = indexPath;
        _workspaceId = workspaceId;
    }

    /// <summary>Opaque identity of the workspace to which this store is bound.</summary>
    public string Id => _workspaceId.Value;

    /// <summary>Opens or creates files under an explicit local data root and opaque ID.</summary>
    public static Task<WorkspaceStore> OpenAsync(string localDataRoot, WorkspaceId workspaceId,
        CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(localDataRoot);
        if (string.IsNullOrEmpty(workspaceId.Value))
            throw new ArgumentException("Eine gültige Workspace-ID ist erforderlich.", nameof(workspaceId));

        var directory = Path.Combine(Path.GetFullPath(localDataRoot), workspaceId.Value);
        Directory.CreateDirectory(directory);
        var workspacePath = Path.Combine(directory, "workspace.sqlite");
        var indexPath = Path.Combine(directory, "index.sqlite");

        // Inspect all files already present before creating a missing counterpart.
        if (File.Exists(workspacePath)) ValidateDatabase(workspacePath, workspaceId, DatabaseKind.Workspace);
        if (File.Exists(indexPath)) ValidateDatabase(indexPath, workspaceId, DatabaseKind.Index);

        Initialize(workspacePath, workspaceId, DatabaseKind.Workspace);
        Initialize(indexPath, workspaceId, DatabaseKind.Index);
        return new WorkspaceStore(workspacePath, indexPath, workspaceId);
    }, cancellationToken);

    /// <summary>Writes one authoritative key/value in a short transaction.</summary>
    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace);
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO workspace_values(key, value) VALUES($key, $value) " +
                              "ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);

    /// <summary>Reads only the explicitly opened workspace; there is no default/global store.</summary>
    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ValidateKey(key);
        using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }, cancellationToken);

    /// <summary>Executes caller writes atomically in the authoritative file; exceptions roll back.</summary>
    public Task WriteAsync(Action<WorkspaceWriteSession> write, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(write);
        using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace);
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            write(new WorkspaceWriteSession(connection, transaction));
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }, cancellationToken);

    /// <summary>Adds or replaces one derived index entry, never workspace content.</summary>
    public Task SetIndexEntryAsync(string key, string value, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var connection = OpenVerified(_indexPath, DatabaseKind.Index);
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO index_entries(key, value) VALUES($key, $value) " +
                              "ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);

    /// <summary>Reads one derived index entry.</summary>
    public Task<string?> GetIndexEntryAsync(string key, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ValidateKey(key);
        using var connection = OpenVerified(_indexPath, DatabaseKind.Index);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM index_entries WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }, cancellationToken);

    /// <summary>Clears only derived entries atomically; workspace data remains untouched.</summary>
    public Task RebuildIndexAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenVerified(_indexPath, DatabaseKind.Index);
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM index_entries; DELETE FROM search_fts;";
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);

    /// <summary>Explicitly grants one source root in authoritative workspace storage.</summary>
    public Task GrantSourceAsync(string sourceId, string root, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ValidateSource(sourceId, root);
        var fullRoot = Path.GetFullPath(root);
        var existed = false;
        cancellationToken.ThrowIfCancellationRequested();
        using (var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace))
        using (var transaction = connection.BeginTransaction(deferred: false))
        {
            using var lookup = connection.CreateCommand(); lookup.Transaction = transaction;
            lookup.CommandText = "SELECT root FROM source_grants WHERE source_id=$id;"; lookup.Parameters.AddWithValue("$id", sourceId);
            var previousRoot = lookup.ExecuteScalar() as string;
            if (previousRoot is not null)
            {
                if (!SourcePathRules.SamePath(previousRoot, fullRoot))
                    throw new InvalidOperationException("Eine Quellen-ID ist unveränderlich an ihre ausgewählte Wurzel gebunden.");
                fullRoot = previousRoot;
            }
            using (var count = connection.CreateCommand())
            {
                count.Transaction = transaction;
                count.CommandText = "SELECT COUNT(*) FROM source_grants WHERE enabled=1 AND source_id<>$id;";
                count.Parameters.AddWithValue("$id", sourceId);
                if (Convert.ToInt32(count.ExecuteScalar()) >= MaxSourcesPerWorkspace)
                    throw new InvalidOperationException("Der Arbeitsbereich hat die maximale Anzahl an aktiven Quellen erreicht.");
            }
            existed = previousRoot is not null;
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            cancellationToken.ThrowIfCancellationRequested();
            command.CommandText = existed
                ? "UPDATE source_grants SET enabled=0 WHERE source_id=$id;"
                : "INSERT INTO source_grants(source_id,root,enabled) VALUES($id,$root,1);";
            command.Parameters.AddWithValue("$id", sourceId); command.Parameters.AddWithValue("$root", fullRoot); command.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        if (existed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var index = OpenVerified(_indexPath, DatabaseKind.Index))
            using (var cleanup = index.CreateCommand())
            {
                cleanup.CommandText = "DELETE FROM search_fts WHERE source_id=$id;";
                cleanup.Parameters.AddWithValue("$id", sourceId); cleanup.ExecuteNonQuery();
            }
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace);
            using var activate = connection.CreateCommand(); activate.CommandText = "UPDATE source_grants SET enabled=1 WHERE source_id=$id AND root=$root;";
            activate.Parameters.AddWithValue("$id", sourceId); activate.Parameters.AddWithValue("$root", fullRoot);
            cancellationToken.ThrowIfCancellationRequested();
            activate.ExecuteNonQuery();
        }
    }, cancellationToken);

    /// <summary>Disables one source in the authoritative workspace database.</summary>
    public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try
        {
            using (var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace))
            using (var transaction = connection.BeginTransaction(deferred: false))
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction; command.CommandText = "UPDATE source_grants SET enabled=0 WHERE source_id=$id;";
                command.Parameters.AddWithValue("$id", sourceId); command.ExecuteNonQuery(); transaction.Commit();
            }
        }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Removes stale derived records after authoritative revocation; safe to retry.</summary>
    public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsSourceEnabled(sourceId)) return SourceIndexCleanupDisposition.SkippedAfterReauthorization;
            using var index = OpenVerified(_indexPath, DatabaseKind.Index);
            using var cleanup = index.CreateCommand(); cleanup.CommandText = "DELETE FROM search_fts WHERE source_id=$id;";
            cleanup.Parameters.AddWithValue("$id", sourceId); cleanup.ExecuteNonQuery();
            return SourceIndexCleanupDisposition.Completed;
        }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw ExplainSqliteError(exception); }
    });

    /// <summary>Reads source IDs with indexed rows from the explicitly bound derived database.</summary>
    public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId,
        CancellationToken cancellationToken = default) => Task.Run<IReadOnlyCollection<string>>(() =>
    {
        EnsureSearchWorkspace(workspaceId);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var index = OpenVerified(_indexPath, DatabaseKind.Index);
            using var command = index.CreateCommand();
            command.CommandText = "SELECT DISTINCT source_id FROM search_fts ORDER BY source_id;";
            using var reader = command.ExecuteReader();
            var sourceIds = new List<string>();
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                sourceIds.Add(reader.GetString(0));
            }
            return sourceIds;
        }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Replaces one source's derived records only after a complete scan of that same root.</summary>
    public Task IndexCompleteSourceAsync(string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        if (scan.Status != ScanStatus.Complete || scan.SourcePath is null) throw new InvalidOperationException("Nur ein vollständiger Scan darf abgeglichen werden.");
        var root = GetEnabledSourceRoot(sourceId);
        if (!SourcePathRules.SamePath(root, scan.SourcePath)) throw new InvalidOperationException("Scan und Freigabequelle stimmen nicht überein.");
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenVerified(_indexPath, DatabaseKind.Index);
        using var transaction = connection.BeginTransaction(deferred: false);
        Execute(connection, transaction, "DELETE FROM search_fts WHERE source_id=$id;", ("$id", sourceId));
        foreach (var document in scan.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.RelativePath.Length > 1024) throw new InvalidOperationException("Relativer Dokumentpfad überschreitet das Indexlimit.");
            var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document.Content))).ToLowerInvariant();
            Execute(connection, transaction, "INSERT INTO search_fts(source_id,relative_path,revision,content) VALUES($id,$path,$rev,$content);",
                ("$id", sourceId), ("$path", document.RelativePath), ("$rev", revision), ("$content", document.Content));
        }
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);

    private bool IsSourceEnabled(string sourceId)
    {
        using var workspace = OpenVerified(_workspacePath, DatabaseKind.Workspace);
        using var command = workspace.CreateCommand();
        command.CommandText = "SELECT 1 FROM source_grants WHERE source_id=$id AND enabled=1 LIMIT 1;";
        command.Parameters.AddWithValue("$id", sourceId);
        return command.ExecuteScalar() is not null;
    }

    Task<IReadOnlyList<SourceGrant>> ISourceGrantStore.GetSourceGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) => Task.Run<IReadOnlyList<SourceGrant>>(() =>
    {
        EnsureWorkspace(workspaceId);
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT source_id,root,enabled FROM source_grants ORDER BY source_id;";
        using var reader = command.ExecuteReader();
        var grants = new List<SourceGrant>();
        while (reader.Read()) grants.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2) == 1));
        return grants;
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
        using var index = OpenVerified(_indexPath, DatabaseKind.Index);
        using var command = index.CreateCommand();
        var sourceParameters = initiallyEnabled.Select((_, i) => "$source" + i).ToArray();
        command.CommandText = $"SELECT f.source_id,f.relative_path,f.revision,snippet(search_fts,3,'[',']','…',12) FROM search_fts f WHERE search_fts MATCH $q AND f.source_id IN ({string.Join(",", sourceParameters)}) ORDER BY rank LIMIT $limit;";
        command.Parameters.AddWithValue("$q", expression); command.Parameters.AddWithValue("$limit", limit);
        for (var i = 0; i < initiallyEnabled.Length; i++) command.Parameters.AddWithValue(sourceParameters[i], initiallyEnabled[i]);
        var hits = new List<SearchHit>(); using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var snippet = reader.GetString(3);
            if (snippet.Length > 320) snippet = snippet[..320];
            hits.Add(new SearchHit(_workspaceId.Value, reader.GetString(0), reader.GetString(1), reader.GetString(2), snippet));
        }
        reader.Close();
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
    {
        using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace); using var command = connection.CreateCommand();
        command.CommandText = "SELECT source_id,root FROM source_grants WHERE enabled=1 ORDER BY source_id;";
        using var reader = command.ExecuteReader(); var list = new List<SourceGrant>(); while (reader.Read()) list.Add(new(reader.GetString(0), reader.GetString(1), true)); return list;
    }, cancellationToken);

    private string GetEnabledSourceRoot(string id)
    {
        using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace); using var command = connection.CreateCommand();
        command.CommandText = "SELECT root FROM source_grants WHERE source_id=$id AND enabled=1;"; command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string ?? throw new InvalidOperationException("Quelle ist nicht freigegeben.");
    }
    private IReadOnlyList<string> GetEnabledSourceIds(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenVerified(_workspacePath, DatabaseKind.Workspace);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT source_id FROM source_grants WHERE enabled=1 ORDER BY source_id LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", MaxSourcesPerWorkspace);
        using var reader = command.ExecuteReader();
        var ids = new List<string>(); while (reader.Read()) ids.Add(reader.GetString(0)); return ids;
    }
    private static void ValidateSource(string id, string root)
    { if (!Guid.TryParseExact(id, "N", out _) || string.IsNullOrWhiteSpace(root)) throw new ArgumentException("Ungültige Quellenidentität oder Wurzel."); }
    private static string SearchExpression(string query) =>
        string.Join(" AND ", SearchQueryRules.ValidateQuery(query).Select(term => "\"" + term + "\""));

    /// <summary>Runs database I/O off the caller/UI thread through Task.Run APIs.</summary>
    public string WorkspaceFilePath => _workspacePath;

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = (int)BusyTimeout.TotalSeconds
        }.ToString());
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA busy_timeout = {(int)BusyTimeout.TotalMilliseconds}; PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private SqliteConnection OpenVerified(string path, DatabaseKind expectedKind)
    {
        try
        {
            var connection = Open(path, SqliteOpenMode.ReadWrite);
            try
            {
                var version = ReadSchemaVersion(connection);
                if (version != SchemaVersion)
                    throw UnsupportedSchema(version);
                ValidateCurrentSchema(connection, _workspaceId, expectedKind);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (WorkspaceDatabaseException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            throw ExplainSqliteError(exception);
        }
    }

    private static void ValidateDatabase(string path, WorkspaceId id, DatabaseKind kind)
    {
        // A zero-byte file is demonstrably empty. SQLite will initialize it after the pair preflight.
        if (new FileInfo(path).Length == 0) return;
        try
        {
            using var connection = Open(path, SqliteOpenMode.ReadOnly);
            var version = ReadSchemaVersion(connection);
            if (version > SchemaVersion) throw UnsupportedSchema(version);
            if (version == 0)
            {
                var objects = ReadSchemaObjects(connection);
                if (objects.Count != 0)
                    throw new WorkspaceDatabaseException("Die vorhandene SQLite-Datei enthält bereits eigene Tabellen oder Objekte, aber keine Studio-Schemamarkierung. Sie wurde nicht geändert.");
                return;
            }

            using var transaction = connection.BeginTransaction(deferred: true);
            if (version == LegacySchemaVersion)
                ValidateLegacySchema(connection, transaction, id, kind);
            else if (version == SchemaVersion)
                ValidateCurrentSchema(connection, transaction, id, kind);
            else if (version == 2)
                ValidateVersionTwoSchema(connection, transaction, id, kind);
            else
                throw UnsupportedSchema(version);
            transaction.Commit();
        }
        catch (WorkspaceDatabaseException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            throw ExplainSqliteError(exception);
        }
    }

    private static void Initialize(string path, WorkspaceId id, DatabaseKind kind)
    {
        try
        {
            using var connection = Open(path, SqliteOpenMode.ReadWriteCreate);
            using var transaction = connection.BeginTransaction(deferred: false);
            var version = ReadSchemaVersion(connection, transaction);
            if (version > SchemaVersion) throw UnsupportedSchema(version);

            if (version == 0)
            {
                var objects = ReadSchemaObjects(connection, transaction);
                if (objects.Count != 0)
                    throw new WorkspaceDatabaseException("Die vorhandene SQLite-Datei enthält bereits eigene Tabellen oder Objekte, aber keine Studio-Schemamarkierung. Sie wurde nicht geändert.");

                Execute(connection, transaction,
                    "CREATE TABLE workspace_identity (id TEXT NOT NULL, kind TEXT NOT NULL);" +
                    (kind == DatabaseKind.Workspace
                ? "CREATE TABLE workspace_values (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); CREATE TABLE source_grants (source_id TEXT PRIMARY KEY NOT NULL, root TEXT NOT NULL, enabled INTEGER NOT NULL CHECK(enabled IN (0,1)));"
                        : "CREATE TABLE index_entries (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61');"));
                Execute(connection, transaction,
                    "INSERT INTO workspace_identity(id, kind) VALUES($id, $kind);",
                    ("$id", id.Value), ("$kind", KindName(kind)));
                Execute(connection, transaction, $"PRAGMA user_version = {SchemaVersion};");
            }
            else if (version == LegacySchemaVersion)
            {
                // Version 1 had no role marker. Infer it only from the complete, known legacy table set.
                ValidateLegacySchema(connection, transaction, id, kind);
                Execute(connection, transaction,
                    "ALTER TABLE workspace_identity ADD COLUMN kind TEXT NOT NULL DEFAULT 'workspace';");
                Execute(connection, transaction,
                    "UPDATE workspace_identity SET kind = $kind;", ("$kind", KindName(kind)));
                Execute(connection, transaction, kind == DatabaseKind.Workspace
                    ? "CREATE TABLE source_grants (source_id TEXT PRIMARY KEY NOT NULL, root TEXT NOT NULL, enabled INTEGER NOT NULL CHECK(enabled IN (0,1)));"
                    : "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61');");
                Execute(connection, transaction, $"PRAGMA user_version = {SchemaVersion};");
            }
            else if (version == SchemaVersion)
            {
                ValidateCurrentSchema(connection, transaction, id, kind);
            }
            else if (version == 2)
            {
                ValidateVersionTwoSchema(connection, transaction, id, kind);
                Execute(connection, transaction, kind == DatabaseKind.Workspace
                    ? "CREATE TABLE source_grants (source_id TEXT PRIMARY KEY NOT NULL, root TEXT NOT NULL, enabled INTEGER NOT NULL CHECK(enabled IN (0,1)));"
                    : "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61');");
                Execute(connection, transaction, $"PRAGMA user_version = {SchemaVersion};");
            }
            else
            {
                throw UnsupportedSchema(version);
            }

            transaction.Commit();
        }
        catch (WorkspaceDatabaseException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            throw ExplainSqliteError(exception);
        }
    }

    private static void ValidateLegacySchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, "workspace_identity", "id");
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        EnsureObjectSet(connection, transaction, "workspace_identity", expectedTable);
        EnsureIdentity(connection, transaction, id, kind, isLegacy: true);
    }

    private static void ValidateCurrentSchema(SqliteConnection connection, WorkspaceId id, DatabaseKind kind) =>
        ValidateCurrentSchema(connection, null, id, kind);

    private static void ValidateCurrentSchema(SqliteConnection connection, SqliteTransaction? transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        var expected = kind == DatabaseKind.Workspace
            ? new[] { "workspace_identity", expectedTable, "source_grants" }
            : new[] { "workspace_identity", expectedTable, "search_fts", "search_fts_config", "search_fts_content", "search_fts_data", "search_fts_docsize", "search_fts_idx" };
        var actual = ReadSchemaObjects(connection, transaction);
        if (actual.Any(item => item.Type != "table" || !expected.Contains(item.Name, StringComparer.Ordinal)) ||
            expected.Any(name => !actual.Any(item => item.Name == name)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
        if (kind == DatabaseKind.Workspace) EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled");
        else
        {
            EnsureColumns(connection, transaction, "search_fts", "source_id", "relative_path", "revision", "content");
        }
    }

    private static void ValidateVersionTwoSchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var table = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        EnsureColumns(connection, transaction, table, "key", "value");
        EnsureObjectSet(connection, transaction, "workspace_identity", table);
    }

    private static void EnsureObjectSet(SqliteConnection connection, SqliteTransaction? transaction,
        params string[] expectedTables)
    {
        var objects = ReadSchemaObjects(connection, transaction);
        if (objects.Count != expectedTables.Length ||
            objects.Any(item => item.Type != "table" || !expectedTables.Contains(item.Name, StringComparer.Ordinal)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
    }

    private static void EnsureColumns(SqliteConnection connection, SqliteTransaction? transaction,
        string table, params string[] expectedColumns)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info('{table}');";
        using var reader = command.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read()) columns.Add(reader.GetString(1));
        if (!columns.SequenceEqual(expectedColumns, StringComparer.Ordinal))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält beschädigte oder unbekannte Studio-Metadaten. Sie wurde nicht geändert.");
    }

    private static void EnsureIdentity(SqliteConnection connection, SqliteTransaction? transaction,
        WorkspaceId expectedId, DatabaseKind expectedKind, bool isLegacy)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = isLegacy
            ? "SELECT id FROM workspace_identity;"
            : "SELECT id, kind FROM workspace_identity;";
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält keine Workspace-Zuordnung und wurde nicht geändert.");
        var actualId = reader.GetString(0);
        var actualKind = isLegacy ? KindName(expectedKind) : reader.GetString(1);
        if (reader.Read())
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält mehr als eine Workspace-Zuordnung und wurde nicht geändert.");
        if (!string.Equals(actualId, expectedId.Value, StringComparison.Ordinal))
            throw new WorkspaceDatabaseException("Die SQLite-Datei gehört zu einer anderen Workspace-ID und wurde nicht geöffnet.");
        if (!string.Equals(actualKind, KindName(expectedKind), StringComparison.Ordinal))
            throw UnexpectedKind(expectedKind, actualKind);
    }

    private static bool ObjectExists(SqliteConnection connection, SqliteTransaction? transaction, string name)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE name = $name LIMIT 1;";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is not null;
    }

    private static List<(string Type, string Name)> ReadSchemaObjects(SqliteConnection connection,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT type, name FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name;";
        using var reader = command.ExecuteReader();
        var objects = new List<(string Type, string Name)>();
        while (reader.Read()) objects.Add((reader.GetString(0), reader.GetString(1)));
        return objects;
    }

    private static int ReadSchemaVersion(SqliteConnection connection, SqliteTransaction? transaction = null) =>
        Convert.ToInt32(Scalar(connection, "PRAGMA user_version;", transaction));

    private static WorkspaceDatabaseException UnsupportedSchema(int version) =>
        new($"Die Datenbank verwendet Schema {version}; unterstützt wird {SchemaVersion}. Die Datenbankdatei wurde von der Anwendung nicht geändert.");

    private static WorkspaceDatabaseException WrongKind(DatabaseKind expectedKind) =>
        new($"Die Datenbankdatei enthält die Rolle '{KindName(expectedKind == DatabaseKind.Workspace ? DatabaseKind.Index : DatabaseKind.Workspace)}', erwartet wird '{KindName(expectedKind)}'. Die Datei wurde nicht geändert.");

    private static WorkspaceDatabaseException UnexpectedKind(DatabaseKind expectedKind, string actualKind) =>
        new($"Die Datenbankdatei enthält die Rolle '{actualKind}', erwartet wird '{KindName(expectedKind)}'. Die Datei wurde nicht geändert.");

    private static string KindName(DatabaseKind kind) => kind == DatabaseKind.Workspace ? "workspace" : "index";

    private static WorkspaceDatabaseException ExplainSqliteError(SqliteException exception) => exception.SqliteErrorCode switch
    {
        11 or 26 => new("Die Datei ist keine lesbare SQLite-Datenbank oder ihre SQLite-Struktur ist beschädigt. Die Anwendung hat keine Studio-Änderungen daran vorgenommen.", exception),
        5 or 6 => new("Die SQLite-Datenbank ist belegt. Der Zugriff wurde nach höchstens zwei Sekunden abgebrochen; Workspace-Daten wurden nicht geschrieben.", exception),
        _ => new("Die SQLite-Datei ist beschädigt oder enthält kein unterstütztes Studio-Schema. Die Anwendung hat keine Studio-Änderungen daran vorgenommen.", exception)
    };

    private static object? Scalar(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql,
        params (string Name, string Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    private static void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length > 256) throw new ArgumentException("Der Schlüssel ist zu lang.", nameof(key));
    }

    private enum DatabaseKind { Workspace, Index }

    /// <summary>Restricted transaction writer for authoritative values.</summary>
    public sealed class WorkspaceWriteSession
    {
        private readonly SqliteConnection _connection;
        private readonly SqliteTransaction _transaction;
        internal WorkspaceWriteSession(SqliteConnection connection, SqliteTransaction transaction) =>
            (_connection, _transaction) = (connection, transaction);

        /// <summary>Upserts one authoritative value inside the current transaction.</summary>
        public void Set(string key, string value)
        {
            ValidateKey(key);
            ArgumentNullException.ThrowIfNull(value);
            using var command = _connection.CreateCommand();
            command.Transaction = _transaction;
            command.CommandText = "INSERT INTO workspace_values(key, value) VALUES($key, $value) " +
                                  "ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$value", value);
            command.ExecuteNonQuery();
        }
    }
}
