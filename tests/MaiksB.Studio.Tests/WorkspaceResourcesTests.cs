using System.Globalization;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using InfrastructureWorkspaceResources = MaiksB.Studio.Infrastructure.Sources.WorkspaceResources;

namespace MaiksB.Studio.Tests;

/// <summary>Checks resource lookup and culture fallback for workspace text.</summary>
public sealed class WorkspaceResourcesTests
{
    [Fact]
    [Trait("Suite", "Unit")]
    public void ResourceFactoryRejectsSessionsWithoutIndexRetirementCapability()
    {
        var factory = new WorkspaceResourcesFactory(new MarkdownSourceScanner());

        var error = Assert.Throws<InvalidOperationException>(() =>
            factory.Create(new UnsupportedRetirementSession(), [], CancellationToken.None));

        Assert.Contains("index-write retirement", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task HandoffRetirementAndTerminalDisposeBothCloseTheAdapterGateBeforeReturning()
    {
        var session = new ControlledRetirementSession();
        var resources = (InfrastructureWorkspaceResources)new WorkspaceResourcesFactory(new MarkdownSourceScanner())
            .Create(session, [], CancellationToken.None);

        var first = Task.Run(resources.Retire, cancellationToken: TestContext.Current.CancellationToken);
        await session.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        var second = Task.Run(async () => await resources.DisposeAsync(), cancellationToken: TestContext.Current.CancellationToken);
        try
        {
            await session.SecondEntered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        }
        finally
        {
            session.Release.TrySetResult();
        }
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(session.AdmissionClosed);
        Assert.Equal(2, session.RetireCalls);
        Assert.True(resources.IsDisposed);
    }

    /// <summary>Checks the German and English resource sets used by the shell.</summary>
    [Theory]
    [InlineData(UiLanguage.Deutsch, "Arbeitsbereich", "English", "Noch kein Arbeitsbereich geöffnet")]
    [InlineData(UiLanguage.English, "Workspace", "Deutsch", "No workspace is open yet")]
    [Trait("Suite", "Unit")]
    public void WorkspaceCopyUsesSelectedLanguage(
        UiLanguage language,
        string workspaceLabel,
        string languageButton,
        string emptyTitle)
    {
        var copy = WorkspaceCopy.For(language);

        Assert.Equal("Maik’s B-Studio", copy.AppTitle);
        Assert.Equal(workspaceLabel, copy.WorkspaceLabel);
        Assert.Equal(languageButton, copy.LanguageButton);
        Assert.Equal(emptyTitle, copy.EmptyTitle);
        Assert.Contains(language == UiLanguage.Deutsch ? "Suchindex" : "search index", copy.IndexPending,
            StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(copy.EmptyDescription));
    }

    /// <summary>Checks that unsupported cultures use the neutral German resource set.</summary>
    [Fact]
    [Trait("Suite", "Unit")]
    public void UnsupportedCultureFallsBackToNeutralGerman()
    {
        var title = MaiksB.Studio.Localization.WorkspaceResources.GetString("EmptyTitle", CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Equal("Noch kein Arbeitsbereich geöffnet", title);
    }

    /// <summary>Checks that keys missing from every resource set have a visible deterministic fallback.</summary>
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    [Trait("Suite", "Unit")]
    public void MissingResourceKeyReturnsKeyMarker(string cultureName)
    {
        var value = MaiksB.Studio.Localization.WorkspaceResources.GetString("MissingKey", CultureInfo.GetCultureInfo(cultureName));

        Assert.Equal("[[MissingKey]]", value);
    }

    private class UnsupportedRetirementSession : IWorkspaceSession
    {
        public string Id => "test-workspace";
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit, IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ControlledRetirementSession : UnsupportedRetirementSession, IWorkspaceIndexWriteRetirement
    {
        private int _retireCalls;
        public TaskCompletionSource FirstEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool AdmissionClosed { get; private set; }
        public int RetireCalls => Volatile.Read(ref _retireCalls);

        public void RetireIndexWrites()
        {
            var call = Interlocked.Increment(ref _retireCalls);
            if (call == 1) FirstEntered.TrySetResult();
            if (call == 2) SecondEntered.TrySetResult();
            Release.Task.GetAwaiter().GetResult();
            AdmissionClosed = true;
        }
    }
}
