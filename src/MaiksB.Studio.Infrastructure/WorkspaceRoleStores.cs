using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Opens only the authoritative database bound to one validated workspace session.</summary>
internal interface IWorkspaceDatabaseOpener
{
    SqliteConnection Open();
}

/// <summary>Opens only the derived index database bound to one validated workspace session.</summary>
internal interface IIndexDatabaseOpener
{
    SqliteConnection Open();
}

/// <summary>Restricted test writer that is valid only inside one authoritative file transaction.</summary>
internal sealed class WorkspaceWriteSession(Action<string, string> set)
{
    public void Set(string key, string value) => set(key, value);
}

/// <summary>SQL access restricted to authoritative workspace values.</summary>
internal sealed class WorkspaceValuesStore(IWorkspaceDatabaseOpener database)
{
    internal Task WriteAsync(Action<WorkspaceWriteSession> write, CancellationToken cancellationToken) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(write);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        try
        {
            write(new WorkspaceWriteSession((key, value) => SetInTransaction(connection, transaction, key, value)));
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }, cancellationToken);

    private static void SetInTransaction(SqliteConnection connection, SqliteTransaction transaction, string key, string value)
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "INSERT INTO workspace_values(key, value) VALUES($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key); command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    internal (string Root, bool Existed) BeginGrant(string sourceId, string root, int maxSources,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(sourceId, "N", out _) || string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Ungültige Quellenidentität oder Wurzel.");
        var fullRoot = Path.GetFullPath(root);
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var lookup = connection.CreateCommand(); lookup.Transaction = transaction;
        lookup.CommandText = "SELECT root FROM source_grants WHERE source_id=$id;";
        lookup.Parameters.AddWithValue("$id", sourceId);
        var previousRoot = lookup.ExecuteScalar() as string;
        if (previousRoot is not null)
        {
            if (!MaiksB.Studio.Sources.SourcePathRules.SamePath(previousRoot, fullRoot))
                throw new InvalidOperationException("Eine Quellen-ID ist unveränderlich an ihre ausgewählte Wurzel gebunden.");
            fullRoot = previousRoot;
        }
        using (var count = connection.CreateCommand())
        {
            count.Transaction = transaction;
            count.CommandText = "SELECT COUNT(*) FROM source_grants WHERE enabled=1 AND source_id<>$id;";
            count.Parameters.AddWithValue("$id", sourceId);
            if (Convert.ToInt32(count.ExecuteScalar()) >= maxSources)
                throw new InvalidOperationException("Der Arbeitsbereich hat die maximale Anzahl an aktiven Quellen erreicht.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = previousRoot is not null
            ? "UPDATE source_grants SET enabled=0 WHERE source_id=$id;"
            : "INSERT INTO source_grants(source_id,root,enabled) VALUES($id,$root,1);";
        command.Parameters.AddWithValue("$id", sourceId); command.Parameters.AddWithValue("$root", fullRoot);
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return (fullRoot, previousRoot is not null);
    }

    internal void EnableGrant(string sourceId, string root, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "UPDATE source_grants SET enabled=1 WHERE source_id=$id AND root=$root;";
        command.Parameters.AddWithValue("$id", sourceId); command.Parameters.AddWithValue("$root", root);
        cancellationToken.ThrowIfCancellationRequested();
        command.ExecuteNonQuery();
    }

    internal void DisableGrant(string sourceId)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "UPDATE source_grants SET enabled=0 WHERE source_id=$id;";
        command.Parameters.AddWithValue("$id", sourceId); command.ExecuteNonQuery(); transaction.Commit();
    }

    internal bool IsGrantEnabled(string sourceId)
    {
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM source_grants WHERE source_id=$id AND enabled=1 LIMIT 1;";
        command.Parameters.AddWithValue("$id", sourceId); return command.ExecuteScalar() is not null;
    }

    internal string GetEnabledRoot(string sourceId)
    {
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT root FROM source_grants WHERE source_id=$id AND enabled=1;";
        command.Parameters.AddWithValue("$id", sourceId);
        return command.ExecuteScalar() as string ?? throw new InvalidOperationException("Quelle ist nicht freigegeben.");
    }

    internal IReadOnlyList<string> GetEnabledSourceIds(int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT source_id FROM source_grants WHERE enabled=1 ORDER BY source_id LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader(); var ids = new List<string>();
        while (reader.Read()) { cancellationToken.ThrowIfCancellationRequested(); ids.Add(reader.GetString(0)); }
        return ids;
    }

    internal IReadOnlyList<MaiksB.Studio.Sources.SourceGrant> GetGrants(CancellationToken cancellationToken) =>
        ReadGrants(includeDisabled: true, cancellationToken);

    internal IReadOnlyList<MaiksB.Studio.Sources.SourceGrant> GetEnabledGrants(CancellationToken cancellationToken) =>
        ReadGrants(includeDisabled: false, cancellationToken);

    private IReadOnlyList<MaiksB.Studio.Sources.SourceGrant> ReadGrants(bool includeDisabled,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = includeDisabled
            ? "SELECT source_id,root,enabled FROM source_grants ORDER BY source_id;"
            : "SELECT source_id,root,enabled FROM source_grants WHERE enabled=1 ORDER BY source_id;";
        using var reader = command.ExecuteReader(); var grants = new List<MaiksB.Studio.Sources.SourceGrant>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            grants.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2) == 1));
        }
        return grants;
    }

    internal async Task SetAsync(string key, string value, CancellationToken cancellationToken) => await Task.Run(() =>
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO workspace_values(key, value) VALUES($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken).ConfigureAwait(false);

    internal Task<string?> GetAsync(string key, CancellationToken cancellationToken) => Task.Run(() =>
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }, cancellationToken);
}

/// <summary>SQL access restricted to derived index values; it cannot choose a database path or role.</summary>
internal sealed class DerivedIndexStore(IIndexDatabaseOpener database)
{
    internal IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit> Search(string workspaceId, string expression,
        int limit, IReadOnlyList<string> initiallyEnabled)
    {
        using var index = database.Open(); using var command = index.CreateCommand();
        var sourceParameters = initiallyEnabled.Select((_, i) => "$source" + i).ToArray();
        command.CommandText = $"SELECT f.source_id,f.relative_path,f.revision,snippet(search_fts,3,'[',']','…',12) FROM search_fts f WHERE search_fts MATCH $q AND f.source_id IN ({string.Join(",", sourceParameters)}) ORDER BY rank LIMIT $limit;";
        command.Parameters.AddWithValue("$q", expression); command.Parameters.AddWithValue("$limit", limit);
        for (var i = 0; i < initiallyEnabled.Count; i++) command.Parameters.AddWithValue(sourceParameters[i], initiallyEnabled[i]);
        var hits = new List<MaiksB.Studio.Core.Search.SearchHit>(); using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var snippet = reader.GetString(3); if (snippet.Length > 320) snippet = snippet[..320];
            hits.Add(new(workspaceId, reader.GetString(0), reader.GetString(1), reader.GetString(2), snippet));
        }
        return hits;
    }

    internal void DeleteSearchRows(string sourceId)
    {
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM search_fts WHERE source_id=$id;";
        command.Parameters.AddWithValue("$id", sourceId); command.ExecuteNonQuery();
    }

    internal IReadOnlyCollection<string> GetIndexedSourceIds(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT source_id FROM search_fts ORDER BY source_id;";
        using var reader = command.ExecuteReader(); var ids = new List<string>();
        while (reader.Read()) { cancellationToken.ThrowIfCancellationRequested(); ids.Add(reader.GetString(0)); }
        return ids;
    }

    internal void IndexCompleteSource(string sourceId, MaiksB.Studio.Sources.MarkdownScanResult scan,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open(); using var transaction = connection.BeginTransaction(deferred: false);
        WorkspaceDatabaseFiles.Execute(connection, transaction, "DELETE FROM search_fts WHERE source_id=$id;", ("$id", sourceId));
        foreach (var document in scan.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.RelativePath.Length > 1024) throw new InvalidOperationException("Relativer Dokumentpfad überschreitet das Indexlimit.");
            var revision = MaiksB.Studio.Core.Search.DocumentRevision.Compute(document.Content);
            WorkspaceDatabaseFiles.Execute(connection, transaction,
                "INSERT INTO search_fts(source_id,relative_path,revision,content) VALUES($id,$path,$rev,$content);",
                ("$id", sourceId), ("$path", document.RelativePath), ("$rev", revision), ("$content", document.Content));
        }
        cancellationToken.ThrowIfCancellationRequested(); transaction.Commit();
    }

    internal Task SetEntryAsync(string key, string value, CancellationToken cancellationToken) => Task.Run(() =>
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO index_entries(key, value) VALUES($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);

    internal Task<string?> GetEntryAsync(string key, CancellationToken cancellationToken) => Task.Run(() =>
    {
        WorkspaceDatabaseFiles.ValidateKey(key);
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM index_entries WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }, cancellationToken);

    internal Task RebuildAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM index_entries; DELETE FROM search_fts;";
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);
}
