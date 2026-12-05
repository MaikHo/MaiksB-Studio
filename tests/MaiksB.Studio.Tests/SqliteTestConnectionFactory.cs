using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

/// <summary>Creates unpooled fixture connections so disposal releases file handles on every OS.</summary>
internal static class SqliteTestConnectionFactory
{
    /// <summary>Opens one fixture database connection with explicit mode and disabled pooling.</summary>
    public static SqliteConnection Open(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false
        }.ToString());

        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
