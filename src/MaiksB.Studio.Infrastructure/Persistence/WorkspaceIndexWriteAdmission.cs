namespace MaiksB.Studio.Persistence;

/// <summary>Infrastructure-only gate shared by a workspace owner and its SQLite index transaction adapter.</summary>
internal sealed class WorkspaceIndexWriteAdmission
{
    private readonly object _gate = new();
    private bool _retired;

    /// <summary>Closes future transaction admission without waiting for transactions already admitted.</summary>
    internal void Retire()
    {
        lock (_gate) _retired = true;
    }

    /// <summary>Admits one transaction immediately before SQLite transaction creation.</summary>
    internal void AdmitTransaction()
    {
        lock (_gate)
        {
            if (_retired) throw new MaiksB.Studio.Core.Workspaces.WorkspaceOwnerRetiredException();
        }
    }
}

/// <summary>Internal hook that lets the resources owner retire the session's index-write boundary.</summary>
internal interface IWorkspaceIndexWriteRetirement
{
    void RetireIndexWrites();
}
