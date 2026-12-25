using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

/// <summary>Builds explicit test-only dependency graphs for isolated view model tests.</summary>
internal static class WorkspaceViewModelFixture
{
    public static (DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search, SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) Create(IProgress<string>? scanProgress = null,
        IMarkdownSourceScanner? scanner = null, ImportMarkdownSource? importMarkdownSource = null,
        IWorkspaceResourcesFactory? resourcesFactory = null, IMarkdownSourceScanner? openHitScanner = null,
        IWorkspaceSessionFactory? sessionFactory = null, IUiDispatcher? uiDispatcher = null,
        IMarkdownSourceBrowser? sourceBrowser = null, IWorkspaceSnapshotRestorer? snapshotRestorer = null)
    {
        var actualScanner = scanner ?? new MarkdownSourceScanner();
        var openWorkspace = new OpenWorkspace(new WorkspaceIdentityResolver(), sessionFactory ?? new WorkspaceStoreFactory(),
            resourcesFactory ?? new WorkspaceResourcesFactory(actualScanner));
        var dispatcher = uiDispatcher ?? new AvaloniaUiDispatcher();
        var presentation = new WorkspacePresentationContext();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        var search = new SearchViewModel(new SearchDocuments(), presentation, operations, dispatcher)
        {
            SearchQuery = "synthetic query"
        };
        DocumentViewModel? explorer = null;
        var sourceManager = new SourceManagerViewModel(importMarkdownSource ?? new ImportMarkdownSource(actualScanner),
            new RevokeSource(), new ChangeSourceAccessMode(), presentation, operations, dispatcher,
            scan => DesktopServices.ApplySourceScan(scan, search, explorer), sourceId => ApplySourceRevocation(sourceId, search, explorer), scanProgress);
        explorer = new DocumentViewModel(search.WhenAnyValue(owner => owner.SelectedHit), search.IsSelected, search.CaptureOpenScope,
            sourceManager.WhenAnyValue(owner => owner.SelectedSource), presentation, operations,
            new OpenSearchHit(openHitScanner ?? actualScanner), dispatcher,
            indexed => sourceManager.ConfirmIndexed(indexed), new OpenMarkdownEditSnapshot(new MarkdownSourceScanner(), new MarkdownSourceScanner()));
        var browseDocuments = new BrowseSourceDocuments(sourceBrowser ?? actualScanner as IMarkdownSourceBrowser ?? new MarkdownSourceScanner());
        var bookmarks = new BookmarkViewModel(new BookmarkOperations(), new OpenBookmark(browseDocuments), presentation,
            operations, dispatcher, (reference, openedDocument) =>
            {
                if (openedDocument is null) explorer?.ClearForBookmarkFailure(reference);
                else explorer?.ApplyBookmarkedDocument(reference, openedDocument);
            });
        explorer.AttachBookmarks(bookmarks);
        var browser = new SourceBrowserViewModel(browseDocuments,
            sourceManager.WhenAnyValue(owner => owner.SelectedSource), presentation, operations, dispatcher,
            explorer.ApplyBrowsedDocument, () => explorer.SelectedDocument?.RelativePath,
            bookmarks.SetCurrentDocument);
        explorer.AttachBrowser(browser);
        var workspace = new WorkspaceViewModel(openWorkspace, new CreateWorkspaceSnapshot(), new RestoreWorkspaceSnapshot(),
            snapshotRestorer ?? new WorkspaceSnapshotRestorer(), presentation, operations, dispatcher,
            opened => DesktopServices.ApplyWorkspaceAdoption(opened, explorer, search, sourceManager, bookmarks));
        return (explorer, browser, search, sourceManager, workspace, bookmarks);
    }

    private static void ApplySourceRevocation(string sourceId, SearchViewModel search, DocumentViewModel? document)
    {
        List<Exception>? failures = null;
        try { search.RemoveSource(sourceId); } catch (Exception error) { (failures ??= []).Add(error); }
        try { document?.OnSourceRevoked(sourceId); } catch (Exception error) { (failures ??= []).Add(error); }
        if (failures is { Count: 1 }) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException(failures);
    }

    public static TestWorkspaceSessionFactory CreateSessionFactory() => new(new WorkspaceStoreFactory());
}

/// <summary>Decorates the real workspace session at its application port for controlled UI workflow tests.</summary>
internal sealed class TestWorkspaceSessionFactory(IWorkspaceSessionFactory inner) : IWorkspaceSessionFactory
{
    public Func<IWorkspaceSession, ISearchIndex>? SearchIndex { get; set; }
    public Func<IWorkspaceSession, ISourceIndexer>? SourceIndexer { get; set; }
    public Func<IWorkspaceSession, BookmarkReference, CancellationToken, Task<BookmarkSaveStatus>>? SaveBookmark { get; set; }
    public Func<IWorkspaceSession, string, CancellationToken, Task<IReadOnlyList<BookmarkReference>>>? ListBookmarks { get; set; }

    public async Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken)
    {
        var opened = await inner.OpenAsync(root, id, cancellationToken).ConfigureAwait(false);
        if (opened is not IWorkspaceIndexWriteRetirement)
            throw new InvalidOperationException("The wrapped workspace session does not support index-write retirement.");
        return new TestWorkspaceSession(opened, this);
    }

    private sealed class TestWorkspaceSession(IWorkspaceSession inner, TestWorkspaceSessionFactory behavior) : IWorkspaceSession, IWorkspaceIndexWriteRetirement
    {
        public string Id => inner.Id;
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) =>
            inner.GrantSourceAsync(workspaceId, sourceId, root, cancellationToken);
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) =>
            inner.GetSourceGrantsAsync(workspaceId, cancellationToken);
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken) => (behavior.SourceIndexer?.Invoke(inner) ?? inner)
            .IndexCompleteSourceAsync(workspaceId, sourceId, scan, cancellationToken);
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId,
            CancellationToken cancellationToken = default) => inner.GetIndexedSourceIdsAsync(workspaceId, cancellationToken);
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) =>
            inner.DisableSourceAsync(sourceId, cancellationToken);
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId,
            CancellationToken cancellationToken = default) => inner.CleanupRevokedSourceAsync(sourceId, cancellationToken);
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) =>
            behavior.SaveBookmark?.Invoke(inner, reference, cancellationToken) ?? inner.SaveBookmarkAsync(reference, cancellationToken);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            behavior.ListBookmarks?.Invoke(inner, workspaceId, cancellationToken) ?? inner.ListBookmarksAsync(workspaceId, cancellationToken);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => inner.RemoveBookmarkAsync(workspaceId, sourceId, relativePath, cancellationToken);
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) =>
            inner.GetEnabledSourceIdsAsync(workspaceId, cancellationToken);
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) =>
            (behavior.SearchIndex?.Invoke(inner) ?? inner).SearchAsync(workspaceId, query, limit, sourceScope, cancellationToken);
        void IWorkspaceIndexWriteRetirement.RetireIndexWrites()
        {
            (inner as IWorkspaceIndexWriteRetirement
                ?? throw new InvalidOperationException("The wrapped workspace session lost index-write retirement."))
                .RetireIndexWrites();
        }
    }
}
