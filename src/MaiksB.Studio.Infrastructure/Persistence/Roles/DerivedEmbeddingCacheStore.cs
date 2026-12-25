using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Sources;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Versioned, bounded entries in the existing rebuildable index role, never the authoritative database.</summary>
internal sealed class DerivedEmbeddingCacheStore(IIndexDatabaseOpener database)
{
    internal const string Prefix = "embedding.v1:";
    internal const int MaximumEntries = 128;
    internal const int MaximumPayloadBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };
    private static string StorageKey(EmbeddingCacheKey key) => Prefix + key.SourceId + ":" +
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(key, JsonOptions))).ToLowerInvariant();

    internal EmbeddingCacheEntry? Read(EmbeddingCacheKey key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var tx = connection.BeginTransaction(deferred: true);
        if (!HasExactIndexRow(connection, tx, key)) return null;
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT CASE WHEN typeof(value)='text' AND length(CAST(value AS BLOB)) <= $max THEN value ELSE NULL END FROM index_entries WHERE key=$key;";
        cmd.Parameters.AddWithValue("$max", MaximumPayloadBytes);
        cmd.Parameters.AddWithValue("$key", StorageKey(key));
        if (cmd.ExecuteScalar() is not string json) return null;
        token.ThrowIfCancellationRequested();
        try
        {
            var value = JsonSerializer.Deserialize<EmbeddingCacheEntry>(json, JsonOptions);
            return value?.Key == key && EmbeddingCacheEntry.TrySnapshot(key, value.Segments, out var snapshot) ? snapshot : null;
        }
        catch (JsonException) { return null; }
    }

    internal IReadOnlyList<EmbeddingCacheEntry>? List(string workspaceId, SourceGrant grant,
        string modelId, string modelRevision, int dimensions, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        using var tx = connection.BeginTransaction(deferred: true);
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT key, CASE WHEN typeof(value)='text' AND length(CAST(value AS BLOB)) <= $max THEN value ELSE NULL END
            FROM index_entries WHERE substr(key,1,length($prefix))=$prefix ORDER BY key LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$prefix", Prefix + grant.SourceId + ":");
        cmd.Parameters.AddWithValue("$max", MaximumPayloadBytes);
        cmd.Parameters.AddWithValue("$limit", MaximumEntries + 1);
        var matches = new List<EmbeddingCacheEntry>();
        using (var rows = cmd.ExecuteReader())
        {
            var count = 0;
            while (rows.Read())
            {
                token.ThrowIfCancellationRequested();
                if (++count > MaximumEntries || rows.IsDBNull(1)) return null;
                try
                {
                    var value = JsonSerializer.Deserialize<EmbeddingCacheEntry>(rows.GetString(1), JsonOptions);
                    if (value is null || value.Key is null || value.Key.WorkspaceId != workspaceId ||
                        value.Key.SourceId != grant.SourceId || !value.Key.IsValid() ||
                        StorageKey(value.Key) != rows.GetString(0)) return null;
                    if (!value.Key.Matches(grant) || value.Key.ModelId != modelId ||
                        value.Key.ModelRevision != modelRevision || value.Key.Dimensions != dimensions) continue;
                    if (!EmbeddingCacheEntry.TrySnapshot(value.Key, value.Segments, out var validated)) return null;
                    matches.Add(validated!);
                }
                catch (JsonException) { return null; }
            }
        }
        // FTS is a derived inventory check, not source access. A stale record is not a present cache candidate.
        if (matches.Any(value => !HasExactIndexRow(connection, tx, value.Key))) return null;
        token.ThrowIfCancellationRequested();
        return Array.AsReadOnly(matches.ToArray());
    }

    internal bool Save(EmbeddingCacheEntry value, CancellationToken token, Action admit)
    {
        if (!EmbeddingCacheEntry.TrySnapshot(value.Key, value.Segments, out var entry)) return false;
        var json = JsonSerializer.Serialize(entry, JsonOptions);
        if (Encoding.UTF8.GetByteCount(json) > MaximumPayloadBytes) return false;
        token.ThrowIfCancellationRequested();
        using var connection = database.Open();
        admit();
        using var tx = connection.BeginTransaction(deferred: false);
        if (!HasExactIndexRow(connection, tx, value.Key)) return false;
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        // Allow replacing the exact entry at capacity, never an unbounded cache. Every entry is rebuildable.
        cmd.CommandText = """
            INSERT INTO index_entries(key,value)
            SELECT $key,$value WHERE EXISTS(SELECT 1 FROM index_entries WHERE key=$key)
              OR (SELECT COUNT(*) FROM index_entries WHERE substr(key,1,length($prefix))=$prefix) < $max
            ON CONFLICT(key) DO UPDATE SET value=excluded.value;
            """;
        cmd.Parameters.AddWithValue("$key", StorageKey(value.Key));
        cmd.Parameters.AddWithValue("$value", json);
        cmd.Parameters.AddWithValue("$prefix", Prefix);
        cmd.Parameters.AddWithValue("$max", MaximumEntries);
        var wrote = cmd.ExecuteNonQuery() == 1;
        token.ThrowIfCancellationRequested();
        tx.Commit();
        return wrote;
    }

    internal static void DeleteForSource(SqliteConnection connection, SqliteTransaction tx, string sourceId) =>
        WorkspaceDatabaseFiles.Execute(connection, tx,
            "DELETE FROM index_entries WHERE substr(key,1,length($prefix))=$prefix;",
            ("$prefix", Prefix + sourceId + ":"));

    private static bool HasExactIndexRow(SqliteConnection connection, SqliteTransaction tx, EmbeddingCacheKey key)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT revision FROM search_fts WHERE source_id=$id AND relative_path=$path LIMIT 2;";
        cmd.Parameters.AddWithValue("$id", key.SourceId);
        cmd.Parameters.AddWithValue("$path", key.RelativePath);
        using var r = cmd.ExecuteReader();
        return r.Read() && r.GetString(0) == key.Revision && !r.Read();
    }
}
