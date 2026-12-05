namespace MaiksB.Studio.Persistence;

/// <summary>Explains why an existing database cannot safely be used.</summary>
public sealed class WorkspaceDatabaseException : Exception
{
    /// <summary>Creates a readable database validation error.</summary>
    public WorkspaceDatabaseException(string message) : base(message) { }
}
