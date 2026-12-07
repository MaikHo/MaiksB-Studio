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
public sealed class SourceBrowserViewModel : ReactiveObject, IActivatableViewModel
{
    private sealed record NavigationReference(string SourceId, int WorkspaceEpoch, int SourceEpoch, string RelativePath);
    private enum ListingState { NoWorkspace, NoSource, Loading, Ready, Empty, Incomplete, Unavailable, Failed, Cancelled, Revoked }
    private enum OpeningState { Empty, Loading, Cancelled, Unavailable, Failed }

    private readonly BrowseSourceDocuments _browse;
    private readonly IObservable<SourceGrant?> _selectedSource;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<string, MarkdownDocument?> _presentDocument;
    private readonly Func<string?> _currentDocumentPath;
    private readonly List<NavigationReference> _backStack = [];
    private SourceGrant? _source;
    private IReadOnlyList<MarkdownDocumentCandidate> _candidates = Array.Empty<MarkdownDocumentCandidate>();
    private MarkdownDocumentCandidate? _selectedCandidate;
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
        Action<string, MarkdownDocument?> presentDocument, Func<string?>? currentDocumentPath = null)
    {
        _browse = browse ?? throw new ArgumentNullException(nameof(browse));
        _selectedSource = selectedSource ?? throw new ArgumentNullException(nameof(selectedSource));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _presentDocument = presentDocument ?? throw new ArgumentNullException(nameof(presentDocument));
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
        BackCommand = ReactiveCommand.CreateFromTask(token => RunBackAsync(token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.CanGoBack), (idle, canGoBack) => idle && canGoBack));

        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ => RaiseLocalizedProperties()).DisposeWith(disposables);
            _selectedSource.Subscribe(OnSelectedSourceChanged).DisposeWith(disposables);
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
    /// <summary>Reopens the previous candidate after revalidation through the same Core use case.</summary>
    public ReactiveCommand<Unit, Unit> BackCommand { get; }

    /// <summary>The single bounded candidate projection for the selected source.</summary>
    public IReadOnlyList<MarkdownDocumentCandidate> Candidates => _candidates;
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
            if (_source is { } source) _presentDocument(source.SourceId, null);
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
        _backStack.Clear();
        _lastOpenedPath = null;
        ClearLinkContext();
        _browsePending = source is not null;
        if (source is not null) _revokedSourceId = null;

        var preserveRevocation = source is null && previousSource is null && _revokedSourceId is not null;
        _candidates = Array.Empty<MarkdownDocumentCandidate>();
        _selectedCandidate = null;
        _listingState = preserveRevocation
            ? ListingState.Revoked
            : source is null
                ? (_presentation.CaptureOwner().Session is null ? ListingState.NoWorkspace : ListingState.NoSource)
                : ListingState.Loading;
        _openingState = OpeningState.Empty;

        List<Exception>? failures = null;
        try { CancelAndDispose(previousSelectionLifetime); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { previousOpenCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }

        Publish(nameof(HasSource), ref failures);
        Publish(nameof(Candidates), ref failures);
        Publish(nameof(CanGoBack), ref failures);
        Publish(nameof(SelectedCandidate), ref failures);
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
                _candidates = result.Candidates.ToArray();
                ClearLinkContext();
                _selectedCandidate = null;
                _listingState = result.Disposition switch
                {
                    BrowseSourceDisposition.Complete when _candidates.Count == 0 => ListingState.Empty,
                    BrowseSourceDisposition.Complete => ListingState.Ready,
                    BrowseSourceDisposition.Incomplete => ListingState.Incomplete,
                    BrowseSourceDisposition.Unavailable => ListingState.Unavailable,
                    _ => ListingState.Failed
                };
                this.RaisePropertyChanged(nameof(Candidates));
                this.RaisePropertyChanged(nameof(SelectedCandidate));
                this.RaisePropertyChanged(nameof(ListingStatus));
            });
            }, linked.Token, (error, operationSession, token) =>
            {
                _dispatcher.Post(() =>
                {
                    if (_operations.CanApply(operationSession, token) && IsCurrent(source, generation, selectionGeneration))
                        SetListingState(ListingState.Failed);
                });
            }, () => SetListingState(ListingState.Loading)).ConfigureAwait(false);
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
        if (source is null || lifetime is null || !_candidates.Contains(candidate)) return;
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
                    !IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null) ||
                    !IsCurrentNavigationOwner(linkContext)) return;
                var result = await _browse.OpenAsync(capture.Session!, capture.Session!.Id, source, capture.Scope,
                    candidate, token).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    if (!CanApply(capture, source, generation, selectionGeneration, operationSession, token) ||
                        !IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null) ||
                        !IsCurrentNavigationOwner(linkContext)) return;
                    switch (result.Disposition)
                    {
                        case BrowseSourceDisposition.Complete when result.Document is { } document:
                            if (fromLink && _lastOpenedPath is { } prior && prior == previousDocumentPath && prior != candidate.RelativePath)
                                _backStack.Add(new NavigationReference(source.SourceId, capture.WorkspaceEpoch, capture.SourceEpoch, prior));
                            if (_backStack.Count > 20) _backStack.RemoveAt(0);
                            if (fromBack is not null && _backStack.Count > 0 && _backStack[^1] == fromBack)
                                _backStack.RemoveAt(_backStack.Count - 1);
                            _lastOpenedPath = candidate.RelativePath;
                            _selectedCandidate = candidate;
                            this.RaisePropertyChanged(nameof(SelectedCandidate));
                            _presentDocument(source.SourceId, document);
                            SetLinkContext(new PresentedDocumentLinkContext(capture.Session!.Id, source.SourceId, capture.WorkspaceEpoch,
                                capture.SourceEpoch, candidate.RelativePath, ++_presentationGeneration, _candidates));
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
                        IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null) &&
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
                    IsCurrent(source, generation, selectionGeneration) && IsCurrentOpening(openingGeneration, candidate, fromLink || fromBack is not null) &&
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
            !proposal.Presentation.Candidates.Any(item => ReferenceEquals(item, proposal.Candidate)) || !_candidates.Contains(proposal.Candidate)) return;
        await RunOpenAsync(proposal.Candidate, token, fromLink: true, linkContext: proposal.Presentation).ConfigureAwait(false);
    }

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
            SourcePathRules.SamePath(item.Root, source.Root));

    private bool IsCurrent(SourceGrant source, long listingGeneration, long selectionGeneration) =>
        listingGeneration == _listingGeneration && selectionGeneration == _selectionGeneration && SameSource(_source, source);

    private bool IsCurrentOpening(long openingGeneration, MarkdownDocumentCandidate candidate, bool allowUnselected = false) =>
        openingGeneration == _openingGeneration && (allowUnselected || ReferenceEquals(_selectedCandidate, candidate)) && _candidates.Contains(candidate);

    private bool IsCurrentNavigationOwner(PresentedDocumentLinkContext? owner) => owner is null ||
        ReferenceEquals(owner, _activeLinkContext) && owner.Generation == _presentationGeneration;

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
        _browsePending = false;
        _backStack.Clear();
        _lastOpenedPath = null;
        ClearLinkContext();
        this.RaisePropertyChanged(nameof(CanGoBack));
        List<Exception>? failures = null;
        try { CancelAndDispose(selectionLifetime); } catch (Exception error) { (failures ??= []).Add(error); }
        try { openingCancellation?.Cancel(); } catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }
        if (_listingState == ListingState.Loading) SetListingState(ListingState.Cancelled);
        if (_openingState == OpeningState.Loading) SetOpeningState(OpeningState.Cancelled);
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
        _backStack.Clear();
        _lastOpenedPath = null;
        _selectionLifetime = null;
        _openingCancellation = null;
        _browsePending = false;
        _revokedSourceId = null;
        _candidates = Array.Empty<MarkdownDocumentCandidate>();
        _selectedCandidate = null;
        _listingState = _presentation.CaptureOwner().Resources is null ? ListingState.NoWorkspace : ListingState.NoSource;
        _openingState = OpeningState.Empty;

        List<Exception>? failures = null;
        try { CancelAndDispose(previousSelectionLifetime); } catch (Exception error) { (failures ??= []).Add(error); }
        try { previousOpenCancellation?.Cancel(); } catch (ObjectDisposedException) { }
        catch (Exception error) { (failures ??= []).Add(error); }
        if (previousSource is not null)
        {
            try { _presentDocument(previousSource.SourceId, null); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        Publish(nameof(HasSource), ref failures);
        Publish(nameof(Candidates), ref failures);
        Publish(nameof(CanGoBack), ref failures);
        Publish(nameof(SelectedCandidate), ref failures);
        Publish(nameof(ListingStatus), ref failures);
        Publish(nameof(OpeningStatus), ref failures);
        ThrowObserverFailures(failures, "Source browser workspace reset observers failed.");
    }

    internal void OnSourceRevoked(string sourceId)
    {
        VerifyUiThread();
        if (_source?.SourceId == sourceId) MarkRevoked(sourceId);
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
        _backStack.Clear();
        _lastOpenedPath = null;
        ClearLinkContext();
        _browsePending = false;
        _candidates = Array.Empty<MarkdownDocumentCandidate>();
        _selectedCandidate = null;
        var openingChanged = _openingState != OpeningState.Empty;
        _openingState = OpeningState.Empty;
        _listingState = ListingState.Revoked;
        List<Exception>? failures = null;
        try { CancelAndDispose(selectionLifetime); } catch (Exception error) { (failures ??= []).Add(error); }
        try { openingCancellation?.Cancel(); } catch (ObjectDisposedException) { }
        try { _presentDocument(sourceId, null); } catch (Exception error) { (failures ??= []).Add(error); }
        Publish(nameof(HasSource), ref failures);
        Publish(nameof(Candidates), ref failures);
        Publish(nameof(CanGoBack), ref failures);
        Publish(nameof(SelectedCandidate), ref failures);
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
    }

    private void VerifyUiThread()
    {
        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("Source browser presentation state must be changed on the UI thread.");
    }

    private static bool SameSource(SourceGrant? left, SourceGrant? right) => left is null ? right is null : right is not null &&
        left.IsEnabled == right.IsEnabled && left.SourceId == right.SourceId && SourcePathRules.SamePath(left.Root, right.Root);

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
