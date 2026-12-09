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
    private readonly BookmarkOperations _bookmarks;
    private readonly OpenBookmark _openBookmark;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<BookmarkReference, MarkdownDocument?> _presentDocument;
    private BookmarkReference? _currentReference;
    private BookmarkReference? _selectedBookmark;
    private string _status = string.Empty;
    private bool _reloadPending;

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
        _lastStatusCode = "no-workspace";
        _status = Copy.NoWorkspace;

        SaveCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(SaveCoreAsync, token,
            (error, session, ct) => SetSafeStatus(Copy.SaveRejected, session, ct), () => Status = string.Empty),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.CanSave), (idle, available) => idle && available));
        RefreshCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(RefreshCoreAsync, token,
            (error, session, ct) => SetSafeStatus(Copy.Unavailable, session, ct), () =>
            {
                if (_currentReference is not null) Status = string.Empty;
            }),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.HasWorkspace), (idle, hasWorkspace) => idle && hasWorkspace));
        OpenCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(OpenCoreAsync, token,
            (error, session, ct) => SetSafeStatus(Copy.Unavailable, session, ct), () => Status = string.Empty),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.SelectedBookmark).Select(item => item is not null), (idle, selected) => idle && selected));
        RemoveCommand = ReactiveCommand.CreateFromTask(token => _operations.RunAsync(RemoveCoreAsync, token,
            (error, session, ct) => SetSafeStatus(Copy.Unavailable, session, ct), () => Status = string.Empty),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.SelectedBookmark).Select(item => item is not null), (idle, selected) => idle && selected));

        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language).Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(Copy));
                this.RaisePropertyChanged(nameof(BookmarkLabels));
                if (!string.IsNullOrEmpty(Status)) Status = StatusForCurrentCode(_lastStatusCode);
            }).DisposeWith(disposables);
            _operations.WhenAnyValue(owner => owner.IsBusy).Where(busy => !busy)
                .Subscribe(_ => TryStartPendingReload()).DisposeWith(disposables);
        });
    }

    private string? _lastStatusCode;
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
    /// <summary>Last typed operation result projected to safe localized text.</summary>
    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }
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
            SetStatus(owner.Session is null ? Copy.NoWorkspace : Copy.NoOpenedDocument,
                owner.Session is null ? "no-workspace" : "no-document");
        else SetStatus(string.Empty, null);
        this.RaisePropertyChanged(nameof(CanSave));
    }

    internal void ApplyWorkspaceAdoption()
    {
        Items.Clear();
        SelectedBookmark = null;
        _currentReference = null;
        SetStatus(Copy.NoOpenedDocument, "no-document");
        this.RaisePropertyChanged(nameof(BookmarkLabels));
        this.RaisePropertyChanged(nameof(CanSave));
        this.RaisePropertyChanged(nameof(HasWorkspace));
        _reloadPending = true;
        TryStartPendingReload();
    }

    private void TryStartPendingReload()
    {
        if (!_reloadPending || _operations.IsBusy || !_operations.IsActive) return;
        _reloadPending = false;
        RefreshCommand.Execute().Subscribe();
    }

    private async Task SaveCoreAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        var capture = await CaptureAsync();
        if (capture.Session is null || capture.Resources is null || _currentReference is not { } reference ||
            reference.WorkspaceId.Value != capture.Session.Id || !_operations.CanApply(operation, token))
        {
            await SetResultAsync(Copy.NoOpenedDocument, "no-document", capture, operation, token);
            return;
        }
        var workspaceId = WorkspaceId.TryParse(capture.Session.Id, out var parsedWorkspace) ? parsedWorkspace : default;
        if (string.IsNullOrEmpty(workspaceId.Value)) return;
        var result = await _bookmarks.AddAsync(workspaceId, capture.Session, reference, token).ConfigureAwait(false);
        if (token.IsCancellationRequested) return;
        var status = result switch
        {
            BookmarkSaveStatus.Saved => Copy.Saved,
            BookmarkSaveStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
            _ => Copy.SaveRejected
        };
        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApply(capture, operation, token)) return;
            SetStatus(status, result.ToString());
            if (result == BookmarkSaveStatus.SourceNotAuthorized)
                _presentDocument(reference, null);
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
            else SetStatus(Copy.WorkspaceMismatch, result.Status.ToString());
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
            await SetResultAsync(Copy.NoWorkspace, "no-workspace", capture, operation, token);
            return;
        }
        var result = await _openBookmark.ExecuteAsync(capture.Session, capture.Session.Id, reference,
            _presentation.CaptureOpenScope(), token).ConfigureAwait(false);
        if (result.Status == OpenBookmarkStatus.Cancelled || token.IsCancellationRequested)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (operation.IsActive && capture.Session is not null && _presentation.IsCurrent(capture.Session, capture.Epoch))
                    SetStatus(Copy.Cancelled, OpenBookmarkStatus.Cancelled.ToString());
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
                    SetStatus(Copy.Opened, result.Status.ToString());
                    break;
                case OpenBookmarkStatus.Changed: _presentDocument(reference, null); SetStatus(Copy.Changed, result.Status.ToString()); break;
                case OpenBookmarkStatus.Missing: _presentDocument(reference, null); SetStatus(Copy.Missing, result.Status.ToString()); break;
                case OpenBookmarkStatus.Revoked: _presentDocument(reference, null); SetStatus(Copy.Revoked, result.Status.ToString()); break;
                case OpenBookmarkStatus.NotAuthorized: _presentDocument(reference, null); SetStatus(Copy.NotAuthorized, result.Status.ToString()); break;
                case OpenBookmarkStatus.WorkspaceMismatch: _presentDocument(reference, null); SetStatus(Copy.WorkspaceMismatch, result.Status.ToString()); break;
                case OpenBookmarkStatus.Cancelled: SetStatus(Copy.Cancelled, result.Status.ToString()); break;
                default: _presentDocument(reference, null); SetStatus(Copy.Unavailable, result.Status.ToString()); break;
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
            SetStatus(result == BookmarkRemoveStatus.Removed ? Copy.Removed : Copy.Unavailable, result.ToString());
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

    private async Task SetResultAsync(string message, string code, BookmarkCapture capture,
        WorkspaceOperationSession operation, CancellationToken token) => await _dispatcher.InvokeAsync(() =>
    {
        if (capture.Session is null || _operations.CanApply(operation, token)) SetStatus(message, code);
    });

    private void SetSafeStatus(string message, WorkspaceOperationSession operation, CancellationToken token) =>
        _dispatcher.Post(() => { if (_operations.CanApply(operation, token)) SetStatus(message, "unavailable"); });

    private void SetStatus(string value, string? code)
    {
        _lastStatusCode = code;
        Status = value;
    }

    private string StatusForCurrentCode(string? code) => code switch
    {
        "Saved" => Copy.Saved,
        "Removed" => Copy.Removed,
        nameof(OpenBookmarkStatus.Opened) => Copy.Opened,
        nameof(OpenBookmarkStatus.Changed) => Copy.Changed,
        nameof(OpenBookmarkStatus.Missing) => Copy.Missing,
        nameof(OpenBookmarkStatus.Revoked) => Copy.Revoked,
        nameof(OpenBookmarkStatus.NotAuthorized) => Copy.NotAuthorized,
        nameof(OpenBookmarkStatus.Cancelled) => Copy.Cancelled,
        nameof(OpenBookmarkStatus.WorkspaceMismatch) => Copy.WorkspaceMismatch,
        "no-workspace" => Copy.NoWorkspace,
        "no-document" => Copy.NoOpenedDocument,
        _ => Copy.Unavailable
    };

    /// <summary>Builds a display label from source identity and the safe relative reference.</summary>
    public string BookmarkLabel(BookmarkReference reference) =>
        $"{reference.SourceId[..Math.Min(8, reference.SourceId.Length)]} · {reference.RelativePath}";

    private sealed record BookmarkCapture(IWorkspaceSession? Session, IWorkspaceResources? Resources, int Epoch);
}
