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
