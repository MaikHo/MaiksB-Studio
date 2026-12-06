using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

/// <summary>Builds explicit test-only dependency graphs for isolated view model tests.</summary>
internal static class WorkspaceViewModelFixture
{
    public static WorkspaceViewModel Create(IProgress<string>? scanProgress = null,
        MarkdownSourceScanner? scanner = null, ImportMarkdownSource? importMarkdownSource = null)
    {
        var actualScanner = scanner ?? new MarkdownSourceScanner();
        var openWorkspace = new OpenWorkspace(new WorkspaceIdentityResolver(), new WorkspaceStoreFactory(),
            new WorkspaceResourcesFactory(actualScanner));
        var viewModel = new WorkspaceViewModel(actualScanner,
            new SearchDocuments(), importMarkdownSource ?? new ImportMarkdownSource(actualScanner),
            openWorkspace, scanProgress)
        {
            SearchQuery = "synthetic query"
        };
        return viewModel;
    }
}
