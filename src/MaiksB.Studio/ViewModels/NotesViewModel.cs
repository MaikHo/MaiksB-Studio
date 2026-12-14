using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Language-neutral presentation outcomes for the isolated notes module.</summary>
public enum NotesPresentationState
{
    /// <summary>No workspace is currently published.</summary>
    NoWorkspace,
    /// <summary>The active workspace contains no notes.</summary>
    Empty,
    /// <summary>The active workspace is ready for note selection.</summary>
    Ready,
    /// <summary>A new unsaved note is being edited.</summary>
    Draft,
    /// <summary>A note was created.</summary>
    Created,
    /// <summary>A note was updated.</summary>
    Updated,
    /// <summary>A note was removed.</summary>
    Removed,
    /// <summary>A saved note was exported to the explicitly selected destination.</summary>
    Exported,
    /// <summary>The selected destination already existed and was left unchanged.</summary>
    ExportDestinationExists,
    /// <summary>The selected destination is inside managed data or a known source root.</summary>
    ExportDestinationNotAllowed,
    /// <summary>The user dismissed the destination picker before export began.</summary>
    ExportCancelled,
    /// <summary>The note could not be exported safely.</summary>
    ExportFailed,
    /// <summary>The selected note no longer matches the saved revision.</summary>
    Conflict,
    /// <summary>Local editor text is pending an explicit save or discard.</summary>
    UnsavedChanges,
    /// <summary>The note text did not satisfy the model's validation.</summary>
    InputRejected,
    /// <summary>The presentation's captured workspace does not match its note store.</summary>
    WorkspaceMismatch,
    /// <summary>The expected workspace persistence operation was unavailable.</summary>
    Unavailable,
    /// <summary>An unexpected operation failure occurred.</summary>
    UnexpectedFailure
}

/// <summary>Independent result of refreshing the visible notes list.</summary>
public enum NotesListRefreshState
{
    /// <summary>No list read has completed yet.</summary>
    NotLoaded,
    /// <summary>A list read is in progress.</summary>
    Loading,
    /// <summary>The list reflects the latest completed read.</summary>
    Current,
    /// <summary>The saved note outcome is known, but the list read failed.</summary>
    Unavailable,
    /// <summary>The saved note outcome is known, but the list read was cancelled.</summary>
    Cancelled
}

/// <summary>Title and cancellation context for the explicit Markdown destination picker.</summary>
public sealed record NotesExportPickerRequest(string Title, CancellationToken CancellationToken);

/// <summary>Owns note selection and editing while binding every operation to the current workspace epoch.</summary>
public sealed class NotesViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly NoteOperations _noteOperations;
    private readonly ExportWorkspaceNoteMarkdown _exportNote = new();
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private readonly BookmarkViewModel? _bookmarks;
    private WorkspaceNote? _selectedNote;
    private string _editorText = string.Empty;
    private NotesPresentationState _state = NotesPresentationState.NoWorkspace;
    private bool _isDraft;
    private bool _workspaceSwitchBlocked;
    private bool _preservingSelectionDuringListUpdate;
    private bool _preservingEditorDuringListUpdate;
    private NotesListRefreshState _listRefreshState = NotesListRefreshState.NotLoaded;

    /// <summary>Creates this module over the shared workspace owner and window operation lifecycle.</summary>
    internal NotesViewModel(NoteOperations noteOperations, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, IUiDispatcher dispatcher, BookmarkViewModel? bookmarks = null)
    {
        _noteOperations = noteOperations ?? throw new ArgumentNullException(nameof(noteOperations));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _bookmarks = bookmarks;

        var idle = _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy);
        RefreshCommand = ReactiveCommand.CreateFromTask(token => RunRefreshAsync(token),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.HasWorkspace), (isIdle, hasWorkspace) => isIdle && hasWorkspace));
        NewNoteCommand = ReactiveCommand.Create(BeginNewNote,
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanBeginNew), (isIdle, canBegin) => isIdle && canBegin));
        SaveCommand = ReactiveCommand.CreateFromTask(token => RunSaveAsync(token),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanSave), (isIdle, canSave) => isIdle && canSave));
        RemoveCommand = ReactiveCommand.CreateFromTask(token => RunRemoveAsync(token),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanRemove), (isIdle, canRemove) => isIdle && canRemove));
        ExportCommand = ReactiveCommand.CreateFromTask(token => RunExportAsync(token),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanRemove),
                (isIdle, hasExportableSavedNote) => isIdle && hasExportableSavedNote));
        DiscardCommand = ReactiveCommand.Create(DiscardChanges,
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanDiscard), (isIdle, canDiscard) => isIdle && canDiscard));
        SourceReferenceCommand = ReactiveCommand.CreateFromTask(token => RunSourceReferenceAsync(token),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanChangeSourceReference), (isIdle, canChange) => isIdle && canChange));
        OpenSourceReferenceCommand = ReactiveCommand.CreateFromTask(token => RunOpenSourceReferenceAsync(token),
            idle.CombineLatest(this.WhenAnyValue(owner => owner.CanOpenSourceReference), (isIdle, canOpen) => isIdle && canOpen));

        this.WhenActivated(disposables =>
        {
            _bookmarks?.WhenAnyValue(owner => owner.CanSave).Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(CanChangeSourceReference));
                this.RaisePropertyChanged(nameof(CanOpenSourceReference));
            }).DisposeWith(disposables);
            _presentation.WhenAnyValue(owner => owner.Language).Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(Copy));
                this.RaisePropertyChanged(nameof(Status));
                this.RaisePropertyChanged(nameof(ListRefreshStatus));
            }).DisposeWith(disposables);
            _operations.WhenAnyValue(owner => owner.IsBusy).Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(CanSelect));
                this.RaisePropertyChanged(nameof(CanEdit));
                this.RaisePropertyChanged(nameof(CanSave));
                this.RaisePropertyChanged(nameof(CanRemove));
                this.RaisePropertyChanged(nameof(CanSelect));
                this.RaisePropertyChanged(nameof(CanBeginNew));
                this.RaisePropertyChanged(nameof(CanDiscard));
            }).DisposeWith(disposables);
        });
    }

    /// <summary>ReactiveUI lifetime for the module's workspace-language subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>Notes read from the currently captured authoritative workspace.</summary>
    public ObservableCollection<WorkspaceNote> Notes { get; } = [];

    /// <summary>Reloads the list from the currently selected workspace.</summary>
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }

    /// <summary>Begins a new note draft without writing until Save is selected.</summary>
    public ReactiveCommand<Unit, Unit> NewNoteCommand { get; }

    /// <summary>Creates a draft or updates the selected revision-bound note.</summary>
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }

    /// <summary>Removes the selected note only if its captured revision is still current.</summary>
    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    /// <summary>Exports the selected saved note after the user chooses a Markdown destination.</summary>
    public ReactiveCommand<Unit, Unit> ExportCommand { get; }

    /// <summary>Interaction with the owning view's native save-file picker.</summary>
    public Interaction<NotesExportPickerRequest, MarkdownNoteFilePickerOperation> PickMarkdownFile { get; } = new();

    /// <summary>Explicitly discards the current unsaved draft or edit.</summary>
    public ReactiveCommand<Unit, Unit> DiscardCommand { get; }
    /// <summary>Explicitly binds the open document reference to the selected note, or clears it.</summary>
    public ReactiveCommand<Unit, Unit> SourceReferenceCommand { get; }
    /// <summary>Reopens the selected note's saved source reference after current authorization checks.</summary>
    public ReactiveCommand<Unit, Unit> OpenSourceReferenceCommand { get; }
    /// <summary>Whether the selected saved reference can be reopened.</summary>
    public bool CanOpenSourceReference => !HasUnsavedChanges && _selectedNote?.SourceReference is not null && HasWorkspace;
    /// <summary>Whether an explicit source reference can be added or removed.</summary>
    public bool CanChangeSourceReference => !HasUnsavedChanges && _selectedNote is not null && HasWorkspace &&
        (_selectedNote.SourceReference is not null || _bookmarks?.CaptureCurrentReference() is not null);

    /// <summary>Current German or English text for this feature; independent from shared shell resources.</summary>
    public NotesCopy Copy => NotesCopy.For(_presentation.Language);

    /// <summary>True while a persisted note snapshot can be selected from the list.</summary>
    public bool CanSelectNotes => CanSelect && Notes.Count > 0;

    /// <summary>Whether a local draft or edit differs from its captured saved snapshot.</summary>
    public bool HasUnsavedChanges => _isDraft || (_selectedNote is not null && !string.Equals(EditorText, _selectedNote.Content, StringComparison.Ordinal));

    /// <summary>Whether the user can begin another new draft without losing current edits.</summary>
    public bool CanBeginNew => HasWorkspace && !HasUnsavedChanges;

    /// <summary>Whether there is local text that the user can explicitly discard.</summary>
    public bool CanDiscard => HasUnsavedChanges;

    /// <summary>Allows workspace adoption only when no local note edit or draft would be lost.</summary>
    internal bool CanSwitchWorkspace()
    {
        if (!HasUnsavedChanges) return true;
        if (!_workspaceSwitchBlocked)
        {
            _workspaceSwitchBlocked = true;
            this.RaisePropertyChanged(nameof(Status));
        }
        return false;
    }

    /// <summary>Independent localized status for the visible-list readback.</summary>
    public string ListRefreshStatus => _listRefreshState switch
    {
        NotesListRefreshState.NotLoaded => Copy.ListNotLoaded,
        NotesListRefreshState.Loading => Copy.ListLoading,
        NotesListRefreshState.Current => Copy.ListCurrent,
        NotesListRefreshState.Unavailable => Copy.ListUnavailable,
        NotesListRefreshState.Cancelled => Copy.ListCancelled,
        _ => Copy.ListUnavailable
    };

    /// <summary>Latest result of refreshing the visible list, separate from a write outcome.</summary>
    public NotesListRefreshState ListRefreshState
    {
        get => _listRefreshState;
        private set
        {
            if (_listRefreshState == value) return;
            this.RaiseAndSetIfChanged(ref _listRefreshState, value);
            this.RaisePropertyChanged(nameof(ListRefreshStatus));
        }
    }

    /// <summary>The localized projection of the language-neutral operation state.</summary>
    public string Status => _workspaceSwitchBlocked && HasUnsavedChanges ? Copy.WorkspaceSwitchBlocked : _state switch
    {
        NotesPresentationState.NoWorkspace => Copy.NoWorkspace,
        NotesPresentationState.Empty => Copy.Empty,
        NotesPresentationState.Ready => Copy.Ready,
        NotesPresentationState.Draft => Copy.Draft,
        NotesPresentationState.Created => Copy.Created,
        NotesPresentationState.Updated => Copy.Updated,
        NotesPresentationState.Removed => Copy.RemovedStatus,
        NotesPresentationState.Exported => Copy.Exported,
        NotesPresentationState.ExportDestinationExists => Copy.ExportDestinationExists,
        NotesPresentationState.ExportDestinationNotAllowed => Copy.ExportDestinationNotAllowed,
        NotesPresentationState.ExportCancelled => Copy.ExportCancelled,
        NotesPresentationState.ExportFailed => Copy.ExportFailed,
        NotesPresentationState.Conflict => Copy.Conflict,
        NotesPresentationState.UnsavedChanges => Copy.UnsavedChanges,
        NotesPresentationState.InputRejected => Copy.InputRejected,
        NotesPresentationState.WorkspaceMismatch => Copy.WorkspaceMismatch,
        NotesPresentationState.Unavailable => Copy.Unavailable,
        _ => Copy.UnexpectedFailure
    };

    /// <summary>The safe outcome category, independent from interface language.</summary>
    public NotesPresentationState State
    {
        get => _state;
        private set
        {
            if (_state == value) return;
            this.RaiseAndSetIfChanged(ref _state, value);
            this.RaisePropertyChanged(nameof(Status));
            this.RaisePropertyChanged(nameof(CanSave));
            this.RaisePropertyChanged(nameof(CanRemove));
        }
    }

    /// <summary>Whether an explicitly opened workspace is available.</summary>
    public bool HasWorkspace => _presentation.CaptureOwner().Session is not null;

    /// <summary>Whether a note can be selected while the shared window is idle.</summary>
    public bool CanSelect => HasWorkspace && !_operations.IsBusy && !HasUnsavedChanges;

    /// <summary>Whether the editor can change a draft or selected note.</summary>
    public bool CanEdit => HasWorkspace && !_operations.IsBusy && (_isDraft || _selectedNote is not null);

    /// <summary>Whether the current draft or selected note can be saved.</summary>
    public bool CanSave => CanEdit && State != NotesPresentationState.Conflict;

    /// <summary>Whether the selected revision-bound note can be removed.</summary>
    public bool CanRemove => CanSelect && _selectedNote is not null && !_isDraft && State != NotesPresentationState.Conflict;

    /// <summary>Whether a new unsaved note is being edited.</summary>
    public bool IsDraft => _isDraft;

    /// <summary>Selected persisted note snapshot used for revision preconditions.</summary>
    public WorkspaceNote? SelectedNote
    {
        get => _selectedNote;
        set
        {
            if (_preservingSelectionDuringListUpdate) return;
            if (_preservingEditorDuringListUpdate && HasUnsavedChanges) return;
            if (_selectedNote == value) return;
            if (HasUnsavedChanges)
            {
                if (State != NotesPresentationState.Conflict) State = NotesPresentationState.UnsavedChanges;
                this.RaisePropertyChanged(nameof(SelectedNote));
                return;
            }
            this.RaiseAndSetIfChanged(ref _selectedNote, value);
            if (value is not null)
            {
                _isDraft = false;
                EditorText = value.Content;
                State = NotesPresentationState.Ready;
            }
            else if (!_isDraft)
            {
                EditorText = string.Empty;
                State = Notes.Count == 0 ? NotesPresentationState.Empty : NotesPresentationState.Ready;
            }
            this.RaisePropertyChanged(nameof(IsDraft));
            this.RaisePropertyChanged(nameof(CanEdit));
            this.RaisePropertyChanged(nameof(CanSave));
            this.RaisePropertyChanged(nameof(CanRemove));
            this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            this.RaisePropertyChanged(nameof(CanSelect));
            this.RaisePropertyChanged(nameof(CanSelectNotes));
            this.RaisePropertyChanged(nameof(CanBeginNew));
            this.RaisePropertyChanged(nameof(CanDiscard));
            this.RaisePropertyChanged(nameof(CanChangeSourceReference));
            this.RaisePropertyChanged(nameof(CanOpenSourceReference));
        }
    }

    /// <summary>Plain editable Markdown text; no parser, source path, or renderer is held here.</summary>
    public string EditorText
    {
        get => _editorText;
        set
        {
            if (_preservingEditorDuringListUpdate && HasUnsavedChanges) return;
            if (_editorText == value) return;
            this.RaiseAndSetIfChanged(ref _editorText, value);
            if (!HasUnsavedChanges && _workspaceSwitchBlocked)
            {
                _workspaceSwitchBlocked = false;
                this.RaisePropertyChanged(nameof(Status));
            }
            this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            this.RaisePropertyChanged(nameof(CanChangeSourceReference));
            this.RaisePropertyChanged(nameof(CanOpenSourceReference));
            this.RaisePropertyChanged(nameof(CanSelect));
            this.RaisePropertyChanged(nameof(CanSelectNotes));
            this.RaisePropertyChanged(nameof(CanBeginNew));
            this.RaisePropertyChanged(nameof(CanDiscard));
            this.RaisePropertyChanged(nameof(CanRemove));
            if (HasUnsavedChanges && State != NotesPresentationState.Conflict)
                State = _isDraft ? NotesPresentationState.Draft : NotesPresentationState.UnsavedChanges;
            else if (!HasUnsavedChanges && State == NotesPresentationState.UnsavedChanges)
                State = NotesPresentationState.Ready;
        }
    }

    /// <summary>Resets all note projections after the owner publishes a different workspace epoch.</summary>
    internal void ApplyWorkspaceAdoption()
    {
        _workspaceSwitchBlocked = false;
        Notes.Clear();
        _selectedNote = null;
        _isDraft = false;
        _editorText = string.Empty;
        this.RaisePropertyChanged(nameof(SelectedNote));
        this.RaisePropertyChanged(nameof(EditorText));
        this.RaisePropertyChanged(nameof(IsDraft));
        this.RaisePropertyChanged(nameof(HasUnsavedChanges));
        this.RaisePropertyChanged(nameof(CanBeginNew));
        this.RaisePropertyChanged(nameof(CanDiscard));
        this.RaisePropertyChanged(nameof(HasWorkspace));
        this.RaisePropertyChanged(nameof(CanSelectNotes));
        this.RaisePropertyChanged(nameof(CanSelect));
        this.RaisePropertyChanged(nameof(CanEdit));
        this.RaisePropertyChanged(nameof(CanSave));
        this.RaisePropertyChanged(nameof(CanRemove));
        ListRefreshState = NotesListRefreshState.NotLoaded;
        State = HasWorkspace ? NotesPresentationState.Ready : NotesPresentationState.NoWorkspace;
    }

    private void BeginNewNote()
    {
        if (!HasWorkspace) { State = NotesPresentationState.NoWorkspace; return; }
        if (HasUnsavedChanges) return;
        SelectedNote = null;
        _isDraft = true;
        this.RaisePropertyChanged(nameof(IsDraft));
        this.RaisePropertyChanged(nameof(HasUnsavedChanges));
        EditorText = string.Empty;
        State = NotesPresentationState.Draft;
        this.RaisePropertyChanged(nameof(CanEdit));
        this.RaisePropertyChanged(nameof(CanSave));
        this.RaisePropertyChanged(nameof(CanRemove));
        this.RaisePropertyChanged(nameof(CanSelect));
        this.RaisePropertyChanged(nameof(CanBeginNew));
        this.RaisePropertyChanged(nameof(CanDiscard));
    }

    private void DiscardChanges()
    {
        if (!HasUnsavedChanges) return;
        _workspaceSwitchBlocked = false;
        var wasConflict = State == NotesPresentationState.Conflict;
        if (_isDraft)
        {
            _isDraft = false;
            _selectedNote = null;
            EditorText = string.Empty;
            this.RaisePropertyChanged(nameof(SelectedNote));
            this.RaisePropertyChanged(nameof(IsDraft));
        }
        else if (_selectedNote is not null)
        {
            EditorText = _selectedNote.Content;
        }
        if (!wasConflict)
            State = _selectedNote is null
                ? (Notes.Count == 0 ? NotesPresentationState.Empty : NotesPresentationState.Ready)
                : NotesPresentationState.Ready;
        this.RaisePropertyChanged(nameof(HasUnsavedChanges));
        this.RaisePropertyChanged(nameof(CanSelect));
        this.RaisePropertyChanged(nameof(CanEdit));
        this.RaisePropertyChanged(nameof(CanSave));
        this.RaisePropertyChanged(nameof(CanRemove));
        this.RaisePropertyChanged(nameof(CanBeginNew));
        this.RaisePropertyChanged(nameof(CanDiscard));
    }

    private Task RunRefreshAsync(CancellationToken commandToken)
    {
        if (!TryCapture(out var capture)) return Task.CompletedTask;
        return _operations.RunAsync((token, operation) => RefreshCoreAsync(capture, operation, token), commandToken,
            (error, operation, token) => ApplyError(capture, operation, token, error));
    }

    private Task RunSourceReferenceAsync(CancellationToken commandToken)
    {
        if (!TryCapture(out var capture) || _selectedNote is not { } note) return Task.CompletedTask;
        var reference = note.SourceReference is null ? _bookmarks?.CaptureCurrentReference() : null;
        if (note.SourceReference is null && reference is null) return Task.CompletedTask;
        return _operations.RunAsync(async (token, operation) =>
        {
            var result = await _noteOperations.SetSourceReferenceAsync(capture.WorkspaceId, capture.Session.Notes,
                note, reference, token).ConfigureAwait(false);
            if (!CanApplyAfterWrite(capture, operation)) return;
            if (result.Status == NoteOperationStatus.Completed)
                await ReloadAfterWriteAsync(capture, note.Id, NotesPresentationState.Updated, operation, token).ConfigureAwait(false);
            else await ApplyStateAsync(capture, operation, token,
                result.Status == NoteOperationStatus.Conflict ? NotesPresentationState.Conflict : NotesPresentationState.WorkspaceMismatch).ConfigureAwait(false);
        }, commandToken, (error, operation, token) => ApplyError(capture, operation, token, error));
    }

    private Task RunOpenSourceReferenceAsync(CancellationToken commandToken)
    {
        var reference = _selectedNote?.SourceReference;
        if (!TryCapture(out var capture) || reference is null) return Task.CompletedTask;
        return _operations.RunAsync(async (token, operation) =>
        {
            if (_bookmarks is null) return;
            var result = await _bookmarks.OpenNoteReferenceAsync(reference, token).ConfigureAwait(false);
            if (!CanApply(capture, operation, token)) return;
            if (result.Status != OpenBookmarkStatus.Opened)
                await ApplyStateAsync(capture, operation, token,
                    result.Status == OpenBookmarkStatus.WorkspaceMismatch ? NotesPresentationState.WorkspaceMismatch : NotesPresentationState.Unavailable).ConfigureAwait(false);
        }, commandToken, (error, operation, token) => ApplyError(capture, operation, token, error));
    }

    private Task RunSaveAsync(CancellationToken commandToken)
    {
        if (!TryCapture(out var capture)) return Task.CompletedTask;
        var note = _selectedNote;
        var content = EditorText;
        var isDraft = _isDraft;
        return _operations.RunAsync((token, operation) => SaveCoreAsync(capture, note, content, isDraft, operation, token),
            commandToken, (error, operation, token) => ApplyError(capture, operation, token, error));
    }

    private Task RunRemoveAsync(CancellationToken commandToken)
    {
        if (!TryCapture(out var capture)) return Task.CompletedTask;
        var note = _selectedNote;
        if (note is null) return Task.CompletedTask;
        return _operations.RunAsync((token, operation) => RemoveCoreAsync(capture, note, operation, token), commandToken,
            (error, operation, token) => ApplyError(capture, operation, token, error));
    }

    private Task RunExportAsync(CancellationToken commandToken)
    {
        if (!TryCapture(out var capture)) return Task.CompletedTask;
        var note = _selectedNote;
        if (note is null || !CanRemove) return Task.CompletedTask;
        return _operations.RunAsync((token, operation) => ExportCoreAsync(capture, note, operation, token), commandToken,
            (error, operation, token) => ApplyError(capture, operation, token, error));
    }

    private async Task ExportCoreAsync(NoteCapture capture, WorkspaceNote note,
        WorkspaceOperationSession operation, CancellationToken token)
    {
        if (!CanApply(capture, operation, token)) return;
        // The existing window picker slot also owns save-picker paths through the shared path operation handle.
        var destinationPath = await _operations.PickFolderAsync(
            async () => await PickMarkdownFile.Handle(new NotesExportPickerRequest(Copy.ExportPickerTitle, token)),
            token, operation.Lifetime.Token).ConfigureAwait(false);
        if (!CanApply(capture, operation, token)) return;
        if (destinationPath is null)
        {
            await ApplyStateAsync(capture, operation, token, NotesPresentationState.ExportCancelled).ConfigureAwait(false);
            return;
        }

        var result = await _exportNote.ExecuteAsync(capture.WorkspaceId,
            capture.Session.NoteMarkdownExport, note.Id, destinationPath, token).ConfigureAwait(false);
        if (!CanApply(capture, operation, token)) return;
        NotesPresentationState? state = result.Status switch
        {
            WorkspaceNoteMarkdownExportStatus.Exported => NotesPresentationState.Exported,
            WorkspaceNoteMarkdownExportStatus.DestinationExists => NotesPresentationState.ExportDestinationExists,
            WorkspaceNoteMarkdownExportStatus.DestinationNotAllowed => NotesPresentationState.ExportDestinationNotAllowed,
            WorkspaceNoteMarkdownExportStatus.Cancelled => null,
            _ => NotesPresentationState.ExportFailed
        };
        if (state.HasValue) await ApplyStateAsync(capture, operation, token, state.Value).ConfigureAwait(false);
    }

    private async Task RefreshCoreAsync(NoteCapture capture, WorkspaceOperationSession operation, CancellationToken token)
    {
        if (!CanApply(capture, operation, token)) return;
        EditorSnapshot? preserveEditor = HasUnsavedChanges ? CaptureEditor() : null;
        var preferredNoteId = _selectedNote?.Id;
        await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Loading).ConfigureAwait(false);
        NoteListResult result;
        try
        {
            result = await _noteOperations.ListAsync(capture.WorkspaceId, capture.Session.Notes, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Cancelled).ConfigureAwait(false);
            return;
        }
        catch
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Unavailable).ConfigureAwait(false);
            return;
        }
        if (!CanApply(capture, operation, token))
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Cancelled).ConfigureAwait(false);
            return;
        }
        if (result.Status != NoteOperationStatus.Completed)
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Unavailable).ConfigureAwait(false);
            if (!preserveEditor.HasValue)
                await ApplyStateAsync(capture, operation, token, NotesPresentationState.WorkspaceMismatch).ConfigureAwait(false);
            return;
        }
        await ApplyListAsync(capture, result.Notes, operation, token, preferredNoteId,
            successState: preserveEditor?.State, preserveEditor).ConfigureAwait(false);
    }

    private async Task SaveCoreAsync(NoteCapture capture, WorkspaceNote? snapshot, string content, bool isDraft,
        WorkspaceOperationSession operation, CancellationToken token)
    {
        if (!CanApply(capture, operation, token)) return;
        if (isDraft)
        {
            var createResult = await _noteOperations.CreateAsync(capture.WorkspaceId, capture.Session.Notes, content, token)
                .ConfigureAwait(false);
            if (!CanApplyAfterWrite(capture, operation)) return;
            if (createResult.Status != NoteOperationStatus.Completed || createResult.Note is null)
            {
                await ApplyStateAsync(capture, operation, token, MapStatus(createResult.Status)).ConfigureAwait(false);
                return;
            }
            await ApplySavedNoteAsync(capture, createResult.Note, NotesPresentationState.Created, operation).ConfigureAwait(false);
            await ReloadAfterWriteAsync(capture, createResult.Note.Id, NotesPresentationState.Created, operation, token)
                .ConfigureAwait(false);
            return;
        }

        if (snapshot is null)
        {
            await ApplyStateAsync(capture, operation, token, NotesPresentationState.Ready).ConfigureAwait(false);
            return;
        }
        var result = await _noteOperations.UpdateWithResultAsync(capture.WorkspaceId, capture.Session.Notes, snapshot, content, token)
            .ConfigureAwait(false);
        if (!CanApplyAfterWrite(capture, operation)) return;
        if (result.Status == NoteOperationStatus.Conflict)
        {
            await ApplyStateAsync(capture, operation, token, NotesPresentationState.Conflict).ConfigureAwait(false);
            return;
        }
        if (result.Status != NoteOperationStatus.Completed || result.Note is null)
        {
            await ApplyStateAsync(capture, operation, token, MapStatus(result.Status)).ConfigureAwait(false);
            return;
        }
        await ApplySavedNoteAsync(capture, result.Note, NotesPresentationState.Updated, operation).ConfigureAwait(false);
        await ReloadAfterWriteAsync(capture, snapshot.Id, NotesPresentationState.Updated, operation, token)
            .ConfigureAwait(false);
    }

    private async Task RemoveCoreAsync(NoteCapture capture, WorkspaceNote snapshot,
        WorkspaceOperationSession operation, CancellationToken token)
    {
        if (!CanApply(capture, operation, token)) return;
        var status = await _noteOperations.DeleteAsync(capture.WorkspaceId, capture.Session.Notes, snapshot, token)
            .ConfigureAwait(false);
        if (!CanApplyAfterWrite(capture, operation)) return;
        if (status == NoteOperationStatus.Conflict)
        {
            await ApplyStateAsync(capture, operation, token, NotesPresentationState.Conflict).ConfigureAwait(false);
            return;
        }
        if (status != NoteOperationStatus.Completed)
        {
            await ApplyStateAsync(capture, operation, token, MapStatus(status)).ConfigureAwait(false);
            return;
        }

        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApplyAfterWrite(capture, operation) || SelectedNote?.Id != snapshot.Id) return;
            var current = Notes.FirstOrDefault(item => item.Id == snapshot.Id);
            if (current is not null) Notes.Remove(current);
            _selectedNote = null;
            _isDraft = false;
            _editorText = string.Empty;
            this.RaisePropertyChanged(nameof(SelectedNote));
            this.RaisePropertyChanged(nameof(EditorText));
            this.RaisePropertyChanged(nameof(IsDraft));
            this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            this.RaisePropertyChanged(nameof(CanSelect));
            this.RaisePropertyChanged(nameof(CanBeginNew));
            this.RaisePropertyChanged(nameof(CanDiscard));
            this.RaisePropertyChanged(nameof(CanEdit));
            this.RaisePropertyChanged(nameof(CanSave));
            this.RaisePropertyChanged(nameof(CanRemove));
            ListRefreshState = NotesListRefreshState.Current;
            State = NotesPresentationState.Removed;
        }).ConfigureAwait(false);
    }

    private async Task ReloadAfterWriteAsync(NoteCapture capture, string noteId, NotesPresentationState successState,
        WorkspaceOperationSession operation, CancellationToken token)
    {
        await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Loading).ConfigureAwait(false);
        NoteListResult result;
        try
        {
            result = await _noteOperations.ListAsync(capture.WorkspaceId, capture.Session.Notes, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Cancelled).ConfigureAwait(false);
            return;
        }
        catch
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Unavailable).ConfigureAwait(false);
            return;
        }
        if (!CanApply(capture, operation, token))
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Cancelled).ConfigureAwait(false);
            return;
        }
        if (result.Status != NoteOperationStatus.Completed)
        {
            await ApplyListRefreshStateAsync(capture, operation, NotesListRefreshState.Unavailable).ConfigureAwait(false);
            return;
        }
        await ApplyListAsync(capture, result.Notes, operation, token, noteId, successState, null).ConfigureAwait(false);
    }

    private async Task ApplyListAsync(NoteCapture capture, IReadOnlyList<WorkspaceNote> notes,
        WorkspaceOperationSession operation, CancellationToken token, string? preferredNoteId,
        NotesPresentationState? successState, EditorSnapshot? preservedEditor)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApply(capture, operation, token)) return;
            var currentId = preservedEditor?.SelectedNote?.Id ?? preferredNoteId ?? _selectedNote?.Id;
            var projectedNotes = notes.ToList();
            if (preservedEditor?.SelectedNote is { } capturedNote)
            {
                var capturedIndex = projectedNotes.FindIndex(note => note.Id == capturedNote.Id);
                if (capturedIndex >= 0) projectedNotes[capturedIndex] = capturedNote;
                else projectedNotes.Add(capturedNote);
            }
            Notes.Clear();
            foreach (var note in projectedNotes) Notes.Add(note);
            if (preservedEditor.HasValue)
            {
                _selectedNote = preservedEditor.Value.SelectedNote;
                _isDraft = preservedEditor.Value.IsDraft;
                _editorText = preservedEditor.Value.Text;
            }
            else
            {
                _isDraft = false;
                _selectedNote = currentId is null ? null : Notes.FirstOrDefault(note => note.Id == currentId);
                _editorText = _selectedNote?.Content ?? string.Empty;
            }
            _preservingSelectionDuringListUpdate = true;
            _preservingEditorDuringListUpdate = preservedEditor.HasValue;
            try
            {
                this.RaisePropertyChanged(nameof(SelectedNote));
                this.RaisePropertyChanged(nameof(EditorText));
            }
            finally
            {
                _preservingSelectionDuringListUpdate = false;
                _preservingEditorDuringListUpdate = false;
            }
            this.RaisePropertyChanged(nameof(IsDraft));
            this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            this.RaisePropertyChanged(nameof(CanSelect));
            this.RaisePropertyChanged(nameof(CanBeginNew));
            this.RaisePropertyChanged(nameof(CanDiscard));
            this.RaisePropertyChanged(nameof(CanEdit));
            this.RaisePropertyChanged(nameof(CanSave));
            this.RaisePropertyChanged(nameof(CanRemove));
            this.RaisePropertyChanged(nameof(CanSelectNotes));
            this.RaisePropertyChanged(nameof(CanChangeSourceReference));
            this.RaisePropertyChanged(nameof(CanOpenSourceReference));
            ListRefreshState = NotesListRefreshState.Current;
            State = successState ?? preservedEditor?.State ?? (Notes.Count == 0 ? NotesPresentationState.Empty : NotesPresentationState.Ready);
        }).ConfigureAwait(false);
    }

    private async Task ApplySavedNoteAsync(NoteCapture capture, WorkspaceNote note,
        NotesPresentationState successState, WorkspaceOperationSession operation)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!CanApplyAfterWrite(capture, operation)) return;
            var existingIndex = -1;
            for (var index = 0; index < Notes.Count; index++)
                if (Notes[index].Id == note.Id) { existingIndex = index; break; }
            if (existingIndex >= 0) Notes[existingIndex] = note;
            else Notes.Add(note);
            _selectedNote = note;
            _isDraft = false;
            _editorText = note.Content;
            _workspaceSwitchBlocked = false;
            this.RaisePropertyChanged(nameof(SelectedNote));
            this.RaisePropertyChanged(nameof(EditorText));
            this.RaisePropertyChanged(nameof(IsDraft));
            this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            this.RaisePropertyChanged(nameof(Status));
            this.RaisePropertyChanged(nameof(CanSelect));
            this.RaisePropertyChanged(nameof(CanBeginNew));
            this.RaisePropertyChanged(nameof(CanDiscard));
            this.RaisePropertyChanged(nameof(CanEdit));
            this.RaisePropertyChanged(nameof(CanSave));
            this.RaisePropertyChanged(nameof(CanRemove));
            this.RaisePropertyChanged(nameof(CanSelectNotes));
            this.RaisePropertyChanged(nameof(CanChangeSourceReference));
            this.RaisePropertyChanged(nameof(CanOpenSourceReference));
            ListRefreshState = NotesListRefreshState.NotLoaded;
            State = successState;
        }).ConfigureAwait(false);
    }

    private async Task ApplyListRefreshStateAsync(NoteCapture capture, WorkspaceOperationSession operation,
        NotesListRefreshState state)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (CanApplyAfterWrite(capture, operation)) ListRefreshState = state;
        }).ConfigureAwait(false);
    }

    private EditorSnapshot CaptureEditor() => new(_selectedNote, EditorText, _isDraft, State);

    private async Task ApplyStateAsync(NoteCapture capture, WorkspaceOperationSession operation,
        CancellationToken token, NotesPresentationState state)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (CanApply(capture, operation, token)) State = state;
        }).ConfigureAwait(false);
    }

    private void ApplyError(NoteCapture capture, WorkspaceOperationSession operation, CancellationToken token,
        Exception error)
    {
        _dispatcher.Post(() =>
        {
            if (!CanApply(capture, operation, token)) return;
            State = error switch
            {
                ArgumentException => NotesPresentationState.InputRejected,
                WorkspacePersistenceException or IOException or UnauthorizedAccessException => NotesPresentationState.Unavailable,
                _ => NotesPresentationState.UnexpectedFailure
            };
        });
    }

    private bool TryCapture(out NoteCapture capture)
    {
        var owner = _presentation.CaptureOwner();
        if (owner.Session is null)
        {
            State = NotesPresentationState.NoWorkspace;
            capture = default;
            return false;
        }
        if (!WorkspaceId.TryParse(owner.Session.Id, out var workspaceId))
        {
            State = NotesPresentationState.WorkspaceMismatch;
            capture = default;
            return false;
        }
        capture = new NoteCapture(owner.Session, owner.WorkspaceEpoch, workspaceId);
        return true;
    }

    private bool CanApply(NoteCapture capture, WorkspaceOperationSession operation, CancellationToken token) =>
        _operations.CanApply(operation, token) && _presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) &&
        string.Equals(capture.WorkspaceId.Value, capture.Session.Id, StringComparison.Ordinal);

    private bool CanApplyAfterWrite(NoteCapture capture, WorkspaceOperationSession operation) =>
        _operations.CanApply(operation, CancellationToken.None) && _presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) &&
        string.Equals(capture.WorkspaceId.Value, capture.Session.Id, StringComparison.Ordinal);

    private static NotesPresentationState MapStatus(NoteOperationStatus status) => status switch
    {
        NoteOperationStatus.Conflict => NotesPresentationState.Conflict,
        NoteOperationStatus.WorkspaceMismatch => NotesPresentationState.WorkspaceMismatch,
        NoteOperationStatus.NotFound => NotesPresentationState.Unavailable,
        _ => NotesPresentationState.UnexpectedFailure
    };

    private readonly record struct NoteCapture(IWorkspaceSession Session, int WorkspaceEpoch, WorkspaceId WorkspaceId);
    private readonly record struct EditorSnapshot(WorkspaceNote? SelectedNote, string Text, bool IsDraft,
        NotesPresentationState State);
}
