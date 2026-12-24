using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceConversationListTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspacePageIsBoundedStableAcrossReopenAndDoesNotMutateOrCrossWorkspace()
    {
        var root = Directory.CreateTempSubdirectory("MaiksB-convlist-");
        try
        {
            var a = WorkspaceId.Create();
            var b = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root.FullName, a);
            var other = await WorkspaceStore.OpenAsync(root.FullName, b);
            for (var i = 52; i >= 1; i--)
            {
                var snapshot = Create(a, i);
                Assert.True(await store.Conversations.SaveConversationAsync(snapshot));
            }
            Assert.True(await other.Conversations.SaveConversationAsync(Create(b, 99)));
            await store.SetAsync("not-conversation", "unrelated");
            var workspaceBytes = await File.ReadAllBytesAsync(store.WorkspaceFilePath);
            var service = new ListWorkspaceConversations();
            var first = await service.ExecuteAsync(a, store, null);
            Assert.Equal(ConversationListStatus.Completed, first.Status);
            Assert.Equal(50, first.Entries.Count);
            Assert.Equal(Id(50), first.NextCursor);
            Assert.Equal(Enumerable.Range(1, 50).Select(Id), first.Entries.Select(e => e.Id));
            Assert.All(first.Entries, x => Assert.Equal(2, x.MessageCount));
            Assert.Equal(Create(a, 1).CreatedAtUtc, first.Entries[0].CreatedAtUtc);
            var reopened = await WorkspaceStore.OpenAsync(root.FullName, a);
            var second = await service.ExecuteAsync(a, reopened, first.NextCursor);
            Assert.Equal(new[] { Id(51), Id(52) }, second.Entries.Select(e => e.Id));
            Assert.Null(second.NextCursor);
            var empty = await service.ExecuteAsync(a, reopened, Id(52));
            Assert.Equal(ConversationListStatus.Completed, empty.Status);
            Assert.Empty(empty.Entries);
            Assert.Equal(ConversationListStatus.WorkspaceMismatch, (await service.ExecuteAsync(b, store, null)).Status);
            Assert.Equal(new[] { Id(99) }, (await service.ExecuteAsync(b, other, null)).Entries.Select(e => e.Id));
            Assert.Equal(workspaceBytes, await File.ReadAllBytesAsync(store.WorkspaceFilePath));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DamagedOrForeignRowFailsTheWholePageWithoutReturningPayload()
    {
        var root = Directory.CreateTempSubdirectory("MaiksB-convlist-");
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root.FullName, workspace);
            Assert.True(await store.Conversations.SaveConversationAsync(Create(workspace, 1)));
            using var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath);
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
            command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + Id(2));
            command.Parameters.AddWithValue("$value", Create(WorkspaceId.Create(), 2).ToStorageJson());
            Assert.Equal(1, command.ExecuteNonQuery());
            var service = new ListWorkspaceConversations();
            var invalid = await service.ExecuteAsync(workspace, store, null);
            Assert.Equal(ConversationListStatus.Invalid, invalid.Status);
            Assert.Empty(invalid.Entries);
            Assert.Null(invalid.NextCursor);
            command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
            command.Parameters["$value"].Value = "{ broken";
            Assert.Equal(1, command.ExecuteNonQuery());
            Assert.Equal(ConversationListStatus.Invalid, (await service.ExecuteAsync(workspace, store, null)).Status);
            Assert.Equal(ConversationListStatus.Invalid, (await service.ExecuteAsync(workspace, store, "not-an-id")).Status);
            Assert.Equal("{ broken", await store.GetAsync("chat.conversation.v1:" + Id(2)));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SqlProjectionBoundsBytesBeforeManagedMaterializationEvenWithEmbeddedNul()
    {
        var root = Directory.CreateTempSubdirectory("MaiksB-convlist-");
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root.FullName, id);
            var valid = Create(id, 1);
            // Store a legitimate JSON object with literal Unicode rather than only ASCII escapes.
            var unicode = valid.ToStorageJson().Replace("synthetic", "日本語🙂", StringComparison.Ordinal);
            const string prefix = "chat.conversation.v1:";
            var maxBytes = WorkspaceConversation.MaximumSerializedJsonLength * 3;
            using var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath);
            using (var insert = connection.CreateCommand())
            {
                insert.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
                insert.Parameters.AddWithValue("$key", prefix + Id(1));
                insert.Parameters.AddWithValue("$value", unicode);
                Assert.Equal(1, insert.ExecuteNonQuery());
                // Construct the corrupt value inside SQLite: the managed text parameter binder
                // may truncate an embedded NUL on insertion, which would not exercise the bug.
                insert.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key, CAST(X'7B7D00' || zeroblob($bytes) AS TEXT));";
                insert.Parameters.Clear();
                insert.Parameters.AddWithValue("$key", prefix + Id(2));
                insert.Parameters.AddWithValue("$bytes", maxBytes);
                Assert.Equal(1, insert.ExecuteNonQuery());
                insert.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
                insert.Parameters.Clear();
                insert.Parameters.AddWithValue("$key", prefix + Id(3) + new string('x', 64));
                insert.Parameters.AddWithValue("$value", unicode);
                Assert.Equal(1, insert.ExecuteNonQuery());
            }
            using (var measure = connection.CreateCommand())
            {
                measure.CommandText = "SELECT length(value), length(CAST(value AS BLOB)) FROM workspace_values WHERE key=$key;";
                measure.Parameters.AddWithValue("$key", prefix + Id(2));
                using var observed = measure.ExecuteReader();
                Assert.True(observed.Read());
                Assert.Equal(2L, observed.GetInt64(0));
                Assert.Equal(maxBytes + 3L, observed.GetInt64(1));
            }
            using (var read = connection.CreateCommand())
            {
                read.CommandText = WorkspaceValuesStore.ConversationListSql(true);
                read.Parameters.AddWithValue("$lower", prefix);
                read.Parameters.AddWithValue("$upper", "chat.conversation.v1;");
                read.Parameters.AddWithValue("$limit", ListWorkspaceConversations.PageSize + 1);
                read.Parameters.AddWithValue("$maxbytes", maxBytes);
                read.Parameters.AddWithValue("$keybytes", prefix.Length + 32);
                using var reader = read.ExecuteReader();
                Assert.True(reader.Read());
                Assert.Equal(unicode, reader.GetString(1));
                Assert.True(reader.Read());
                Assert.Equal(prefix + Id(2), reader.GetString(0));
                Assert.True(reader.IsDBNull(1)); // oversized NUL text never materialized
                Assert.True(reader.Read());
                Assert.True(reader.IsDBNull(0)); // malformed key never materialized
                Assert.False(reader.Read());
                reader.Close();
                // Controlled counterprobe of the original character-length check:
                // the embedded NUL leaves an oversized value present in the projection.
                read.CommandText = WorkspaceValuesStore.ConversationListSql(true)
                    .Replace("length(CAST(value AS BLOB))", "length(value)", StringComparison.Ordinal);
                using var legacy = read.ExecuteReader();
                Assert.True(legacy.Read());
                Assert.True(legacy.Read());
                Assert.False(legacy.IsDBNull(1));
            }
            var invalid = await new ListWorkspaceConversations().ExecuteAsync(id, store, null);
            Assert.Equal(ConversationListStatus.Invalid, invalid.Status);
            Assert.Empty(invalid.Entries);
            var operations = new ConversationOperations();
            Assert.Equal(ConversationOperationStatus.Invalid, (await operations.GetAsync(id, store.Conversations, Id(2))).Status);
            Assert.Equal(ConversationOperationStatus.Invalid, (await operations.ExportJsonAsync(id, store.Conversations, Id(2))).Status);
            Assert.Equal(ConversationOperationStatus.Conflict, await operations.DeleteAsync(id, store.Conversations, Create(id, 2)));
            Assert.Equal(ConversationFileExportStatus.Failed,
                await new ExportWorkspaceConversationFile().ExecuteAsync(id, store.ConversationFileExport,
                    Create(id, 2), Path.Combine(root.FullName, "never.json")));
            Assert.False(File.Exists(Path.Combine(root.FullName, "never.json")));
        }
        finally { root.Delete(true); }
    }

    private static string Id(int n) => n.ToString("x32", System.Globalization.CultureInfo.InvariantCulture);
    private static WorkspaceConversation Create(WorkspaceId workspace, int number)
    {
        Assert.True(WorkspaceConversation.TryCreateStored(Id(number), workspace.Value,
            DateTimeOffset.UnixEpoch.AddMinutes(number).UtcTicks,
            [new(ConversationSpeaker.User, "synthetic"), new(ConversationSpeaker.Assistant, "answer")], out var result));
        return result!;
    }
}
