namespace MaiksB.Studio.Core.Workspaces;

/// <summary>A known storage failure reported by a workspace persistence adapter.</summary>
public class WorkspacePersistenceException : Exception
{
    /// <summary>Creates a storage-failure category without exposing adapter-specific diagnostics.</summary>
    public WorkspacePersistenceException() : base("A workspace persistence operation could not be completed.") { }

    /// <summary>Creates a storage-failure category with the adapter's safe validation message.</summary>
    public WorkspacePersistenceException(string message) : base(message) { }

    /// <summary>Creates a storage-failure category while preserving an internal diagnostic cause.</summary>
    public WorkspacePersistenceException(Exception innerException)
        : base("A workspace persistence operation could not be completed.", innerException) { }

    /// <summary>Creates a storage-failure category while preserving a safe message and diagnostic cause.</summary>
    public WorkspacePersistenceException(string message, Exception innerException) : base(message, innerException) { }
}
