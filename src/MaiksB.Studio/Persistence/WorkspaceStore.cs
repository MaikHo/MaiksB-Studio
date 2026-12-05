using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Small local store with separate authoritative workspace and rebuildable index files.</summary>
public sealed class WorkspaceStore
{
    private const int SchemaVersion = 1;
    private static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(2);
    private readonly string _workspacePath;
    private readonly string _indexPath;
    private readonly WorkspaceId _workspaceId;

    private WorkspaceStore(string workspacePath, string indexPath, WorkspaceId workspaceId)
    {
        _workspacePath = workspacePath;
        _indexPath = indexPath;
        _workspaceId = workspaceId;
    }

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
        Initialize(workspacePath, workspaceId, isIndex: false);
        Initialize(indexPath, workspaceId, isIndex: true);
        return new WorkspaceStore(workspacePath, indexPath, workspaceId);
    }, cancellationToken);

    /// <summary>Writes one authoritative key/value in a short transaction.</summary>
    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);
        using var connection = OpenVerified(_workspacePath);
        using var transaction = connection.BeginTransaction();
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
        using var connection = OpenVerified(_workspacePath);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }, cancellationToken);

    /// <summary>Executes caller writes atomically in the authoritative file; exceptions roll back.</summary>
    public Task WriteAsync(Action<WorkspaceWriteSession> write, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(write);
        using var connection = OpenVerified(_workspacePath);
        using var transaction = connection.BeginTransaction();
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
        using var connection = OpenVerified(_indexPath);
        using var transaction = connection.BeginTransaction();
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
        using var connection = OpenVerified(_indexPath);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM index_entries WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }, cancellationToken);

    /// <summary>Clears only derived entries atomically; workspace data remains untouched.</summary>
    public Task RebuildIndexAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenVerified(_indexPath);
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM index_entries;";
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }, cancellationToken);

    /// <summary>Runs database I/O off the caller/UI thread through Task.Run APIs.</summary>
    public string WorkspaceFilePath => _workspacePath;

    private static SqliteConnection Open(string path) => Open(path, SqliteOpenMode.ReadWriteCreate);

    private static SqliteConnection OpenExisting(string path) => Open(path, SqliteOpenMode.ReadWrite);

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = (int)BusyTimeout.TotalSeconds
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA busy_timeout = {(int)BusyTimeout.TotalMilliseconds}; PRAGMA foreign_keys = ON;";
        command.ExecuteNonQuery();
        return connection;
    }

    private SqliteConnection OpenVerified(string path)
    {
        var connection = OpenExisting(path);
        try
        {
            var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"));
            var storedId = Scalar(connection, "SELECT id FROM workspace_identity LIMIT 1;") as string;
            if (version != SchemaVersion || !string.Equals(storedId, _workspaceId.Value, StringComparison.Ordinal))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank stimmt nicht mit der geöffneten Workspace-ID oder dem unterstützten Schema überein.");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Initialize(string path, WorkspaceId id, bool isIndex)
    {
        var existed = File.Exists(path);
        using var connection = Open(path);
        var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"));
        if (existed && version > SchemaVersion)
            throw new WorkspaceDatabaseException($"Die Datenbank verwendet Schema {version}; unterstützt wird {SchemaVersion}. Sie wurde nicht geändert.");
        if (existed && version != 0 && version != SchemaVersion)
            throw new WorkspaceDatabaseException($"Die Datenbank verwendet das nicht unterstützte Schema {version}; erwartet wird {SchemaVersion}.");

        using var transaction = connection.BeginTransaction();
        version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;", transaction));
        if (version > SchemaVersion)
            throw new WorkspaceDatabaseException($"Die Datenbank verwendet Schema {version}; unterstützt wird {SchemaVersion}. Sie wurde nicht geändert.");
        if (version == 0)
        {
            Execute(connection, transaction, "CREATE TABLE IF NOT EXISTS workspace_identity (id TEXT NOT NULL);" +
                (isIndex ? "CREATE TABLE IF NOT EXISTS index_entries (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL);" :
                          "CREATE TABLE IF NOT EXISTS workspace_values (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL);"));
            Execute(connection, transaction, "INSERT INTO workspace_identity(id) SELECT $id WHERE NOT EXISTS " +
                "(SELECT 1 FROM workspace_identity);", ("$id", id.Value));
            Execute(connection, transaction, $"PRAGMA user_version = {SchemaVersion};");
        }
        var storedId = Scalar(connection, "SELECT id FROM workspace_identity LIMIT 1;", transaction) as string;
        if (!string.Equals(storedId, id.Value, StringComparison.Ordinal))
            throw new WorkspaceDatabaseException("Die Datenbank gehört zu einer anderen Workspace-ID und wurde nicht geöffnet.");
        transaction.Commit();
    }

    private static object? Scalar(SqliteConnection connection, string sql, SqliteTransaction? transaction = null,
        string? parameterName = null, string? parameterValue = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        if (parameterName is not null) command.Parameters.AddWithValue(parameterName, parameterValue!);
        return command.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql,
        (string Name, string Value)? parameter = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        if (parameter is { } item) command.Parameters.AddWithValue(item.Name, item.Value);
        command.ExecuteNonQuery();
    }

    private static void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length > 256) throw new ArgumentException("Der Schlüssel ist zu lang.", nameof(key));
    }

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
