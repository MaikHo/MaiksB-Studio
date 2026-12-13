using System.Collections.ObjectModel;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns the workspace-scoped bookmark list and its explicit, lifecycle-bound commands.</summary>
public sealed class BookmarkViewModel : ReactiveObject, IActivatableViewModel
{
    private enum BookmarkStatus
    {
        NoWorkspace,
        NoOpenedDocument,
        Saved,
        Removed,
        Opened,
        Changed,
        Missing,
        Revoked,
        NotAuthorized,
        Unavailable,
        Cancelled,
        WorkspaceMismatch,
        SaveRejected
    }

    private readonly BookmarkOperations _bookmarks;
    private readonly OpenBookmark _openBookmark;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<BookmarkReference, MarkdownDocument?> _presentDocument;
    private BookmarkReference? _currentReference;
    private BookmarkReference? _selectedBookmark;
    private BookmarkStatus? _status;
    private bool _reloadPending;
    private bool _bookmarkTabVisible;

    internal BookmarkViewModel(BookmarkOperations bookmarks, OpenBookmark openBookmark,
        WorkspacePresentationContext presentation, WorkspaceOperationLifecycle operations,
        IUiDispatcher dispatcher, Action<BookmarkReference, MarkdownDocument?> presentDocument)
    {
        _bookmarks = bookmarks ?? throw new ArgumentNullException(nameof(bookmarks));
        _openBookmark = openBookmark ?? throw new ArgumentNullException(nameof(openBookmark));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _presentDocument = presentDocument ?? throw new ArgumentNullException(nameof(presentDocument));
        _status = BookmarkStatus.NoWorkspace;

        SaveCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(SaveCoreAsync, token,
            (error, session, ct) => SetSafeStatus(BookmarkStatus.SaveRejected, session, ct), () => SetStatus(null)),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.CanSave), (idle, available) => idle && available));
        RefreshCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(RefreshCoreAsync, token,
            (error, session, ct) => SetSafeStatus(BookmarkStatus.Unavailable, session, ct), () =>
            {
                if (_currentReference is not null) SetStatus(null);
            }),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.HasWorkspace), (idle, hasWorkspace) => idle && hasWorkspace));
        OpenCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(OpenCoreAsync, token,
            (error, session, ct) => SetSafeStatus(BookmarkStatus.Unavailable, session, ct), () => SetStatus(null)),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.SelectedBookmark).Select(item => item is not null), (idle, selected) => idle && selected));
        RemoveCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(RemoveCoreAsync, token,
            (error, session, ct) => SetSafeStatus(BookmarkStatus.Unavailable, session, ct), () => SetStatus(null)),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.SelectedBookmark).Select(item => item is not null), (idle, selected) => idle && selected));

        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language).Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(Copy));
                this.RaisePropertyChanged(nameof(BookmarkLabels));
                this.RaisePropertyChanged(nameof(Status));
            }).DisposeWith(disposables);
            _operations.WhenAnyValue(owner => owner.IsBusy).Where(busy => !busy)
                .Subscribe(_ => { if (_bookmarkTabVisible) TryStartPendingReload(); }).DisposeWith(disposables);
        });
    }

    /// <summary>ReactiveUI activation owner for the module's lifecycle subscription.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>The references read from the active workspace database.</summary>
    public ObservableCollection<BookmarkReference> Items { get; } = [];
    /// <summary>Saves the current verified open document reference.</summary>
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    /// <summary>Refreshes references for the currently active workspace.</summary>
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }
    /// <summary>Reopens the selected exact reference through the source-browser use case.</summary>
    public ReactiveCommand<Unit, Unit> OpenCommand { get; }
    /// <summary>Removes the selected reference from the active workspace.</summary>
    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }
    /// <summary>Localized labels and safe outcome messages.</summary>
    public BookmarkCopy Copy => BookmarkCopy.For(_presentation.Language);
    /// <summary>Localized labels for the currently listed references.</summary>
    public string BookmarkLabels => string.Join(Environment.NewLine, Items.Select(BookmarkLabel));
    /// <summary>Whether the current workspace has been explicitly opened.</summary>
    public bool HasWorkspace => _presentation.CaptureOwner().Session is not null;
    /// <summary>Whether a currently opened authorized document can be saved.</summary>
    public bool CanSave => HasWorkspace && _currentReference is not null;
    /// <summary>The safe localized projection of the last typed bookmark outcome.</summary>
    public string Status => _status is { } status ? StatusText(status) : string.Empty;
    /// <summary>The selected saved reference.</summary>
    public BookmarkReference? SelectedBookmark
    {
        get => _selectedBookmark;
        set
        {
            if (_selectedBookmark == value) return;
            this.RaiseAndSetIfChanged(ref _selectedBookmark, value);
        }
    }

    internal void SetCurrentDocument(OpenedSourceDocumentIdentity? identity)
    {
        var owner = _presentation.CaptureOwner();
        _currentReference = BookmarkReference.TryCapture(identity, out var reference) && owner.Session is not null &&
            reference!.WorkspaceId.Value == owner.Session.Id &&
            _presentation.CaptureOpenScope().Any(grant => grant.SourceId == reference.SourceId && grant.IsEnabled)
                ? reference : null;
        if (_currentReference is null)
            SetStatus(owner.Session is null ? BookmarkStatus.NoWorkspace : BookmarkStatus.NoOpenedDocument);
        else SetStatus(null);
        this.RaisePropertyChanged(nameof(CanSave));
    }

    internal BookmarkReference? CaptureCurrentReference()
    {
        var owner = _presentation.CaptureOwner();
        var reference = _currentReference;
        return owner.Session is not null && reference is not null &&
            string.Equals(reference.WorkspaceId.Value, owner.Session.Id, StringComparison.Ordinal) &&
            _presentation.CaptureOpenScope().Any(grant => grant.IsEnabled && grant.SourceId == reference.SourceId)
            ? reference : null;
    }

    internal async Task<OpenBookmarkResult> OpenNoteReferenceAsync(BookmarkReference reference,
        CancellationToken cancellationToken)
    {
        var owner = _presentation.CaptureOwner();
        if (owner.Session is null || owner.Resources is null ||
            !string.Equals(owner.Session.Id, reference.WorkspaceId.Value, StringComparison.Ordinal))
            return new OpenBookmarkResult(OpenBookmarkStatus.WorkspaceMismatch);
        var result = await _openBookmark.ExecuteAsync(owner.Session, owner.Session.Id, reference,
            _presentation.CaptureOpenScope(), cancellationToken).ConfigureAwait(false);
        if (result.Status == OpenBookmarkStatus.Cancelled || cancellationToken.IsCancellationRequested) return result;
        await _dispatcher.InvokeAsync(() =>
        {
            var current = _presentation.CaptureOwner();
            if (!ReferenceEquals(current.Session, owner.Session) || current.WorkspaceEpoch != owner.WorkspaceEpoch) return;
            if (result.Status == OpenBookmarkStatus.Opened && result.Document is { } document)
            {
                _presentDocument(reference, document);
                _currentReference = reference;
            }
            else
            {
                _presentDocument(reference, null);
                if (_currentReference == reference) _currentReference = null;
            }
            this.RaisePropertyChanged(nameof(CanSave));
        }).ConfigureAwait(false);
        return result;
    }

    internal void ApplyWorkspaceAdoption()
    {
        Items.Clear();
        SelectedBookmark = null;
        _currentReference = null;
        SetStatus(BookmarkStatus.NoOpenedDocument);
        this.RaisePropertyChanged(nameof(BookmarkLabels));
        this.RaisePropertyChanged(nameof(CanSave));
        this.RaisePropertyChanged(nameof(HasWorkspace));
        _reloadPending = true;
    }

    internal void SetBookmarkTabVisible(bool visible)
    {
        _bookmarkTabVisible = visible;
        if (visible) TryStartPendingReload();
    }

    private void TryStartPendingReload()
    {
        if (!_reloadPending || !_bookmarkTabVisible || _operations.IsBusy || !_operations.IsActive) return;
        _reloadPending = false;
        RefreshCommand.Execute().Subscribe();
    }

    private async Task SaveCoreAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        var capture = await CaptureAsync();
        if (capture.Session is null || capture.Resources is null || _currentReference is not { } reference ||
            reference.WorkspaceId.Value != capture.Session.Id || !_operations.CanApply(operation, token))
        {
            await SetResultAsync(BookmarkStatus.NoOpenedDocument, capture, operation, token);
            return;
        }
        var workspaceId = WorkspaceId.TryParse(capture.Session.Id, out var parsedWorkspace) ? parsedWorkspace : default;
        if (string.IsNullOrEmpty(workspaceId.Value)) return;
        var result = await _bookmarks.AddAsync(workspaceId, capture.Session, reference, token).ConfigureAwait(false);
        if (token.IsCancellationRequested) return;
        var status = result switch
        {
            BookmarkSaveStatus.Saved => BookmarkStatus.Saved,
            BookmarkSaveStatus.WorkspaceMismatch => BookmarkStatus.WorkspaceMismatch,
            BookmarkSaveStatus.SourceNotAuthorized => BookmarkStatus.NotAuthorized,
            _ => BookmarkStatus.SaveRejected
        };
        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApply(capture, operation, token)) return;
            if (result == BookmarkSaveStatus.SourceNotAuthorized)
                _presentDocument(reference, null);
            SetStatus(status);
        });
        if (result == BookmarkSaveStatus.Saved) await ReadListAsync(capture, operation, token);
    }

    private async Task RefreshCoreAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        var capture = await CaptureAsync();
        if (capture.Session is null || capture.Resources is null || !_operations.CanApply(operation, token)) return;
        await ReadListAsync(capture, operation, token);
    }

    private async Task ReadListAsync(BookmarkCapture capture, WorkspaceOperationSession operation, CancellationToken token)
    {
        if (!WorkspaceId.TryParse(capture.Session!.Id, out var workspaceId)) return;
        var result = await _bookmarks.ListAsync(workspaceId, capture.Session, token).ConfigureAwait(false);
        if (token.IsCancellationRequested) return;
        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApply(capture, operation, token)) return;
            Items.Clear();
            if (result.Status == BookmarkListStatus.Listed)
            {
                foreach (var item in result.Bookmarks) Items.Add(item);
                if (SelectedBookmark is not null && !Items.Contains(SelectedBookmark)) SelectedBookmark = null;
            }
            else SetStatus(BookmarkStatus.WorkspaceMismatch);
            this.RaisePropertyChanged(nameof(BookmarkLabels));
            this.RaisePropertyChanged(nameof(HasWorkspace));
        });
    }

    private async Task OpenCoreAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        var reference = SelectedBookmark;
        if (reference is null) return;
        var capture = await CaptureAsync();
        if (capture.Session is null || capture.Resources is null || !_operations.CanApply(operation, token))
        {
            await SetResultAsync(BookmarkStatus.NoWorkspace, capture, operation, token);
            return;
        }
        var result = await _openBookmark.ExecuteAsync(capture.Session, capture.Session.Id, reference,
            _presentation.CaptureOpenScope(), token).ConfigureAwait(false);
        if (result.Status == OpenBookmarkStatus.Cancelled || token.IsCancellationRequested)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (operation.IsActive && capture.Session is not null && _presentation.IsCurrent(capture.Session, capture.Epoch))
                    SetStatus(BookmarkStatus.Cancelled);
            });
            return;
        }
        if (!_presentation.IsCurrent(capture.Session, capture.Epoch) || !_operations.CanApply(operation, token)) return;
        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApply(capture, operation, token) || SelectedBookmark != reference) return;
            switch (result.Status)
            {
                case OpenBookmarkStatus.Opened when result.Document is { } document:
                    _presentDocument(reference, document);
                    _currentReference = reference;
                    this.RaisePropertyChanged(nameof(CanSave));
                    SetStatus(BookmarkStatus.Opened);
                    break;
                case OpenBookmarkStatus.Changed: _presentDocument(reference, null); SetStatus(BookmarkStatus.Changed); break;
                case OpenBookmarkStatus.Missing: _presentDocument(reference, null); SetStatus(BookmarkStatus.Missing); break;
                case OpenBookmarkStatus.Revoked: _presentDocument(reference, null); SetStatus(BookmarkStatus.Revoked); break;
                case OpenBookmarkStatus.NotAuthorized: _presentDocument(reference, null); SetStatus(BookmarkStatus.NotAuthorized); break;
                case OpenBookmarkStatus.WorkspaceMismatch: _presentDocument(reference, null); SetStatus(BookmarkStatus.WorkspaceMismatch); break;
                case OpenBookmarkStatus.Cancelled: SetStatus(BookmarkStatus.Cancelled); break;
                default: _presentDocument(reference, null); SetStatus(BookmarkStatus.Unavailable); break;
            }
        });
    }

    private async Task RemoveCoreAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        var reference = SelectedBookmark;
        if (reference is null) return;
        var capture = await CaptureAsync();
        if (capture.Session is null || capture.Resources is null || !_operations.CanApply(operation, token)) return;
        if (!WorkspaceId.TryParse(capture.Session.Id, out var workspaceId)) return;
        var result = await _bookmarks.RemoveAsync(workspaceId, capture.Session,
            reference.SourceId, reference.RelativePath, token).ConfigureAwait(false);
        if (token.IsCancellationRequested) return;
        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApply(capture, operation, token) || SelectedBookmark != reference) return;
            SetStatus(result == BookmarkRemoveStatus.Removed ? BookmarkStatus.Removed : BookmarkStatus.Unavailable);
        });
        if (result == BookmarkRemoveStatus.Removed) await ReadListAsync(capture, operation, token);
    }

    private async Task<BookmarkCapture> CaptureAsync() => await _dispatcher.InvokeAsync(() =>
    {
        var owner = _presentation.CaptureOwner();
        return new BookmarkCapture(owner.Session, owner.Resources, owner.WorkspaceEpoch);
    });

    private bool CanApply(BookmarkCapture capture, WorkspaceOperationSession operation, CancellationToken token) =>
        _operations.CanApply(operation, token) && capture.Session is not null && capture.Resources is not null &&
        _presentation.IsCurrent(capture.Session, capture.Epoch) && ReferenceEquals(capture.Resources.Session, capture.Session);

    private async Task SetResultAsync(BookmarkStatus status, BookmarkCapture capture,
        WorkspaceOperationSession operation, CancellationToken token) => await _dispatcher.InvokeAsync(() =>
    {
        if (capture.Session is null || _operations.CanApply(operation, token)) SetStatus(status);
    });

    private void SetSafeStatus(BookmarkStatus status, WorkspaceOperationSession operation, CancellationToken token) =>
        _dispatcher.Post(() => { if (_operations.CanApply(operation, token)) SetStatus(status); });

    private void SetStatus(BookmarkStatus? status)
    {
        if (_status == status) return;
        _status = status;
        this.RaisePropertyChanged(nameof(Status));
    }

    private string StatusText(BookmarkStatus status) => status switch
    {
        BookmarkStatus.NoWorkspace => Copy.NoWorkspace,
        BookmarkStatus.NoOpenedDocument => Copy.NoOpenedDocument,
        BookmarkStatus.Saved => Copy.Saved,
        BookmarkStatus.Removed => Copy.Removed,
        BookmarkStatus.Opened => Copy.Opened,
        BookmarkStatus.Changed => Copy.Changed,
        BookmarkStatus.Missing => Copy.Missing,
        BookmarkStatus.Revoked => Copy.Revoked,
        BookmarkStatus.NotAuthorized => Copy.NotAuthorized,
        BookmarkStatus.Cancelled => Copy.Cancelled,
        BookmarkStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
        BookmarkStatus.SaveRejected => Copy.SaveRejected,
        _ => Copy.Unavailable
    };

    /// <summary>Builds a display label from source identity and the safe relative reference.</summary>
    public string BookmarkLabel(BookmarkReference reference) =>
        $"{reference.SourceId[..Math.Min(8, reference.SourceId.Length)]} · {reference.RelativePath}";

    private sealed record BookmarkCapture(IWorkspaceSession? Session, IWorkspaceResources? Resources, int Epoch);
}
