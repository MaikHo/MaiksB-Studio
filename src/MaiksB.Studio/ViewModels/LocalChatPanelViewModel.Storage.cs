using System.Reactive;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LocalChatPanelViewModel
{
    private enum StorageAction { Save, Open, Export, Delete }

    private WorkspaceConversation? _confirmation;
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
        "Deleting" when _storage is null => Text("DeleteError"),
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
        using var owner = new CancellationTokenSource();
        _storage = owner;
        bool Current() => ReferenceEquals(_storage, owner) && !owner.IsCancellationRequested &&
            IsEnabled && !IsBusy && HasConversationWorkspace && ReferenceEquals(windowOperations, WindowOperations) &&
            workspace == _workspace && ReferenceEquals(store, _store) && id == _id;
        WorkspaceConversation? snapshot = null;
        string? json = null;
        var status = ConversationOperationStatus.Invalid;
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
                _storageKey = current ? PresentResult(action, status, selected, snapshot, json) : null;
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
