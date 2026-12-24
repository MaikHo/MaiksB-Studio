using System.Reactive;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LocalChatPanelViewModel
{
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
        ResetSnapshot();
        Prompt = Response = string.Empty;
    }

    private void ResetSnapshot()
    {
        _revision++;
        _completed = false;
        InvalidateStorage();
    }

    private void InvalidateStorage()
    {
        _opened = null;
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
        this.RaisePropertyChanged(nameof(HasTranscript));
        this.RaisePropertyChanged(nameof(Transcript));
        this.RaisePropertyChanged(nameof(SaveLabel));
        this.RaisePropertyChanged(nameof(OpenLabel));
        this.RaisePropertyChanged(nameof(IdLabel));
    }

    private async Task PersistAsync(bool save)
    {
        EnsureUiThread();
        if (!(save ? CanSaveConversation : CanOpenConversation)) return;
        var windowOperations = WindowOperations;
        using var admission = windowOperations?.TryBeginShutdownProtectedOperation();
        if (windowOperations is not null && admission is null) return;
        var workspace = _workspace;
        var store = _store!;
        var id = _id;
        using var owner = new CancellationTokenSource();
        _storage = owner;
        bool Current() => !owner.IsCancellationRequested && IsEnabled && !IsBusy && HasConversationWorkspace &&
            workspace == _workspace && ReferenceEquals(store, _store) && id == _id;
        WorkspaceConversation? snapshot = null;
        var status = ConversationOperationStatus.Invalid;
        try
        {
            _opened = null;
            _storageKey = save ? "Saving" : "Opening";
            NotifyStorage();
            if (!Current()) return;
            if (save)
            {
                var result = await _conversations.SaveAsync(workspace, store,
                    [new(ConversationSpeaker.User, Prompt), new(ConversationSpeaker.Assistant, Response)], owner.Token);
                (status, snapshot) = (result.Status, result.Conversation);
            }
            else
            {
                var result = await _conversations.GetAsync(workspace, store, id, owner.Token);
                (status, snapshot) = (result.Status, result.Conversation);
            }
        }
        catch (Exception) { /* Do not expose storage details or assume a failed commit. */ }
        finally
        {
            void Publish()
            {
                if (!ReferenceEquals(_storage, owner)) return;
                var current = Current();
                _storage = null;
                if (!current) _storageKey = null;
                else if (status == ConversationOperationStatus.Completed && snapshot is not null)
                {
                    if (save)
                    {
                        _completed = false;
                        _id = snapshot.Id;
                        _storageKey = "Saved";
                    }
                    else
                    {
                        _opened = snapshot;
                        _storageKey = "Opened";
                    }
                }
                else _storageKey = save ? "SaveError" :
                    status == ConversationOperationStatus.NotFound ? "Missing" : "OpenError";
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
}
