using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Runtime.ExceptionServices;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns bounded source browsing, candidate selection, and the explicit document-open operation.</summary>
public sealed partial class SourceBrowserViewModel : ReactiveObject, IActivatableViewModel
{
    private sealed record NavigationReference(string SourceId, int WorkspaceEpoch, int SourceEpoch, string RelativePath);
    private enum ListingState { NoWorkspace, NoSource, Loading, Ready, Empty, Incomplete, Unavailable, Failed, Cancelled, Revoked }
    private enum OpeningState { Empty, Loading, Cancelled, Unavailable, Failed }

    private readonly BrowseSourceDocuments _browse;
    private readonly IObservable<SourceGrant?> _selectedSource;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<string, MarkdownDocument?, OpenedSourceDocumentIdentity?> _presentDocument;
    private readonly Action<OpenedSourceDocumentIdentity?>? _documentOpened;
    private readonly Func<string?> _currentDocumentPath;
    private Func<OpenedSourceDocumentIdentity?> _currentDocumentIdentity = () => null;
    private readonly List<NavigationReference> _backStack = [];
    private SourceGrant? _source;
    private IReadOnlyList<MarkdownDocumentCandidate> _candidates = Array.Empty<MarkdownDocumentCandidate>();
    private IReadOnlyList<SourceBrowserTreeNode> _treeRoots = Array.Empty<SourceBrowserTreeNode>();
    private MarkdownDocumentCandidate? _selectedCandidate;
    private SourceBrowserTreeNode? _selectedTreeNode;
    private ListingState _listingState = ListingState.NoWorkspace;
    private OpeningState _openingState;
    private CancellationTokenSource? _selectionLifetime;
    private CancellationTokenSource? _openingCancellation;
    private long _listingGeneration;
    private long _selectionGeneration;
    private long _openingGeneration;
    private bool _browsePending;
    private string? _revokedSourceId;
    private string? _lastOpenedPath;
    private PresentedDocumentLinkContext? _activeLinkContext;
    private long _presentationGeneration;

    internal SourceBrowserViewModel(BrowseSourceDocuments browse, IObservable<SourceGrant?> selectedSource,
        WorkspacePresentationContext presentation, WorkspaceOperationLifecycle operations, IUiDispatcher dispatcher,
        Action<string, MarkdownDocument?, OpenedSourceDocumentIdentity?> presentDocument, Func<string?>? currentDocumentPath = null,
        Action<OpenedSourceDocumentIdentity?>? documentOpened = null)
    {
        _browse = browse ?? throw new ArgumentNullException(nameof(browse));
        _selectedSource = selectedSource ?? throw new ArgumentNullException(nameof(selectedSource));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _presentDocument = presentDocument ?? throw new ArgumentNullException(nameof(presentDocument));
        _documentOpened = documentOpened;
        _currentDocumentPath = currentDocumentPath ?? (() => null);

        BrowseSourceCommand = ReactiveCommand.CreateFromTask(token => RunBrowseAsync(token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.HasSource), (idle, selected) => idle && selected));
        OpenDocumentCommand = ReactiveCommand.CreateFromTask<MarkdownDocumentCandidate>((candidate, token) => RunOpenAsync(candidate, token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.SelectedCandidate).Select(candidate => candidate is not null),
                    (idle, selected) => idle && selected));
        OpenLinkedDocumentCommand = ReactiveCommand.CreateFromTask<MarkdownLinkProposal>((proposal, token) => RunLinkedOpenAsync(proposal, token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.HasSource), (idle, selected) => idle && selected));
        OpenBacklinkCommand = ReactiveCommand.CreateFromTask<MarkdownBacklinkProposal>(
            (proposal, token) => OpenBacklinkAsync(proposal, token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy));
        BackCommand = ReactiveCommand.CreateFromTask(token => RunBackAsync(token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.CanGoBack), (idle, canGoBack) => idle && canGoBack));

        InitializeComparisonCommand();
        InitializeEntryCreation();

        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ => RaiseLocalizedProperties()).DisposeWith(disposables);
            _selectedSource.Subscribe(OnSelectedSourceChanged).DisposeWith(disposables);
            _presentation.WhenAnyValue(owner => owner.Sources).Subscribe(_ => ObservePinnedScope()).DisposeWith(disposables);
            _operations.WhenAnyValue(owner => owner.IsBusy).Where(busy => !busy)
                .Subscribe(_ => TryStartPendingBrowse()).DisposeWith(disposables);
            Disposable.Create(OnViewDeactivated).DisposeWith(disposables);
        });
    }

    /// <summary>ReactiveUI activation owner for workspace/source observation.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>Lists bounded metadata for the currently selected authorized source.</summary>
    public ReactiveCommand<Unit, Unit> BrowseSourceCommand { get; }

    /// <summary>Opens only the currently selected candidate from the current bounded listing.</summary>
    public ReactiveCommand<MarkdownDocumentCandidate, Unit> OpenDocumentCommand { get; }
    /// <summary>Opens a relative Markdown target only when it matches a current listed candidate.</summary>
    public ReactiveCommand<MarkdownLinkProposal, Unit> OpenLinkedDocumentCommand { get; }
    /// <summary>Opens a displayed incoming link only while its source presentation remains current.</summary>
    public ReactiveCommand<MarkdownBacklinkProposal, Unit> OpenBacklinkCommand { get; }
    /// <summary>Reopens the previous candidate after revalidation through the same Core use case.</summary>
    public ReactiveCommand<Unit, Unit> BackCommand { get; }

    /// <summary>The single bounded candidate projection for the selected source.</summary>
    public IReadOnlyList<MarkdownDocumentCandidate> Candidates => _candidates;
    /// <summary>Hierarchical rows derived only from the current bounded candidate list.</summary>
    public IReadOnlyList<SourceBrowserTreeNode> TreeRoots => _treeRoots;
    /// <summary>Presentation-bound navigation authority offered to the inert renderer.</summary>
    public PresentedDocumentLinkContext? ActiveLinkContext => _activeLinkContext;
    /// <summary>Whether a prior same-source candidate reference can be revalidated and reopened.</summary>
    public bool CanGoBack => _backStack.Count > 0 && _activeLinkContext is not null;

    /// <summary>The candidate selected for explicit opening.</summary>
    public MarkdownDocumentCandidate? SelectedCandidate
    {
        get => _selectedCandidate;
        set
        {
            VerifyUiThread();
            if (ReferenceEquals(_selectedCandidate, value)) return;
            var matchingNode = value is null ? null : FindTreeNode(_treeRoots, value);
            if (!ReferenceEquals(_selectedTreeNode, matchingNode))
            {
                _selectedTreeNode = matchingNode;
                this.RaisePropertyChanged(nameof(SelectedTreeNode));
            }
            ClearLinkContext();
            _selectedCandidate = value;
            _openingGeneration++;
            var cancellation = _openingCancellation;
            _openingCancellation = null;
            try { cancellation?.Cancel(); }
            catch (ObjectDisposedException) { }
            var openingChanged = _openingState != OpeningState.Empty;
            _openingState = OpeningState.Empty;
            this.RaisePropertyChanged();
            if (openingChanged) this.RaisePropertyChanged(nameof(OpeningStatus));
            if (_source is { } source) _presentDocument(source.SourceId, null, null);
        }
    }

    /// <summary>Currently selected native tree row; folders are not openable candidates.</summary>
    public SourceBrowserTreeNode? SelectedTreeNode
    {
        get => _selectedTreeNode;
        set
        {
            VerifyUiThread();
            if (ReferenceEquals(_selectedTreeNode, value)) return;
            _selectedTreeNode = value;
            this.RaisePropertyChanged();
            SelectedCandidate = value?.Candidate;
        }
    }

    /// <summary>Whether a currently selected grant can be browsed.</summary>
    public bool HasSource => _source is { IsEnabled: true };

    /// <summary>Localized listing state, distinct from the state of an explicit open.</summary>
    public string ListingStatus => _listingState switch
    {
        ListingState.NoWorkspace => string.Empty,
        ListingState.NoSource => Copy.BrowseUnselected,
        ListingState.Loading => Copy.BrowseLoading,
        ListingState.Ready => string.Empty,
        ListingState.Empty => Copy.BrowseEmpty,
        ListingState.Incomplete => Copy.BrowseIncomplete,
        ListingState.Unavailable => Copy.BrowseUnavailable,
        ListingState.Failed => Copy.BrowseFailed,
        ListingState.Cancelled => Copy.BrowseCancelled,
        ListingState.Revoked => Copy.BrowseRevoked,
        _ => string.Empty
    };

    /// <summary>Localized state of opening the selected candidate; it never overwrites listing status.</summary>
    public string OpeningStatus => _openingState switch
    {
        OpeningState.Empty => string.Empty,
        OpeningState.Loading => Copy.BrowseOpening,
        OpeningState.Cancelled => Copy.BrowseCancelled,
        OpeningState.Unavailable => Copy.BrowseOpenUnavailable,
        OpeningState.Failed => Copy.BrowseFailed,
        _ => string.Empty
    };

    /// <summary>Localized action for refreshing the bounded listing.</summary>
    public string BrowseLabel => Copy.BrowseDocuments;

    /// <summary>Localized action for opening the selected candidate.</summary>
    public string OpenLabel => Copy.OpenDocument;
    /// <summary>Localized back-navigation action.</summary>
    public string BackLabel => Copy.BackDocument;
    /// <summary>Localized safe source label using only the granted root's final path segment.</summary>
    public string SourceLabel => _source is { } source
        ? Copy.BrowseSourcePrefix + (Path.GetFileName(source.Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } name
            ? name
            : Copy.BrowseSourceFallback)
        : string.Empty;

    private WorkspaceCopy Copy => _presentation.Copy;

    private void OnSelectedSourceChanged(SourceGrant? source)
    {
        VerifyUiThread();
        if (SameSource(_source, source))
        {
            if (source is not null && _selectionLifetime is null)
            {
                _selectionGeneration++;
                _selectionLifetime = new CancellationTokenSource();
                this.RaisePropertyChanged(nameof(CanCreateEntries));
            }
            return;
        }
        var previousSource = _source;
        var previousSelectionLifetime = _selectionLifetime;
        var previousOpenCancellation = _openingCancellation;
        _listingGeneration++;
        _selectionGeneration++;
        _openingGeneration++;
        _selectionLifetime = source is null ? null : new CancellationTokenSource();
        _openingCancellation = null;
        _source = source;
        ResetEntryCreationState();
        _backStack.Clear();
        _lastOpenedPath = null;
        ClearLinkContext();
        _browsePending = source is not null;
        if (source is not null) _revokedSourceId = null;

        var preserveRevocation = source is null && previousSource is null && _revokedSourceId is not null;
        _candidates = Array.Empty<MarkdownDocumentCandidate>();
        _treeRoots = Array.Empty<SourceBrowserTreeNode>();
        _selectedCandidate = null;
        _selectedTreeNode = null;
        _listingState = preserveRevocation
            ? ListingState.Revoked
            : source is null
                ? (_presentation.CaptureOwner().Session is null ? ListingState.NoWorkspace : ListingState.NoSource)
                : ListingState.Loading;
        _openingState = OpeningState.Empty;

        List<Exception>? failures = null;
        ResetComparison(ref failures, preservePinned: previousSource is not null && KeepPinnedForOtherSource());
        try { CancelAndDispose(previousSelectionLifetime); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { previousOpenCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }

        PublishEntryReset(ref failures);
        Publish(nameof(HasSource), ref failures);
        Publish(nameof(SourceLabel), ref failures);
        Publish(nameof(Candidates), ref failures);
        Publish(nameof(TreeRoots), ref failures);
        Publish(nameof(CanGoBack), ref failures);
        Publish(nameof(SelectedCandidate), ref failures);
        Publish(nameof(SelectedTreeNode), ref failures);
        Publish(nameof(ListingStatus), ref failures);
        Publish(nameof(OpeningStatus), ref failures);
        TryStartPendingBrowse();
        ThrowObserverFailures(failures, "Source browser selection observers failed.");
    }

    private async Task RunBrowseAsync(CancellationToken commandToken)
    {
        var source = _source;
        var lifetime = _selectionLifetime;
        var generation = _listingGeneration;
        var selectionGeneration = _selectionGeneration;
        if (source is null || lifetime is null) return;
        _browsePending = false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, lifetime.Token);
        var operationToken = CancellationToken.None;
        try
        {
            await _operations.RunAsync(async (token, operationSession) =>
            {
            operationToken = token;
            var capture = await _dispatcher.InvokeAsync(() => Capture(source));
            if (!CanApply(capture, source, generation, selectionGeneration, operationSession, token)) return;
            var result = await _browse.ListAsync(capture.Session!, capture.Session!.Id, source, capture.Scope, token).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                if (!CanApply(capture, source, generation, selectionGeneration, operationSession, token)) return;
                if (result.Disposition == BrowseSourceDisposition.Cancelled)
                {
                    SetListingState(ListingState.Cancelled);
                    return;
                }
                if (result.Disposition == BrowseSourceDisposition.NotAuthorized)
                {
                    MarkRevoked(source.SourceId);
                    return;
                }
                ResetComparison(preservePinned: KeepPinnedForOtherSource());
                _candidates = result.Candidates.ToArray();
                _treeRoots = BuildTree(_candidates);
                ClearLinkContext();
                _selectedCandidate = null;
                _selectedTreeNode = null;
                _listingState = result.Disposition switch
                {
                    BrowseSourceDisposition.Complete when _candidates.Count == 0 => ListingState.Empty,
                    BrowseSourceDisposition.Complete => ListingState.Ready,
                    BrowseSourceDisposition.Incomplete => ListingState.Incomplete,
                    BrowseSourceDisposition.Unavailable => ListingState.Unavailable,
                    _ => ListingState.Failed
                };
                this.RaisePropertyChanged(nameof(Candidates));
                this.RaisePropertyChanged(nameof(TreeRoots));
                this.RaisePropertyChanged(nameof(SelectedCandidate));
                this.RaisePropertyChanged(nameof(SelectedTreeNode));
                this.RaisePropertyChanged(nameof(ListingStatus));
            });
            }, linked.Token, (error, operationSession, token) =>
            {
                _dispatcher.Post(() =>
                {
                    if (_operations.CanApply(operationSession, token) && IsCurrent(source, generation, selectionGeneration))
                        SetListingState(ListingState.Failed);
                });
            }, () =>
            {
                ResetComparison(preservePinned: KeepPinnedForOtherSource());
                SetListingState(ListingState.Loading);
            }).ConfigureAwait(false);
        }
        finally
        {
            if (linked.IsCancellationRequested || operationToken.IsCancellationRequested)
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    if (_operations.IsActive && IsCurrent(source, generation, selectionGeneration) &&
                        _listingState == ListingState.Loading) SetListingState(ListingState.Cancelled);
                }).ConfigureAwait(false);
            }
        }
    }

    private async Task RunOpenAsync(MarkdownDocumentCandidate candidate, CancellationToken commandToken,
        bool fromLink = false, NavigationReference? fromBack = null, PresentedDocumentLinkContext? linkContext = null)
    {
        var source = _source;
        var lifetime = _selectionLifetime;
        var generation = _listingGeneration;
        var selectionGeneration = _selectionGeneration;
        var openingGeneration = _openingGeneration;
        var previousDocumentPath = _currentDocumentPath();
        if (source is null || lifetime is null || !IsPresentedCandidate(candidate, linkContext)) return;
        var openCancellation = new CancellationTokenSource();
        _openingCancellation = openCancellation;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, lifetime.Token, openCancellation.Token);
        var operationToken = CancellationToken.None;
        try
        {
            await _operations.RunAsync(async (token, operationSession) =>
            {
                operationToken = token;
                var capture = await _dispatcher.InvokeAsync(() => Capture(source));
                if (!CanApply(capture, source, generation, selectionGeneration, operationSession, token) ||
                    !IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null, linkContext) ||
                    !IsCurrentNavigationOwner(linkContext)) return;
                var result = await _browse.OpenAsync(capture.Session!, capture.Session!.Id, source, capture.Scope,
                    candidate, token).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    if (!CanApply(capture, source, generation, selectionGeneration, operationSession, token) ||
                        !IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null, linkContext) ||
                        !IsCurrentNavigationOwner(linkContext)) return;
                    switch (result.Disposition)
                    {
                        case BrowseSourceDisposition.Complete when result.Document is { } document &&
                            result.OpenedDocumentIdentity is { } openedIdentity:
                            if (!string.Equals(openedIdentity.WorkspaceId, capture.Session!.Id, StringComparison.Ordinal) ||
                                !string.Equals(openedIdentity.SourceId, source.SourceId, StringComparison.Ordinal) ||
                                !string.Equals(openedIdentity.RelativePath, candidate.RelativePath, StringComparison.Ordinal) ||
                                !string.Equals(document.RelativePath, candidate.RelativePath, StringComparison.Ordinal) ||
                                !IsSha256Revision(openedIdentity.Revision))
                            {
                                SetOpeningState(OpeningState.Unavailable);
                                break;
                            }
                            if (fromLink && _lastOpenedPath is { } prior && prior == previousDocumentPath && prior != candidate.RelativePath)
                                _backStack.Add(new NavigationReference(source.SourceId, capture.WorkspaceEpoch, capture.SourceEpoch, prior));
                            if (_backStack.Count > 20) _backStack.RemoveAt(0);
                            if (fromBack is not null && _backStack.Count > 0 && _backStack[^1] == fromBack)
                                _backStack.RemoveAt(_backStack.Count - 1);
                            _lastOpenedPath = candidate.RelativePath;
                            _selectedCandidate = candidate;
                            _selectedTreeNode = FindTreeNode(_treeRoots, candidate);
                            this.RaisePropertyChanged(nameof(SelectedCandidate));
                            this.RaisePropertyChanged(nameof(SelectedTreeNode));
                            _presentDocument(source.SourceId, document, openedIdentity);
                            _documentOpened?.Invoke(openedIdentity);
                            SetLinkContext(new PresentedDocumentLinkContext(capture.Session!.Id, source.SourceId, capture.WorkspaceEpoch,
                                capture.SourceEpoch, candidate.RelativePath, openedIdentity.Revision,
                                ++_presentationGeneration, linkContext?.Candidates ?? _candidates));
                            this.RaisePropertyChanged(nameof(CanGoBack));
                            SetOpeningState(OpeningState.Empty);
                            break;
                        case BrowseSourceDisposition.Cancelled:
                            SetOpeningState(OpeningState.Cancelled);
                            break;
                        case BrowseSourceDisposition.NotAuthorized:
                            MarkRevoked(source.SourceId);
                            break;
                        case BrowseSourceDisposition.Unavailable:
                            SetOpeningState(OpeningState.Unavailable);
                            break;
                        default:
                            SetOpeningState(OpeningState.Failed);
                            break;
                    }
                });
            }, linked.Token, (error, operationSession, token) =>
            {
                _dispatcher.Post(() =>
                {
                    if (_operations.CanApply(operationSession, token) && IsCurrent(source, generation, selectionGeneration) &&
                        IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null, linkContext) &&
                        IsCurrentNavigationOwner(linkContext)) SetOpeningState(OpeningState.Failed);
                });
            }, () => SetOpeningState(OpeningState.Loading)).ConfigureAwait(false);
        }
        finally
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(_openingCancellation, openCancellation)) _openingCancellation = null;
                if (_operations.IsActive && (linked.IsCancellationRequested || operationToken.IsCancellationRequested) &&
                    IsCurrent(source, generation, selectionGeneration) && IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null, linkContext) &&
                    IsCurrentNavigationOwner(linkContext) &&
                    _openingState == OpeningState.Loading) SetOpeningState(OpeningState.Cancelled);
                openCancellation.Dispose();
            }).ConfigureAwait(false);
        }
    }

    private async Task RunLinkedOpenAsync(MarkdownLinkProposal proposal, CancellationToken token)
    {
        VerifyUiThread();
        if (proposal is null || _source is not { IsEnabled: true } source || !ReferenceEquals(proposal.Presentation, _activeLinkContext) ||
            proposal.Presentation.SourceId != source.SourceId || _currentDocumentPath() != proposal.Presentation.OriginRelativePath) return;
        var capture = Capture(source);
        if (capture.Session is null || capture.Session.Id != proposal.Presentation.WorkspaceId ||
            capture.WorkspaceEpoch != proposal.Presentation.WorkspaceEpoch ||
            capture.SourceEpoch != proposal.Presentation.SourceEpoch ||
            !proposal.Presentation.Candidates.Any(item => ReferenceEquals(item, proposal.Candidate))) return;
        await RunOpenAsync(proposal.Candidate, token, fromLink: true, linkContext: proposal.Presentation).ConfigureAwait(false);
    }

    /// <summary>Runs the revision-bound backlink open path with cooperative cancellation.</summary>
    public Task OpenBacklinkAsync(MarkdownBacklinkProposal proposal, CancellationToken cancellationToken) =>
        RunBacklinkOpenAsync(proposal, cancellationToken);

    private async Task RunBacklinkOpenAsync(MarkdownBacklinkProposal proposal, CancellationToken token)
    {
        VerifyUiThread();
        if (proposal is null || !IsCurrentBacklinkProposal(proposal) ||
            !proposal.Presentation.Candidates.Any(item => ReferenceEquals(item, proposal.Candidate)) ||
            !SourceDocumentPathRules.IsCanonicalIdentityPath(proposal.Candidate.RelativePath) ||
            !IsSha256Revision(proposal.ExpectedRevision)) return;
        var sourceMatches = _presentation.Sources.Where(item => item.IsEnabled &&
            item.SourceId == proposal.Presentation.SourceId).ToArray();
        if (sourceMatches.Length != 1) return;
        var source = sourceMatches[0];
        var generation = ++_openingGeneration;
        var priorCancellation = _openingCancellation;
        var openCancellation = new CancellationTokenSource();
        _openingCancellation = openCancellation;
        try { priorCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, openCancellation.Token);
        try
        {
            await _operations.RunAsync(async (operationToken, operationSession) =>
            {
                var capture = await _dispatcher.InvokeAsync(() => Capture(source));
                if (!CanApplyBacklink(capture, source, operationSession, operationToken, proposal, generation)) return;
                var result = await _browse.OpenAsync(capture.Session!, capture.Session!.Id, source, capture.Scope,
                    proposal.Candidate, operationToken).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    if (!CanApplyBacklink(capture, source, operationSession, operationToken, proposal, generation)) return;
                    if (result.Disposition == BrowseSourceDisposition.NotAuthorized)
                    {
                        MarkRevoked(source.SourceId);
                        return;
                    }
                    if (result.Disposition != BrowseSourceDisposition.Complete || result.Document is not { } document ||
                        result.OpenedDocumentIdentity is not { } identity)
                    {
                        SetOpeningState(result.Disposition == BrowseSourceDisposition.Cancelled
                            ? OpeningState.Cancelled : OpeningState.Unavailable);
                        return;
                    }
                    if (!string.Equals(identity.WorkspaceId, capture.Session!.Id, StringComparison.Ordinal) ||
                        !string.Equals(identity.SourceId, source.SourceId, StringComparison.Ordinal) ||
                        !string.Equals(identity.RelativePath, proposal.Candidate.RelativePath, StringComparison.Ordinal) ||
                        !string.Equals(document.RelativePath, proposal.Candidate.RelativePath, StringComparison.Ordinal) ||
                        !string.Equals(identity.Revision, proposal.ExpectedRevision, StringComparison.Ordinal) ||
                        !IsSha256Revision(identity.Revision))
                    {
                        SetOpeningState(OpeningState.Unavailable);
                        return;
                    }
                    _lastOpenedPath = proposal.Candidate.RelativePath;
                    _presentDocument(source.SourceId, document, identity);
                    _documentOpened?.Invoke(identity);
                    SetLinkContext(new PresentedDocumentLinkContext(identity.WorkspaceId, identity.SourceId,
                        capture.WorkspaceEpoch, capture.SourceEpoch, identity.RelativePath, identity.Revision,
                        ++_presentationGeneration, proposal.Presentation.Candidates));
                    SetOpeningState(OpeningState.Empty);
                });
            }, linked.Token, (error, operationSession, operationToken) =>
            {
                _dispatcher.Post(() =>
                {
                    if (_operations.CanApply(operationSession, operationToken) &&
                        IsCurrentBacklinkProposal(proposal) && generation == _openingGeneration)
                        SetOpeningState(OpeningState.Failed);
                });
            }, () => SetOpeningState(OpeningState.Loading)).ConfigureAwait(false);
        }
        finally
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(_openingCancellation, openCancellation)) _openingCancellation = null;
                if (linked.IsCancellationRequested && generation == _openingGeneration &&
                    IsCurrentBacklinkProposal(proposal) && _openingState == OpeningState.Loading)
                    SetOpeningState(OpeningState.Cancelled);
                openCancellation.Dispose();
            }).ConfigureAwait(false);
        }
    }

    private bool CanApplyBacklink((IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch,
        int SourceEpoch, IReadOnlyList<SourceGrant> Scope) capture, SourceGrant source,
        WorkspaceOperationSession operationSession, CancellationToken token,
        MarkdownBacklinkProposal proposal, long generation) =>
        capture.Session is not null && capture.Resources is not null &&
        ReferenceEquals(capture.Resources.Session, capture.Session) &&
        generation == _openingGeneration && IsCurrentBacklinkProposal(proposal) &&
        _operations.CanApply(operationSession, token) &&
        _presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) &&
        capture.Session.Id == proposal.Presentation.WorkspaceId &&
        capture.WorkspaceEpoch == proposal.Presentation.WorkspaceEpoch &&
        capture.SourceEpoch == proposal.Presentation.SourceEpoch &&
        _presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, source.SourceId,
            capture.SourceEpoch, requireVisible: true) &&
        capture.Scope.Any(grant => grant.IsEnabled && grant.SourceId == source.SourceId &&
            grant.SameVersion(source) && SourcePathRules.SamePath(grant.Root, source.Root));

    private bool IsCurrentBacklinkProposal(MarkdownBacklinkProposal proposal) =>
        ReferenceEquals(proposal.Presentation, _activeLinkContext) &&
        proposal.Presentation.SourceId == _currentDocumentIdentity()?.SourceId &&
        _currentDocumentPath() == proposal.Presentation.OriginRelativePath &&
        MatchesCurrentOrigin(proposal.Presentation);

    /// <summary>Publishes link authority for a document explicitly opened through the search-hit use case.</summary>
    internal void SetPresentedDocumentContext(OpenedSourceDocumentIdentity identity,
        IReadOnlyList<MarkdownDocumentCandidate> candidates)
    {
        VerifyUiThread();
        var sourceMatches = _presentation.Sources.Where(item => item.IsEnabled && item.SourceId == identity.SourceId).ToArray();
        if (sourceMatches.Length != 1 || !SourceDocumentPathRules.IsCanonicalIdentityPath(identity.RelativePath) ||
            !IsSha256Revision(identity.Revision)) return;
        var source = sourceMatches[0];
        var capture = Capture(source);
        if (capture.Session is null || capture.Resources is null || capture.Session.Id != identity.WorkspaceId ||
            !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) ||
            !_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, source.SourceId,
                capture.SourceEpoch, requireVisible: true)) return;
        SetLinkContext(new PresentedDocumentLinkContext(identity.WorkspaceId, identity.SourceId,
            capture.WorkspaceEpoch, capture.SourceEpoch, identity.RelativePath, identity.Revision,
            ++_presentationGeneration, candidates));
    }

    internal void AttachCurrentDocumentIdentityProvider(Func<OpenedSourceDocumentIdentity?> provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (_currentDocumentIdentity() is not null) throw new InvalidOperationException("The current document identity provider is already active.");
        _currentDocumentIdentity = provider;
    }

    private bool MatchesCurrentOrigin(PresentedDocumentLinkContext context) =>
        _currentDocumentIdentity() is { } identity &&
        string.Equals(identity.WorkspaceId, context.WorkspaceId, StringComparison.Ordinal) &&
        string.Equals(identity.SourceId, context.SourceId, StringComparison.Ordinal) &&
        string.Equals(identity.RelativePath, context.OriginRelativePath, StringComparison.Ordinal) &&
        string.Equals(identity.Revision, context.OriginRevision, StringComparison.Ordinal);

    private static bool IsSha256Revision(string revision) => revision is { Length: 64 } && revision.All(character =>
        character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private bool IsPresentedCandidate(MarkdownDocumentCandidate candidate, PresentedDocumentLinkContext? owner) =>
        owner is null ? _candidates.Contains(candidate) : owner.Candidates.Any(item => ReferenceEquals(item, candidate));

    private void SetLinkContext(PresentedDocumentLinkContext context)
    {
        _activeLinkContext = context;
        this.RaisePropertyChanged(nameof(ActiveLinkContext));
    }

    internal void InvalidateDocumentNavigation()
    {
        VerifyUiThread();
        var openingCancellation = _openingCancellation;
        _openingCancellation = null;
        _openingGeneration++;
        ClearLinkContext();
        _backStack.Clear();
        _lastOpenedPath = null;
        this.RaisePropertyChanged(nameof(CanGoBack));
        if (_openingState == OpeningState.Loading) SetOpeningState(OpeningState.Cancelled);
        try { openingCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void ClearLinkContext()
    {
        _presentationGeneration++;
        if (_activeLinkContext is null) return;
        _activeLinkContext = null;
        this.RaisePropertyChanged(nameof(ActiveLinkContext));
    }

    private async Task RunBackAsync(CancellationToken token)
    {
        VerifyUiThread();
        if (_backStack.Count == 0 || _activeLinkContext is not { } navigationOwner || _source is not { IsEnabled: true } source) return;
        var reference = _backStack[^1];
        var capture = Capture(source);
        if (capture.Session is null || reference.SourceId != source.SourceId ||
            reference.WorkspaceEpoch != capture.WorkspaceEpoch || reference.SourceEpoch != capture.SourceEpoch) return;
        var candidate = _candidates.SingleOrDefault(item => item.RelativePath == reference.RelativePath);
        if (candidate is null) return;
        await RunOpenAsync(candidate, token, fromBack: reference, linkContext: navigationOwner).ConfigureAwait(false);
    }

    private (IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch, int SourceEpoch,
        IReadOnlyList<SourceGrant> Scope) Capture(SourceGrant source)
    {
        var owner = _presentation.CaptureOwner();
        return (owner.Session, owner.Resources, owner.WorkspaceEpoch, _presentation.SourceEpoch(source.SourceId),
            _presentation.CaptureOpenScope());
    }

    private bool CanApply((IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch, int SourceEpoch,
        IReadOnlyList<SourceGrant> Scope) capture, SourceGrant source, long generation, long selectionGeneration,
        WorkspaceOperationSession operationSession, CancellationToken token) =>
        capture.Session is not null && capture.Resources is not null && ReferenceEquals(capture.Resources.Session, capture.Session) &&
        IsCurrent(source, generation, selectionGeneration) && _operations.CanApply(operationSession, token) &&
        _presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) &&
        _presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, source.SourceId, capture.SourceEpoch, true) &&
        _presentation.Sources.Any(item => item.IsEnabled && item.SourceId == source.SourceId &&
            item.SameVersion(source) && SourcePathRules.SamePath(item.Root, source.Root));

    private bool IsCurrent(SourceGrant source, long listingGeneration, long selectionGeneration) =>
        listingGeneration == _listingGeneration && selectionGeneration == _selectionGeneration && SameSource(_source, source);

    private bool IsCurrentOpening(long openingGeneration, MarkdownDocumentCandidate candidate, bool allowUnselected = false,
        PresentedDocumentLinkContext? owner = null) =>
        openingGeneration == _openingGeneration && (allowUnselected || ReferenceEquals(_selectedCandidate, candidate)) &&
        (owner is null ? _candidates.Contains(candidate) : IsCurrentNavigationOwner(owner) && IsPresentedCandidate(candidate, owner));

    private bool IsCurrentNavigationOwner(PresentedDocumentLinkContext? owner) => owner is null ||
        ReferenceEquals(owner, _activeLinkContext) && owner.Generation == _presentationGeneration;

    internal void RequestRefreshAfterMutation(SourceGrant expected)
    {
        VerifyUiThread();
        if (_source != expected || !_operations.IsActive || _selectionLifetime is null) return;
        _browsePending = true;
        TryStartPendingBrowse();
    }

    private void TryStartPendingBrowse()
    {
        if (!_browsePending || _source is null || !_operations.IsActive || _operations.IsBusy) return;
        _ = BrowseSourceCommand.Execute().Subscribe();
    }

    private void OnViewDeactivated()
    {
        VerifyUiThread();
        _listingGeneration++;
        _selectionGeneration++;
        _openingGeneration++;
        var selectionLifetime = _selectionLifetime;
        var openingCancellation = _openingCancellation;
        _selectionLifetime = null;
        _openingCancellation = null;
        ResetEntryCreationState();
        _browsePending = false;
        _backStack.Clear();
        _lastOpenedPath = null;
        ClearLinkContext();
        this.RaisePropertyChanged(nameof(CanGoBack));
        List<Exception>? failures = null;
        ResetComparison(ref failures);
        try { CancelAndDispose(selectionLifetime); } catch (Exception error) { (failures ??= []).Add(error); }
        try { openingCancellation?.Cancel(); } catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }
        if (_listingState == ListingState.Loading) SetListingState(ListingState.Cancelled);
        if (_openingState == OpeningState.Loading) SetOpeningState(OpeningState.Cancelled);
        PublishEntryReset(ref failures);
        ThrowObserverFailures(failures, "Source browser deactivation cancelled work with a failure.");
    }

    internal void ApplyWorkspaceAdoption(WorkspaceOpenPresentation opened)
    {
        VerifyUiThread();
        var previousSource = _source;
        var previousSelectionLifetime = _selectionLifetime;
        var previousOpenCancellation = _openingCancellation;
        _listingGeneration++;
        _selectionGeneration++;
        _openingGeneration++;
        _source = null;
        ResetEntryCreationState();
        _backStack.Clear();
        _lastOpenedPath = null;
        _selectionLifetime = null;
        _openingCancellation = null;
        ResetEntryCreationState();
        _browsePending = false;
        _revokedSourceId = null;
        _candidates = Array.Empty<MarkdownDocumentCandidate>();
        _treeRoots = Array.Empty<SourceBrowserTreeNode>();
        _selectedCandidate = null;
        _selectedTreeNode = null;
        _listingState = _presentation.CaptureOwner().Resources is null ? ListingState.NoWorkspace : ListingState.NoSource;
        _openingState = OpeningState.Empty;

        List<Exception>? failures = null;
        ResetComparison(ref failures);
        try { CancelAndDispose(previousSelectionLifetime); } catch (Exception error) { (failures ??= []).Add(error); }
        try { previousOpenCancellation?.Cancel(); } catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }
        if (previousSource is not null)
        {
            try { _presentDocument(previousSource.SourceId, null, null); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        PublishEntryReset(ref failures);
        Publish(nameof(HasSource), ref failures);
        Publish(nameof(SourceLabel), ref failures);
        Publish(nameof(Candidates), ref failures);
        Publish(nameof(TreeRoots), ref failures);
        Publish(nameof(CanGoBack), ref failures);
        Publish(nameof(SelectedCandidate), ref failures);
        Publish(nameof(SelectedTreeNode), ref failures);
        Publish(nameof(ListingStatus), ref failures);
        Publish(nameof(OpeningStatus), ref failures);
        ThrowObserverFailures(failures, "Source browser workspace reset observers failed.");
    }

    internal void OnSourceRevoked(string sourceId)
    {
        VerifyUiThread();
        if (_source?.SourceId == sourceId) MarkRevoked(sourceId);
        else if (_pinnedComparison?.Selection.Source.SourceId == sourceId) ResetComparison();
    }

    private void MarkRevoked(string sourceId)
    {
        VerifyUiThread();
        if (_source?.SourceId != sourceId) return;
        _revokedSourceId = sourceId;
        _listingGeneration++;
        _selectionGeneration++;
        _openingGeneration++;
        var selectionLifetime = _selectionLifetime;
        var openingCancellation = _openingCancellation;
        _selectionLifetime = null;
        _openingCancellation = null;
        _source = null;
        ResetEntryCreationState();
        _backStack.Clear();
        _lastOpenedPath = null;
        ClearLinkContext();
        _browsePending = false;
        _candidates = Array.Empty<MarkdownDocumentCandidate>();
        _treeRoots = Array.Empty<SourceBrowserTreeNode>();
        _selectedCandidate = null;
        _selectedTreeNode = null;
        var openingChanged = _openingState != OpeningState.Empty;
        _openingState = OpeningState.Empty;
        _listingState = ListingState.Revoked;
        List<Exception>? failures = null;
        ResetComparison(ref failures);
        try { CancelAndDispose(selectionLifetime); } catch (Exception error) { (failures ??= []).Add(error); }
        try { openingCancellation?.Cancel(); } catch (ObjectDisposedException) { }
        try { _presentDocument(sourceId, null, null); } catch (Exception error) { (failures ??= []).Add(error); }
        PublishEntryReset(ref failures);
        Publish(nameof(HasSource), ref failures);
        Publish(nameof(SourceLabel), ref failures);
        Publish(nameof(Candidates), ref failures);
        Publish(nameof(TreeRoots), ref failures);
        Publish(nameof(CanGoBack), ref failures);
        Publish(nameof(SelectedCandidate), ref failures);
        Publish(nameof(SelectedTreeNode), ref failures);
        Publish(nameof(ListingStatus), ref failures);
        if (openingChanged) Publish(nameof(OpeningStatus), ref failures);
        ThrowObserverFailures(failures, "Source revocation cancelled browser work with a failure.");
    }

    private void SetListingState(ListingState state)
    {
        VerifyUiThread();
        if (_listingState == state) return;
        _listingState = state;
        this.RaisePropertyChanged(nameof(ListingStatus));
    }

    private void Publish(string property, ref List<Exception>? failures)
    {
        try { this.RaisePropertyChanged(property); }
        catch (Exception error) { (failures ??= []).Add(error); }
    }

    private void SetOpeningState(OpeningState state)
    {
        VerifyUiThread();
        if (_openingState == state) return;
        _openingState = state;
        this.RaisePropertyChanged(nameof(OpeningStatus));
    }

    private void RaiseLocalizedProperties()
    {
        this.RaisePropertyChanged(nameof(ListingStatus));
        this.RaisePropertyChanged(nameof(OpeningStatus));
        this.RaisePropertyChanged(nameof(BrowseLabel));
        this.RaisePropertyChanged(nameof(OpenLabel));
        this.RaisePropertyChanged(nameof(BackLabel));
        this.RaisePropertyChanged(nameof(SourceLabel));
        this.RaisePropertyChanged(nameof(ComparisonCopy));
        this.RaisePropertyChanged(nameof(ComparisonStatus));
        this.RaisePropertyChanged(nameof(ComparisonEvidence));
        this.RaisePropertyChanged(nameof(ReviewCandidateText));
        this.RaisePropertyChanged(nameof(PinnedComparisonLabel));
        PublishEntryCreationProperties();
    }

    private void VerifyUiThread()
    {
        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("Source browser presentation state must be changed on the UI thread.");
    }

    private static bool SameSource(SourceGrant? left, SourceGrant? right) => left is null ? right is null : right is not null &&
        left.SameVersion(right) && left.IsEnabled == right.IsEnabled && left.SourceId == right.SourceId && SourcePathRules.SamePath(left.Root, right.Root);

    private static IReadOnlyList<SourceBrowserTreeNode> BuildTree(IReadOnlyList<MarkdownDocumentCandidate> candidates)
    {
        var roots = new List<SourceBrowserTreeNode>();
        var rootIndex = new Dictionary<(string Name, bool IsFile), SourceBrowserTreeNode>();
        var directoryIndexes = new Dictionary<string, Dictionary<(string Name, bool IsFile), SourceBrowserTreeNode>>(StringComparer.Ordinal);
        foreach (var candidate in candidates.OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(item => item.RelativePath, StringComparer.Ordinal))
        {
            var segments = candidate.RelativePath.Split('/');
            IList<SourceBrowserTreeNode> level = roots;
            var childIndex = rootIndex;
            var relative = string.Empty;
            for (var segmentIndex = 0; segmentIndex < segments.Length; segmentIndex++)
            {
                relative = relative.Length == 0 ? segments[segmentIndex] : relative + "/" + segments[segmentIndex];
                var isFile = segmentIndex == segments.Length - 1;
                var key = (segments[segmentIndex], isFile);
                if (!childIndex.TryGetValue(key, out var node))
                {
                    node = new SourceBrowserTreeNode(segments[segmentIndex], relative, isFile ? candidate : null);
                    level.Add(node);
                    childIndex.Add(key, node);
                }
                if (isFile) break;
                level = node.Children;
                if (!directoryIndexes.TryGetValue(relative, out var nextIndex))
                    directoryIndexes.Add(relative, nextIndex = new Dictionary<(string Name, bool IsFile), SourceBrowserTreeNode>());
                childIndex = nextIndex;
            }
        }
        return roots;
    }

    private static SourceBrowserTreeNode? FindTreeNode(IEnumerable<SourceBrowserTreeNode> nodes,
        MarkdownDocumentCandidate candidate)
    {
        foreach (var node in nodes)
        {
            if (ReferenceEquals(node.Candidate, candidate)) return node;
            var nested = FindTreeNode(node.Children, candidate);
            if (nested is not null) return nested;
        }
        return null;
    }

    private static void CancelAndDispose(CancellationTokenSource? cancellation)
    {
        if (cancellation is null) return;
        try { cancellation.Cancel(); }
        finally { cancellation.Dispose(); }
    }

    private static void ThrowObserverFailures(List<Exception>? failures, string message)
    {
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException(message, failures);
    }
}
