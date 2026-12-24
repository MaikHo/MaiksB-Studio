using System.Reactive;
using System.Reactive.Linq;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LocalChatPanelViewModel
{
    private enum StorageAction { Save, Open, Export, ExportFile, Delete, ListFirst, ListNext }

    private WorkspaceConversation? _confirmation;
    private IReadOnlyList<ConversationHistoryRow> _history = Array.Empty<ConversationHistoryRow>();
    private string? _historyCursor;
    private string? _json;
    private readonly ConversationOperations _conversations = new();
    private WorkspaceId _workspace;
    private IWorkspaceConversationStore? _store;
    private volatile CancellationTokenSource? _storage;
    private WorkspaceConversation? _opened;
    private string _id = string.Empty;
    private string? _storageKey;
    private bool _completed;
    private long _revision, _sendRevision;

    /// <summary>The host must rebind on every workspace or capability change, including retirement.</summary>
    public void BindConversationWorkspace(WorkspaceId workspace, IWorkspaceConversationStore? store)
    {
        EnsureUiThread();
        if (IsDisposed) return;
        _store = null;
        InvalidateActiveOperation();
        ClearWorkspaceContent();
        _workspace = workspace;
        _store = store;
        NotifyStorage();
    }

    /// <summary>Whether the host supplied a matching capability.</summary>
    public bool HasConversationWorkspace => _store is not null && WorkspaceId.TryParse(_workspace.Value, out _) &&
        _workspace.Value == _store.WorkspaceId && !IsDisposed;
    /// <summary>True while an explicit conversation operation owns the storage slot.</summary>
    public bool IsStorageOperationPending => _storage is not null;
    private bool Available => HasConversationWorkspace && IsEnabled && !IsBusy && _storage is null;
    /// <summary>Only the unchanged, completed exchange may be saved.</summary>
    public bool CanSaveConversation => Available && _completed;
    /// <summary>Requires a canonical ID from an explicit save.</summary>
    public bool CanOpenConversation => Available && Guid.TryParseExact(_id, "N", out var id) && id.ToString("N") == _id;
    private bool MatchesSelection => Available && _opened is not null &&
        _opened.Id == _id && _opened.WorkspaceId == _workspace.Value;
    /// <summary>Only the currently displayed snapshot can be exported or proposed for deletion.</summary>
    public bool CanUseSnapshot => MatchesSelection && !IsConfirmingDelete;
    /// <summary>Whether a separate confirmation is visible.</summary>
    public bool IsConfirmingDelete => _confirmation is not null;
    /// <summary>Only the exact proposed snapshot can be confirmed.</summary>
    public bool CanConfirmDelete => MatchesSelection && ReferenceEquals(_confirmation, _opened);
    /// <summary>Explicitly retrieve the validated JSON.</summary>
    public ReactiveCommand<Unit, Unit> ExportConversationCommand { get; }
    /// <summary>Only a selected snapshot and a matching native-window file capability enable this action.</summary>
    public bool CanExportFile => CanUseSnapshot && _store is IWorkspaceConversationFileExportStore
        && WindowOperations?.CurrentSession?.IsActive == true;
    /// <summary>Explicitly select and publish a new file without overwriting an existing file.</summary>
    public ReactiveCommand<Unit, Unit> ExportConversationFileCommand { get; }
    /// <summary>Localized action for publishing an explicit conversation file.</summary>
    public string ExportFileLabel => Text("ExportFile");
    /// <summary>Native path selection owned by the shared window lifecycle.</summary>
    public Interaction<ConversationFilePickerRequest, FolderPickerOperation> PickConversationFile { get; } = new();
    /// <summary>Whether the explicitly bound store supports a saved-conversation list.</summary>
    public bool HasConversationList => HasConversationWorkspace &&
        _store is IWorkspaceConversationListStore list &&
        string.Equals(list.WorkspaceId, _workspace.Value, StringComparison.Ordinal);

    /// <summary>Whether a page can be requested; never triggers an automatic read.</summary>
    public bool CanListConversations => Available && HasConversationList && !IsConfirmingDelete;
    /// <summary>Whether a subsequent bounded page is available.</summary>
    public bool CanListNext => CanListConversations && _historyCursor is not null;
    /// <summary>Only validated ID/time/count metadata from the last explicit page.</summary>
    public IReadOnlyList<ConversationHistoryRow> ConversationHistory => _history;
    /// <summary>Selection merely fills the existing conversation ID. Opening remains explicit.</summary>
    public ConversationHistoryRow? SelectedConversationHistory
    {
        get => _history.FirstOrDefault(row => string.Equals(row.Id, _id, StringComparison.Ordinal));
        set
        {
            EnsureUiThread();
            if (value is not null && CanListConversations && _history.Contains(value))
                ConversationId = value.Id;
        }
    }
    /// <summary>Starts a first page of saved conversations.</summary>
    public ReactiveCommand<Unit, Unit> ListConversationsCommand { get; }
    /// <summary>Starts the next page in stable ID order.</summary>
    public ReactiveCommand<Unit, Unit> ListNextConversationsCommand { get; }
    /// <summary>Localized labels for the list and its ordering.</summary>
    public string ListHistoryLabel => Text("ListHistory");
    /// <summary>Localized label for the following page.</summary>
    public string ListNextLabel => Text("ListNext");
    /// <summary>Localized explanation of metadata-only paging.</summary>
    public string ListHistoryNotice => Text("ListNotice");

    /// <summary>Present the confirmation without writing to storage.</summary>
    public ReactiveCommand<Unit, Unit> RequestDeleteCommand { get; }
    /// <summary>Delete the exact confirmed snapshot.</summary>
    public ReactiveCommand<Unit, Unit> ConfirmDeleteCommand { get; }
    /// <summary>Withdraw a delete request.</summary>
    public ReactiveCommand<Unit, Unit> CancelDeleteCommand { get; }
    /// <summary>Validated JSON for manual selection and copying.</summary>
    public string ExportJson => _json ?? string.Empty;
    /// <summary>Whether the JSON field is populated.</summary>
    public bool HasExport => _json is not null;
    /// <summary>Localized actions for the displayed conversation.</summary>
    public SnapshotLabels SnapshotCopy => new(Text("Export"), Text("JsonLabel"), Text("Delete"),
        Text("DeleteQuestion"), Text("ConfirmDelete"), Text("Keep"));

    private void RequestDelete()
    {
        EnsureUiThread();
        if (!CanUseSnapshot) return;
        _confirmation = _opened;
        NotifyStorage();
    }

    private void CancelDelete()
    {
        EnsureUiThread();
        _confirmation = null;
        NotifyStorage();
    }

    /// <summary>Explicit local save.</summary>
    public ReactiveCommand<Unit, Unit> SaveConversationCommand { get; }
    /// <summary>Explicit local lookup.</summary>
    public ReactiveCommand<Unit, Unit> OpenConversationCommand { get; }
    /// <summary>Opaque ID, selectable for copying or replacement.</summary>
    public string ConversationId
    {
        get => _id;
        set
        {
            EnsureUiThread();
            if (_id == value) return;
            _id = value;
            InvalidateStorage();
        }
    }

    /// <summary>Localized save action.</summary>
    public string SaveLabel => Text("Save");
    /// <summary>Localized open action.</summary>
    public string OpenLabel => Text("Open");
    /// <summary>Localized ID field.</summary>
    public string IdLabel => Text("Id");
    /// <summary>Safe operation result.</summary>
    public string StorageStatus => _storageKey switch
    {
        null => string.Empty,
        "Saving" when _storage is null => Text("SaveError"),
        "Exporting" when _storage is null => Text("ExportError"),
        "ExportingFile" when _storage is null => Text("ExportFileError"),
        "Deleting" when _storage is null => Text("DeleteError"),
        "HistoryLoading" when _storage is null => Text("HistoryUnavailable"),
        "Opening" when _storage is null => Text("OpenError"),
        _ => Text(_storageKey)
    };
    /// <summary>Whether a validated snapshot is displayed.</summary>
    public bool HasTranscript => _opened is not null;
    /// <summary>Read-only plain text, separate from the provider prompt.</summary>
    public string Transcript => _opened is null ? string.Empty : string.Join("\n\n",
        _opened.Messages.Select(m => $"{Text(m.Speaker.ToString())}\n{m.Content}"));

    private void ClearWorkspaceContent()
    {
        _id = string.Empty;
        ClearHistory();
        ClearSelectedContext();
        ResetSnapshot();
        Prompt = Response = string.Empty;
    }

    private void ResetSnapshot()
    {
        _revision++;
        _completed = false;
        if (HasContextReferences) { Response = string.Empty; ClearContextResult(); }
        InvalidateStorage();
    }

    private void ClearHistory()
    {
        _history = Array.Empty<ConversationHistoryRow>();
        _historyCursor = null;
    }

    private void ClearSelection()
    {
        _confirmation = null;
        _opened = null;
        _json = null;
    }

    private void InvalidateStorage()
    {
        ClearSelection();
        _storageKey = null;
        try { _storage?.Cancel(); }
        catch (ObjectDisposedException) { /* A failed dispatcher handoff released the owner concurrently. */ }
        catch (AggregateException) { /* Cancellation callbacks cannot restore an invalidated selection. */ }
        NotifyStorage();
    }

    private void NotifyStorage()
    {
        this.RaisePropertyChanged(nameof(IsStorageOperationPending));
        this.RaisePropertyChanged(nameof(CanEditManualModel));
        this.RaisePropertyChanged(nameof(HasConversationWorkspace));
        this.RaisePropertyChanged(nameof(CanSaveConversation));
        this.RaisePropertyChanged(nameof(CanOpenConversation));
        this.RaisePropertyChanged(nameof(ConversationId));
        this.RaisePropertyChanged(nameof(StorageStatus));
        this.RaisePropertyChanged(nameof(CanUseSnapshot));
        this.RaisePropertyChanged(nameof(CanExportFile));
        this.RaisePropertyChanged(nameof(HasConversationList));
        this.RaisePropertyChanged(nameof(CanListConversations));
        this.RaisePropertyChanged(nameof(CanListNext));
        this.RaisePropertyChanged(nameof(ConversationHistory));
        this.RaisePropertyChanged(nameof(SelectedConversationHistory));
        this.RaisePropertyChanged(nameof(ListHistoryLabel));
        this.RaisePropertyChanged(nameof(ListNextLabel));
        this.RaisePropertyChanged(nameof(ListHistoryNotice));
        this.RaisePropertyChanged(nameof(ExportFileLabel));
        this.RaisePropertyChanged(nameof(CanConfirmDelete));
        this.RaisePropertyChanged(nameof(IsConfirmingDelete));
        this.RaisePropertyChanged(nameof(SnapshotCopy));
        this.RaisePropertyChanged(nameof(ExportJson));
        this.RaisePropertyChanged(nameof(HasExport));
        this.RaisePropertyChanged(nameof(HasTranscript));
        this.RaisePropertyChanged(nameof(Transcript));
        this.RaisePropertyChanged(nameof(SaveLabel));
        this.RaisePropertyChanged(nameof(OpenLabel));
        this.RaisePropertyChanged(nameof(IdLabel));
    }

    private async Task PersistAsync(StorageAction action)
    {
        EnsureUiThread();
        var allowed = action switch
        {
            StorageAction.Save => CanSaveConversation,
            StorageAction.Open => CanOpenConversation,
            StorageAction.Export => CanUseSnapshot,
            StorageAction.ExportFile => CanExportFile,
            StorageAction.ListFirst => CanListConversations,
            StorageAction.ListNext => CanListNext,
            StorageAction.Delete => CanConfirmDelete,
            _ => false
        };
        if (!allowed) return;
        var windowOperations = WindowOperations;
        using var admission = windowOperations?.TryBeginShutdownProtectedOperation();
        if (windowOperations is not null && admission is null) return;

        var workspace = _workspace;
        var store = _store!;
        var id = _id;
        var selected = _opened;
        var previousJson = _json;
        var session = windowOperations?.CurrentSession;
        using var owner = new CancellationTokenSource();
        _storage = owner;
        bool Current() => ReferenceEquals(_storage, owner) && !owner.IsCancellationRequested &&
            IsEnabled && !IsBusy && HasConversationWorkspace && ReferenceEquals(windowOperations, WindowOperations) &&
            workspace == _workspace && ReferenceEquals(store, _store) && id == _id &&
            (action != StorageAction.ExportFile || windowOperations?.CanApply(session, owner.Token) == true);
        WorkspaceConversation? snapshot = null;
        string? json = null;
        var status = ConversationOperationStatus.Invalid;
        var fileStatus = ConversationFileExportStatus.Failed;
        ConversationListPage? page = null;
        var afterId = action == StorageAction.ListNext ? _historyCursor : null;
        try
        {
            // Consume the confirmation before notifying observers. Invalidation cancels this
            // owner even when the user returns to the same ID or workspace during I/O.
            ClearSelection();
            _storageKey = action switch
            {
                StorageAction.Save => "Saving",
                StorageAction.Open => "Opening",
                StorageAction.Export => "Exporting",
                StorageAction.ExportFile => "ExportingFile",
                StorageAction.ListFirst or StorageAction.ListNext => "HistoryLoading",
                _ => "Deleting"
            };
            NotifyStorage();
            if (!Current()) return;
            switch (action)
            {
                case StorageAction.Save:
                    (status, snapshot) = await _conversations.SaveAsync(workspace, store,
                        [new(ConversationSpeaker.User, Prompt), new(ConversationSpeaker.Assistant, Response)], owner.Token);
                    break;
                case StorageAction.Open:
                    (status, snapshot) = await _conversations.GetAsync(workspace, store, id, owner.Token);
                    break;
                case StorageAction.Export:
                    (status, json) = await _conversations.ExportJsonAsync(workspace, store, id, owner.Token);
                    if (status == ConversationOperationStatus.Completed && json != selected!.ToStorageJson())
                        status = ConversationOperationStatus.Conflict;
                    break;
                case StorageAction.ListFirst:
                case StorageAction.ListNext:
                    if (store is IWorkspaceConversationListStore list)
                        page = await new ListWorkspaceConversations().ExecuteAsync(workspace, list, afterId, owner.Token);
                    break;
                case StorageAction.ExportFile:
                    if (windowOperations is null || session is null ||
                        store is not IWorkspaceConversationFileExportStore fileStore) break;
                    using (var fileLifetime = CancellationTokenSource.CreateLinkedTokenSource(owner.Token, session.Token))
                    {
                        var token = fileLifetime.Token;
                        var destination = await windowOperations.PickFolderAsync(
                            async () => await PickConversationFile.Handle(
                                new ConversationFilePickerRequest(Text("ExportFileTitle"), token)),
                            token, session.Token);
                        if (!await _dispatcher.InvokeAsync(() => Current() &&
                            windowOperations.CanApply(session, token))) return;
                        fileStatus = destination is null ? ConversationFileExportStatus.Cancelled :
                            await new ExportWorkspaceConversationFile().ExecuteAsync(workspace, fileStore,
                                selected!, destination, token);
                    }
                    break;
                case StorageAction.Delete:
                    status = await _conversations.DeleteAsync(workspace, store, selected!, owner.Token);
                    break;
            }
        }
        catch (Exception) { status = ConversationOperationStatus.Invalid; }
        finally
        {
            void Publish()
            {
                if (!ReferenceEquals(_storage, owner)) return;
                var current = Current();
                _storage = null;
                _storageKey = !current ? null : action switch
                {
                    StorageAction.ExportFile => PresentFileResult(fileStatus, selected!, previousJson),
                    StorageAction.ListFirst or StorageAction.ListNext => PresentListResult(page, selected, previousJson),
                    _ => PresentResult(action, status, selected, snapshot, json)
                };
                NotifyStorage();
            }

            try { await _dispatcher.InvokeAsync(Publish); }
            catch (Exception)
            {
                // A lost handoff must never leave a disposed owner installed. Only refresh
                // live state on retry, never replay a snapshot or infer a failed commit.
                if (ReferenceEquals(Interlocked.CompareExchange(ref _storage, null, owner), owner))
                {
                    if (_dispatcher.CheckAccess()) NotifyStorage();
                    else
                    {
                        try { _dispatcher.Post(NotifyStorage); }
                        catch (Exception) { /* Reactivation also refreshes the storage bindings. */ }
                    }
                }
            }
        }
    }

    private string PresentListResult(ConversationListPage? page, WorkspaceConversation? selected, string? json)
    {
        // Listing never changes the explicitly opened snapshot.
        _opened = selected;
        _json = json;
        if (page?.Status != ConversationListStatus.Completed)
        {
            ClearHistory();
            return "HistoryUnavailable";
        }
        _history = Array.AsReadOnly(page.Entries.Select(entry => new ConversationHistoryRow(entry.Id,
            entry.CreatedAtUtc, entry.MessageCount)).ToArray());
        _historyCursor = page.NextCursor;
        return _history.Count == 0 ? "HistoryEmpty" : "HistoryReady";
    }

    private string PresentFileResult(ConversationFileExportStatus status, WorkspaceConversation selected, string? json)
    {
        if (status is ConversationFileExportStatus.Exported or ConversationFileExportStatus.DestinationExists
            or ConversationFileExportStatus.DestinationNotAllowed or ConversationFileExportStatus.Cancelled)
        {
            _opened = selected;
            _json = json;
        }
        return status switch
        {
            ConversationFileExportStatus.Exported => "FileExported",
            ConversationFileExportStatus.Cancelled => "FileCancelled",
            ConversationFileExportStatus.DestinationExists => "FileExists",
            ConversationFileExportStatus.DestinationNotAllowed => "FileForbidden",
            ConversationFileExportStatus.NotFound => "Missing",
            ConversationFileExportStatus.Conflict => "Changed",
            _ => "ExportFileError"
        };
    }

    private string PresentResult(StorageAction action, ConversationOperationStatus status,
        WorkspaceConversation? selected, WorkspaceConversation? snapshot, string? json)
    {
        if (status == ConversationOperationStatus.NotFound) return "Missing";
        if (status == ConversationOperationStatus.Conflict && action is StorageAction.Delete or StorageAction.Export)
            return "Changed";
        if (status == ConversationOperationStatus.Completed)
        {
            switch (action)
            {
                case StorageAction.Save when snapshot is not null:
                    _completed = false;
                    ClearHistory();
                    _id = snapshot.Id;
                    return "Saved";
                case StorageAction.Open when snapshot is not null:
                    _opened = snapshot;
                    return "Opened";
                case StorageAction.Export when json is not null:
                    _opened = selected;
                    _json = json;
                    return "Exported";
                case StorageAction.Delete:
                    ClearHistory();
                    _id = string.Empty;
                    return "Deleted";
            }
        }
        return action switch
        {
            StorageAction.Save => "SaveError",
            StorageAction.Open => "OpenError",
            StorageAction.Export => "ExportError",
            _ => "DeleteError"
        };
    }
}

/// <summary>Localized conversation actions and confirmation text.</summary>
public sealed record SnapshotLabels(string Export, string JsonLabel, string Delete,
    string DeleteQuestion, string ConfirmDelete, string Keep);

/// <summary>Localized request and cancellation for one explicit conversation file picker.</summary>
public sealed record ConversationFilePickerRequest(string Title, CancellationToken CancellationToken);

/// <summary>Metadata shown without reading conversation text into the presentation list.</summary>
public sealed record ConversationHistoryRow(string Id, DateTimeOffset CreatedAtUtc, int MessageCount)
{
    /// <summary>Locale-independent UTC timestamp for an unambiguous date in either UI language.</summary>
    public string UtcDisplay => CreatedAtUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'",
        System.Globalization.CultureInfo.InvariantCulture);
}
