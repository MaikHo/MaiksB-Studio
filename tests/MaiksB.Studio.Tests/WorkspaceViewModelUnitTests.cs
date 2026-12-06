using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceViewModelUnitTests
{
    [Fact]
    [Trait("Suite", "Unit")]
    public void SelectedDocumentIsUINeutralReactiveState()
    {
        var viewModel = WorkspaceViewModelFixture.Create(uiDispatcher: new InlineUiDispatcher());
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        var document = new MarkdownDocument("note.md", "# Preview");

        viewModel.SelectedDocument = document;

        Assert.Same(document, viewModel.SelectedDocument);
        Assert.Contains(nameof(WorkspaceViewModel.SelectedDocument), notifications);
        Assert.DoesNotContain(notifications, name => name?.Contains("Control", StringComparison.Ordinal) == true);
    }

    private sealed class InlineUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }
}
