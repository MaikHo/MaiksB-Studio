using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Views;
using System.Runtime.ExceptionServices;
using ReactiveUI;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Infrastructure.Models;

namespace MaiksB.Studio;

/// <summary>Composes the desktop service graph and its application-level ownership.</summary>
public static class DesktopServices
{
    /// <summary>Creates the disposable root provider for one application lifetime.</summary>
    /// <returns>A validated provider owning shared services for one desktop application lifetime.</returns>
    public static ServiceProvider CreateProvider() => CreateProvider(null);

    internal static ServiceProvider CreateProvider(ITextModelProvider? testProvider, ILocalEmbeddingProvider? testEmbedding = null,
        IMarkdownSourceScanner? testOpenScanner = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IExplicitLinkResolver, ExplicitLinkResolver>();
        services.AddSingleton<MarkdownSourceScanner>();
        services.AddSingleton<IMarkdownSourceScanner>(provider => provider.GetRequiredService<MarkdownSourceScanner>());
        services.AddSingleton<IMarkdownSourceBrowser>(provider => provider.GetRequiredService<MarkdownSourceScanner>());
        services.AddSingleton<ImportMarkdownSource>();
        services.AddSingleton<BrowseSourceDocuments>();
        services.AddSingleton<IMarkdownEditSnapshotReader, MarkdownSourceScanner>();
        services.AddSingleton<OpenMarkdownEditSnapshot>();
        services.AddSingleton<BookmarkOperations>();
        services.AddSingleton<OpenBookmark>(provider => new OpenBookmark(provider.GetRequiredService<BrowseSourceDocuments>()));
        services.AddSingleton<ReconcileSource>();
        services.AddSingleton<SearchDocuments>();
        services.AddSingleton(provider => new OpenSearchHit(testOpenScanner ?? provider.GetRequiredService<IMarkdownSourceScanner>()));
        services.AddSingleton<ILocalEmbeddingProvider>(_ => testEmbedding ?? new OllamaEmbeddingAdapter(
            new LocalModelProviderProfile(new Uri("http://127.0.0.1:11434/"), TimeSpan.FromSeconds(30))));
        services.AddSingleton<EmbedSelectedSearchHitWithCache>();
        services.AddSingleton<LocalEmbeddingProbe>();
        services.AddSingleton<RankCachedSemanticDocuments>();
        services.AddSingleton<SearchCachedHybridDocuments>();
        services.AddSingleton<SearchWithLocalQueryEmbedding>();
        services.AddSingleton<BuildSelectedRetrievalContext>();
        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.AddSingleton<IWorkspaceIdentityResolver, WorkspaceIdentityResolver>();
        services.AddSingleton<IWorkspaceSessionFactory, WorkspaceStoreFactory>();
        services.AddSingleton<IWorkspaceResourcesFactory, WorkspaceResourcesFactory>();
        services.AddSingleton<OpenWorkspace>();
        services.AddSingleton<CreateWorkspaceSnapshot>();
        services.AddSingleton<RestoreWorkspaceSnapshot>();
        services.AddSingleton<IWorkspaceSnapshotRestorer, WorkspaceSnapshotRestorer>();
        services.AddSingleton<RevokeSource>();
        services.AddSingleton<ChangeSourceAccessMode>();
        // These lazy singleton adapters have no startup request path. The local-provider
        // presentation module resolves them only when explicitly requested by a host view.
        services.AddSingleton<ITextModelProvider>(_ => new OllamaTextModelProvider(
            new LocalModelProviderProfile(new Uri("http://127.0.0.1:11434/"), TimeSpan.FromSeconds(30))));
        services.AddSingleton<ITextModelProvider>(_ => new LmStudioTextModelProvider(
            new LocalModelProviderProfile(new Uri("http://127.0.0.1:1234/"), TimeSpan.FromSeconds(30))));
        services.AddSingleton(provider => new TextModelProviderCatalog(
            testProvider is null ? provider.GetServices<ITextModelProvider>() : [testProvider]));
        services.AddSingleton<StreamTextModelRequest>();
        services.AddTransient<LocalModelProviderViewModel>();
        services.AddTransient<MainWindow>(provider =>
        {
            var dispatcher = provider.GetRequiredService<IUiDispatcher>();
            var presentation = new WorkspacePresentationContext();
            var operations = new WorkspaceOperationLifecycle(dispatcher);
            var search = new SearchViewModel(provider.GetRequiredService<SearchDocuments>(), presentation, operations, dispatcher,
                provider.GetRequiredService<EmbedSelectedSearchHitWithCache>(), provider.GetRequiredService<SearchWithLocalQueryEmbedding>());
            DocumentViewModel? document = null;
            var sourceManager = new SourceManagerViewModel(provider.GetRequiredService<ImportMarkdownSource>(),
                provider.GetRequiredService<RevokeSource>(), provider.GetRequiredService<ChangeSourceAccessMode>(), presentation, operations, dispatcher,
                scan => ApplySourceScan(scan, search, document), sourceId => ApplySourceRevocation(sourceId, search, document));
            document = new DocumentViewModel(search.WhenAnyValue(owner => owner.SelectedHit), search.IsSelected, search.CaptureOpenScope,
                sourceManager.WhenAnyValue(owner => owner.SelectedSource), presentation, operations,
                provider.GetRequiredService<OpenSearchHit>(), dispatcher,
                indexed => sourceManager?.ConfirmIndexed(indexed), provider.GetRequiredService<OpenMarkdownEditSnapshot>());
            search.BindHybridOpen((hit, token, current) => document.OpenReferencedSearchHitAsync(hit, token, current));
            var bookmarks = new BookmarkViewModel(provider.GetRequiredService<BookmarkOperations>(),
                provider.GetRequiredService<OpenBookmark>(), presentation, operations, dispatcher,
                (reference, openedDocument) =>
                {
                    if (openedDocument is null) document?.ClearForBookmarkFailure(reference);
                    else document?.ApplyBookmarkedDocument(reference, openedDocument);
                });
            document.AttachBookmarks(bookmarks);
            document.AttachBrowser(new SourceBrowserViewModel(provider.GetRequiredService<BrowseSourceDocuments>(),
                sourceManager.WhenAnyValue(owner => owner.SelectedSource), presentation, operations, dispatcher,
                document.ApplyBrowsedDocument, () => document.SelectedDocument?.RelativePath,
                bookmarks.SetCurrentDocument));
            var notes = new NotesViewModel(new NoteOperations(), presentation, operations, dispatcher, bookmarks);
            var chat = new LocalChatPanelViewModel(provider.GetRequiredService<StreamTextModelRequest>(),
                provider.GetRequiredService<TextModelProviderCatalog>(), dispatcher, manualModelEntry: true);
            chat.WindowOperations = operations;
            chat.BindSelectedHitHost(new SelectedHitChatHost(search, presentation, operations,
                provider.GetRequiredService<BuildSelectedRetrievalContext>(), dispatcher, document));
            Action? resetResearch = null;
            var workspace = new WorkspaceViewModel(provider.GetRequiredService<OpenWorkspace>(),
                provider.GetRequiredService<CreateWorkspaceSnapshot>(),
                provider.GetRequiredService<RestoreWorkspaceSnapshot>(),
                provider.GetRequiredService<IWorkspaceSnapshotRestorer>(), presentation, operations, dispatcher,
                opened => ApplyWorkspaceAdoption(opened, document, search,
                    sourceManager, bookmarks, notes, chat, presentation.CaptureOwner().Session, resetResearch));
            var window = new MainWindow(workspace, search, document, sourceManager,
                provider.GetRequiredService<LocalModelProviderViewModel>(), notes, chat);
            resetResearch = window.ViewModel!.ApplyResearchWorkspace;
            workspace.SetWorkspaceSwitchGuard(() => window.ViewModel.CanLeaveTransientPanels && notes.CanSwitchWorkspace());
            return window;
        });
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }

    /// <summary>Resets each workspace-scoped presentation even if one module's synchronous observer throws.</summary>
    internal static void ApplyWorkspaceAdoption(WorkspaceOpenPresentation opened,
        DocumentViewModel document, SearchViewModel search, SourceManagerViewModel sourceManager,
        BookmarkViewModel? bookmarks = null, NotesViewModel? notes = null, LocalChatPanelViewModel? chat = null,
        IWorkspaceSession? session = null, Action? resetResearch = null)
    {
        List<Exception>? failures = null;
        try
        {
            if (chat is not null)
            {
                chat.ClosePanel();
                IWorkspaceConversationStore? store = null;
                if (WorkspaceId.TryParse(session?.Id, out var workspace))
                {
                    try { store = session!.Conversations; }
                    catch (NotSupportedException) { }
                }
                chat.BindConversationWorkspace(workspace, store);
            }
        }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { resetResearch?.Invoke(); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { document.Browser?.ApplyWorkspaceAdoption(opened); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { document.ApplyWorkspaceAdoption(opened); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { search.ClearForWorkspaceChange(); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { sourceManager.ApplyWorkspaceAdoption(opened); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { bookmarks?.ApplyWorkspaceAdoption(); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { notes?.ApplyWorkspaceAdoption(); }
        catch (Exception error) { (failures ??= []).Add(error); }

        if (failures is null) return;
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException("Multiple workspace presentation observers failed.", failures);
    }

    internal static void ApplySourceScan(SourceScanPresentation scan, SearchViewModel search, DocumentViewModel? document)
    {
        List<Exception>? failures = null;
        try { search.ObserveSearchScan(scan); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { document?.ApplySourceScan(scan); }
        catch (Exception error) { (failures ??= []).Add(error); }
        if (failures is null) return;
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException("Multiple source scan observers failed.", failures);
    }

    private static void ApplySourceRevocation(string sourceId, SearchViewModel search, DocumentViewModel? document)
    {
        List<Exception>? failures = null;
        try { search.RemoveSource(sourceId); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { document?.OnSourceRevoked(sourceId); }
        catch (Exception error) { (failures ??= []).Add(error); }
        if (failures is null) return;
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException("Multiple source revocation observers failed.", failures);
    }
}
