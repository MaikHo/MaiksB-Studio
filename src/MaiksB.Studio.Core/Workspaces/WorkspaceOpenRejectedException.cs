namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Safe expected rejection of a selected workspace identity or its bound stores.</summary>
public sealed class WorkspaceOpenRejectedException : Exception
{
    /// <summary>Creates the safe expected failure category without exposing paths or adapter details.</summary>
    public WorkspaceOpenRejectedException() : base("The selected workspace could not be safely opened.") { }
}
