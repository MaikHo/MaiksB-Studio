using Microsoft.Data.Sqlite;
using MaiksB.Studio.Core.Search;

namespace MaiksB.Studio.Persistence;

/// <summary>Request-local ranking corpus. No persistent index, grant change, or source-file access.</summary>
internal sealed class ScopedMetadataFts(IIndexDatabaseOpener database)
{
    internal const int MaximumRows = 4096;
    internal const long MaximumUtf8Bytes = 8 * 1024 * 1024;

    internal IReadOnlyList<SearchHit> Search(string workspaceId, string expression, int limit,
        IReadOnlyList<string> enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (enabled.Count == 0) return Array.Empty<SearchHit>();
        using var source = database.Open();
        using var memory = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = ":memory:", Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
        memory.Open();
        using (var setup = memory.CreateCommand())
        {
            setup.CommandText = "PRAGMA temp_store=MEMORY; CREATE VIRTUAL TABLE scoped USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61');";
            setup.ExecuteNonQuery();
        }
        using var read = source.CreateCommand();
        var names = enabled.Select((_, i) => "$source" + i).ToArray();
        // Evaluate the byte count without materializing oversized text in the managed process.
        // A single SQLite statement supplies a read snapshot of the allowed rows.
        read.CommandText = $"SELECT source_id, relative_path, revision, content, length(CAST(source_id AS BLOB))+length(CAST(relative_path AS BLOB))+length(CAST(revision AS BLOB))+length(CAST(content AS BLOB)) FROM search_fts WHERE source_id IN ({string.Join(",", names)}) LIMIT $maximum;";
        read.Parameters.AddWithValue("$maximum", MaximumRows + 1);
        for (var i = 0; i < enabled.Count; i++) read.Parameters.AddWithValue(names[i], enabled[i]);
        using var tx = memory.BeginTransaction();
        using var insert = memory.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO scoped(source_id,relative_path,revision,content) VALUES ($source,$path,$revision,$content);";
        var values = new[] { "$source", "$path", "$revision", "$content" }.Select(name => insert.Parameters.Add(name, SqliteType.Text)).ToArray();
        long used = 0;
        var rows = 0;
        using (var reader = read.ExecuteReader())
        {
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                // No partial scope: even a nonmatching allowed row contributes to BM25.
                if (++rows > MaximumRows || reader.IsDBNull(4)) throw new SearchScopeUnavailableException();
                var bytes = reader.GetInt64(4);
                if (bytes < 0 || bytes > MaximumUtf8Bytes - used) throw new SearchScopeUnavailableException();
                used += bytes;
                for (var i = 0; i < values.Length; i++) values[i].Value = reader.GetString(i);
                insert.ExecuteNonQuery();
            }
        }
        token.ThrowIfCancellationRequested();
        tx.Commit();
        using var query = memory.CreateCommand();
        query.CommandText = "SELECT source_id,relative_path,revision FROM scoped WHERE scoped MATCH $q ORDER BY rank,source_id COLLATE BINARY,relative_path COLLATE BINARY,revision COLLATE BINARY LIMIT $limit;";
        query.Parameters.AddWithValue("$q",expression);
        query.Parameters.AddWithValue("$limit", limit);
        using var hits = query.ExecuteReader();
        var result = new List<SearchHit>();
        while (hits.Read())
        {
            token.ThrowIfCancellationRequested();
            result.Add(new(workspaceId, hits.GetString(0), hits.GetString(1), hits.GetString(2), string.Empty));
        }
        token.ThrowIfCancellationRequested();
        return result;
    }
}
