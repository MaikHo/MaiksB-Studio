using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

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
            var snippet = reader.GetString(3);
            const int maximumSnippetLength = 320;
            if (snippet.Length > maximumSnippetLength)
            {
                // The limit counts UTF-16 code units; never split a supplementary Unicode scalar.
                var length = char.IsHighSurrogate(snippet[maximumSnippetLength - 1]) &&
                    char.IsLowSurrogate(snippet[maximumSnippetLength])
                    ? maximumSnippetLength - 1 : maximumSnippetLength;
                snippet = snippet[..length];
            }
            hits.Add(new(workspaceId, reader.GetString(0), reader.GetString(1), reader.GetString(2), snippet));
        }
        return hits;
    }

    internal void DeleteSearchRows(string sourceId)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        WorkspaceDatabaseFiles.Execute(connection, transaction, "DELETE FROM search_fts WHERE source_id=$id;", ("$id", sourceId));
        DerivedBacklinks.Replace(connection, transaction, sourceId, null);
        DerivedEmbeddingCacheStore.DeleteForSource(connection, transaction, sourceId);
        transaction.Commit();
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

    internal void IndexCompleteSource(string sourceId, MaiksB.Studio.Core.Sources.MarkdownScanResult scan,
        string? backlinks, CancellationToken cancellationToken, Action admitTransaction)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        admitTransaction();
        using var transaction = connection.BeginTransaction(deferred: false);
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
        DerivedBacklinks.Replace(connection, transaction, sourceId, backlinks);
        // A complete, authorized index publication invalidates affected vector entries only.
        // On an unavailable binding, fail closed by clearing the whole source cache.
        if (scan.Grant is { } grant && scan.WorkspaceId is { } workspaceId)
            DerivedEmbeddingCacheStore.PruneAfterReconciliation(connection, transaction, workspaceId, grant, cancellationToken);
        else
            DerivedEmbeddingCacheStore.DeleteForSource(connection, transaction, sourceId);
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

    internal Task RebuildAsync(CancellationToken cancellationToken, Action admitTransaction) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = database.Open();
        admitTransaction();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM index_entries; DELETE FROM search_fts;";
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);
}
