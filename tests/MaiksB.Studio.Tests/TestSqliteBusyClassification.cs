using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

/// <summary>Classifies only the two SQLITE_BUSY exception shapes verified by the persistence contract.</summary>
internal static class TestSqliteBusyClassification
{
    /// <summary>Returns true for direct SQLITE_BUSY and OpenVerified's direct wrapped SQLITE_BUSY only.</summary>
    public static bool IsConfirmedBusy(Exception error)
    {
        var sqliteError = error switch
        {
            SqliteException direct => direct,
            WorkspaceDatabaseException { InnerException: SqliteException inner } => inner,
            _ => null
        };

        return sqliteError is { SqliteErrorCode: 5, SqliteExtendedErrorCode: 5 };
    }
}

public sealed class TestSqliteBusyClassificationTests
{
    [Fact]
    public void DoesNotClassifyOtherSqliteOrWorkspaceValidationFailuresAsBusy()
    {
        Assert.False(TestSqliteBusyClassification.IsConfirmedBusy(new WorkspaceDatabaseException("Schema validation failed.")));

        using var connection = SqliteTestConnectionFactory.Open(":memory:");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT FROM;";
        var sqliteError = Assert.Throws<SqliteException>(() => command.ExecuteScalar());
        Assert.Equal(1, sqliteError.SqliteErrorCode);
        Assert.False(TestSqliteBusyClassification.IsConfirmedBusy(sqliteError));
        Assert.False(TestSqliteBusyClassification.IsConfirmedBusy(
            new WorkspaceDatabaseException("The database could not be verified.", sqliteError)));
    }
}
