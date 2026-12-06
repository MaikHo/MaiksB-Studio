using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

/// <summary>Builds explicit test-only dependency graphs for isolated view model tests.</summary>
internal static class WorkspaceViewModelFixture
{
    public static WorkspaceViewModel Create(IProgress<string>? scanProgress = null,
        MarkdownSourceScanner? scanner = null)
    {
        var viewModel = new WorkspaceViewModel(scanner ?? new MarkdownSourceScanner(),
            new SearchDocuments(), new WorkspaceStoreFactory(), scanProgress)
        {
            SearchQuery = "synthetic query"
        };
        return viewModel;
    }
}
