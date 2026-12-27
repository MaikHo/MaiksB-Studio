using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

internal static class DerivedBacklinks
{
    internal const string Prefix = "backlinks.v1:";
    private const int MaxEdges = 100_000;
    private const int MaxBytes = 4_000_000;
    private sealed record Entry(string Checksum, int[][] Incoming);

    private static string Checksum(string binding, int[][] incoming) =>
        DocumentRevision.Compute(binding + JsonSerializer.Serialize(incoming));

    // Stable ordinals keep payload size independent of path length. No root or document text is stored.
    private static (MarkdownDocument[] Documents, IndexedOrigin[] Nodes, string Binding)? Capture(
        string workspace, SourceGrant grant, MarkdownScanResult scan, CancellationToken token)
    {
        if (scan.Status != ScanStatus.Complete || scan.ErrorCode != null || scan.SourcePath is null ||
            !SourcePathRules.SamePath(scan.SourcePath, grant.Root) ||
            scan.WorkspaceId != workspace || scan.Grant != grant) return null;
        var paths = new SortedDictionary<string, MarkdownDocument>(StringComparer.Ordinal);
        foreach (var document in scan.Documents)
        {
            token.ThrowIfCancellationRequested();
            if (!SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var path) ||
                !paths.TryAdd(path, document)) return null;
        }
        var nodes = paths.Select(pair => new IndexedOrigin(pair.Key, DocumentRevision.Compute(pair.Value.Content))).ToArray();
        var binding = DocumentRevision.Compute(JsonSerializer.Serialize(new { workspace, grant, nodes }));
        return (paths.Values.ToArray(), nodes, binding);
    }

    internal static string? Build(string workspace, SourceGrant grant, MarkdownScanResult scan,
        IExplicitLinkResolver? resolver, CancellationToken token)
    {
        if (resolver is null || Capture(workspace, grant, scan, token) is not { } snapshot) return null;
        var (documents, nodes, binding) = snapshot;
        var inventory = nodes.Select((node, i) => new MarkdownDocumentCandidate(node.RelativePath,
            Encoding.UTF8.GetByteCount(documents[i].Content))).ToArray();
        var ids = inventory.Select((item, i) => (item.RelativePath, i)).ToDictionary(pair => pair.RelativePath, pair => pair.i);
        var incoming = nodes.Select(_ => new List<int>()).ToArray();
        var count = 0;
        for (var i = 0; i < nodes.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var path in resolver.Resolve(documents[i].Content, nodes[i].RelativePath, inventory, token).Distinct())
            {
                if (path == nodes[i].RelativePath) continue;
                if (++count > MaxEdges || !ids.TryGetValue(path, out var target)) return null;
                incoming[target].Add(i);
            }
        }
        var edges = incoming.Select(list => list.ToArray()).ToArray();
        var json = JsonSerializer.Serialize(new Entry(Checksum(binding, edges), edges));
        return json.Length <= MaxBytes ? json : null;
    }

    internal static void Replace(SqliteConnection connection, SqliteTransaction tx, string sourceId, string? payload)
    {
        WorkspaceDatabaseFiles.Execute(connection, tx, "DELETE FROM index_entries WHERE key=$key;", ("$key", Prefix + sourceId));
        if (payload != null)
            WorkspaceDatabaseFiles.Execute(connection, tx, "INSERT INTO index_entries(key,value) VALUES($key,$value);",
                ("$key", Prefix + sourceId), ("$value", payload));
    }

    internal static string? ReadPayload(IIndexDatabaseOpener database, SourceGrant grant)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM index_entries WHERE key=$key AND length(CAST(value AS BLOB)) <= $max;";
        command.Parameters.AddWithValue("$key", Prefix + grant.SourceId);
        command.Parameters.AddWithValue("$max", MaxBytes);
        return command.ExecuteScalar() as string;
    }

    internal static IReadOnlyList<IndexedOrigin>? Read(Func<string?> readAuthorized, SourceGrant grant,
        MarkdownScanResult scan, OpenedSourceDocumentIdentity target, CancellationToken token)
    {
        if (Capture(target.WorkspaceId, grant, scan, token) is not { } snapshot) return null;
        var nodes = snapshot.Nodes;
        var id = Array.IndexOf(nodes, new IndexedOrigin(target.RelativePath, target.Revision));
        if (id < 0) return null;
        var json = readAuthorized();
        if (json is null) return null;
        var entry = JsonSerializer.Deserialize<Entry>(json);
        if (entry?.Incoming?.Length != nodes.Length || entry.Checksum != Checksum(snapshot.Binding, entry.Incoming) ||
            entry.Incoming[id] is not { } origins) return null;
        var result = new List<IndexedOrigin>();
        var previous = -1;
        foreach (var origin in origins)
        {
            if (origin <= previous || origin >= nodes.Length || origin == id) return null;
            result.Add(nodes[origin]);
            previous = origin;
        }
        return result;
    }
}
