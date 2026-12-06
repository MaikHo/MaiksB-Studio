using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Persistence;

/// <summary>Explains why an existing database cannot safely be used.</summary>
public sealed class WorkspaceDatabaseException : WorkspacePersistenceException
{
    /// <summary>Creates a readable database validation error.</summary>
    public WorkspaceDatabaseException(string message) : base(message) { }

    /// <summary>Creates a readable database validation error while preserving its diagnostic cause.</summary>
    public WorkspaceDatabaseException(string message, Exception innerException) : base(message, innerException) { }
}
