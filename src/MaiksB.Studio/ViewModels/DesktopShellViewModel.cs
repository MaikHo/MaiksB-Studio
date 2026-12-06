namespace MaiksB.Studio.ViewModels;

/// <summary>Composition root exposed to the window; feature state remains owned by its specialized module.</summary>
public sealed class DesktopShellViewModel(WorkspaceViewModel workspace, SearchViewModel search,
    SourceManagerViewModel sources, DocumentViewModel document)
{
    /// <summary>Workspace module composed into the shell.</summary>
    public WorkspaceViewModel Workspace { get; } = workspace ?? throw new ArgumentNullException(nameof(workspace));
    /// <summary>Search module composed into the shell.</summary>
    public SearchViewModel Search { get; } = search ?? throw new ArgumentNullException(nameof(search));
    /// <summary>Source manager module composed into the shell.</summary>
    public SourceManagerViewModel Sources { get; } = sources ?? throw new ArgumentNullException(nameof(sources));
    /// <summary>Document module composed into the shell.</summary>
    public DocumentViewModel Document { get; } = document ?? throw new ArgumentNullException(nameof(document));

    /// <summary>The same window lifecycle instance shared by all feature modules.</summary>
    public WorkspaceOperationLifecycle Operations => Workspace.Operations;

    /// <summary>The existing workspace owner used at the window activation boundary.</summary>
    internal WorkspacePresentationContext Presentation => Workspace.Presentation;
}
