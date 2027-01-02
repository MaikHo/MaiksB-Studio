using Microsoft.Data.Sqlite;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Models;

namespace MaiksB.Studio.Persistence;

/// <summary>Small local store with separate authoritative workspace and rebuildable index files.</summary>
internal sealed class WorkspaceStore : IWorkspaceSession, IVersionedSourceGrantStore, ISourceAccessModeStore, IWorkspaceNoteStore, IWorkspaceConversationStore, IWorkspaceConversationListStore, IWorkspaceConversationFileExportStore, IWorkspaceNoteMarkdownExportStore, IWorkspaceMarkdownDraftCopyStore, IWorkspaceMarkdownOriginalSaveStore, IWorkspaceMarkdownSourceCreateStore, IWorkspaceMarkdownSourceMoveStore, IWorkspaceMarkdownSourceDeleteStore, IWorkspaceSnapshotStore, IWorkspaceLearningPathStore, IWorkspaceLearningLessonStore, IWorkspaceLearningExerciseStore, IWorkspaceLearningFlashcardStore, IWorkspaceLearningExerciseAttemptStore, IWorkspaceLearningSourceReferenceStore, IWorkspaceLearningPathFileExportStore, IWorkspaceResearchExperimentStore, IWorkspaceIndexWriteRetirement, IWorkspaceEmbeddingCacheStore, IBacklinkIndex
{
    private const int MaxSourcesPerWorkspace = 512;
    private readonly WorkspaceDatabaseFiles _databases;
    private readonly WorkspaceId _workspaceId;
    private readonly WorkspaceValuesStore _values;
    private readonly WorkspaceLearningExerciseAttemptStore _learningExerciseAttempts;
    private readonly WorkspaceLearningSourceReferenceStore _learningSourceReferences;
    private readonly DerivedIndexStore _derivedIndex;
    private readonly WorkspaceIndexWriteAdmission _indexWriteAdmission = new();

    internal Func<CancellationToken, Task>? SearchQueryCompletedOverride { get; set; }
    internal Action? NoteExportReadCheckpointOverride { get; set; }
    internal Action? NoteExportGrantReadCheckpointOverride { get; set; }
    internal Action? NoteExportStagedCheckpointOverride { get; set; }
    internal Action? DraftCopyStagedCheckpointOverride { get; set; }
    internal Action? OriginalSaveStagedCheckpointOverride { get; set; }
    internal Action? OriginalSaveBeforeExchangeOverride { get; set; }
    internal Action? SourceCreateReadyOverride { get; set; }
    internal Action? SourceMoveReadyOverride { get; set; }
    internal Action? SourceDeleteReadyOverride { get; set; }
    internal Action? SourceDeleteBeforeMoveOverride { get; set; }
    internal Action? NoteExportCleanupCheckpointOverride { get; set; }
    internal Action? SnapshotValidatedCheckpointOverride { get; set; }
    internal Action? ConversationExportStagedCheckpointOverride { get; set; }
    internal Action? LearningPathExportStagedCheckpointOverride { get; set; }
    internal Action? ConversationDeleteBeforeCommitOverride { get; set; }
    internal Action? ConversationDeleteAfterCommitOverride { get; set; }

    private WorkspaceStore(WorkspaceDatabaseFiles databases, WorkspaceId workspaceId)
    {
        _databases = databases;
        _workspaceId = workspaceId;
        _values = new WorkspaceValuesStore(databases.Workspace);
        _learningExerciseAttempts = new WorkspaceLearningExerciseAttemptStore(databases.Workspace, workspaceId);
        _learningSourceReferences = new WorkspaceLearningSourceReferenceStore(databases.Workspace, workspaceId);
        _derivedIndex = new DerivedIndexStore(databases.Index);
    }

    /// <summary>Opaque identity of the workspace to which this store is bound.</summary>
    public string Id => _workspaceId.Value;

    /// <summary>Opaque identity of the workspace represented by the notes capability.</summary>
    public string WorkspaceId => Id;

    /// <summary>Returns the note capability bound to this authoritative workspace store.</summary>
    public IWorkspaceNoteStore Notes => this;

    /// <summary>Returns the conversation capability bound to this authoritative workspace store.</summary>
    public IWorkspaceConversationStore Conversations => this;

    /// <summary>Opaque identity of the workspace represented by the conversation capability.</summary>
    string IWorkspaceConversationStore.WorkspaceId => Id;

    Task<bool> IWorkspaceConversationStore.SaveConversationAsync(WorkspaceConversation conversation,
        CancellationToken cancellationToken) => _values.CreateConversationAsync(conversation, _workspaceId, cancellationToken);

    Task<string?> IWorkspaceConversationStore.GetConversationJsonAsync(string conversationId,
        CancellationToken cancellationToken) => _values.GetConversationJsonAsync(conversationId, cancellationToken);

    Task<ConversationDeleteStoreStatus> IWorkspaceConversationStore.DeleteConversationAsync(
        WorkspaceConversation snapshot, CancellationToken cancellationToken) =>
        _values.DeleteConversationAsync(snapshot, _workspaceId, cancellationToken,
            ConversationDeleteBeforeCommitOverride, ConversationDeleteAfterCommitOverride);

    string IWorkspaceConversationListStore.WorkspaceId => Id;

    Task<ConversationListPage> IWorkspaceConversationListStore.ListConversationsAsync(string? afterId,
        CancellationToken cancellationToken) => _values.ListConversationsAsync(_workspaceId, afterId, cancellationToken);

    /// <summary>Returns the explicit file export capability bound to this workspace.</summary>
    public IWorkspaceConversationFileExportStore ConversationFileExport => this;

    string IWorkspaceConversationFileExportStore.WorkspaceId => Id;

    Task<ConversationFileExportStatus> IWorkspaceConversationFileExportStore.ExportConversationFileAsync(
        WorkspaceConversation snapshot, string destinationPath, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        if (!string.Equals(snapshot.WorkspaceId, Id, StringComparison.Ordinal))
            return ConversationFileExportStatus.WorkspaceMismatch;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await new ConversationOperations().GetAsync(_workspaceId, this, snapshot.Id,
                cancellationToken).ConfigureAwait(false);
            if (read.Status == ConversationOperationStatus.NotFound) return ConversationFileExportStatus.NotFound;
            if (read.Status != ConversationOperationStatus.Completed || read.Conversation is null)
                return ConversationFileExportStatus.Failed;
            var payload = read.Conversation.ToStorageJson();
            if (!string.Equals(payload, snapshot.ToStorageJson(), StringComparison.Ordinal))
                return ConversationFileExportStatus.Conflict;
            // Keep the existing export exclusion policy; neither a relative path nor a source identifier
            // may become an output destination. Mounted paths and physical aliases remain outside its guarantee.
            if (string.IsNullOrWhiteSpace(destinationPath) || !Path.IsPathFullyQualified(destinationPath))
                return ConversationFileExportStatus.Failed;
            if (OperatingSystem.IsWindows() && !WorkspaceDatabaseFiles.IsNormalWindowsDrivePath(destinationPath))
                return ConversationFileExportStatus.DestinationNotAllowed;
            var grants = _values.GetGrants(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return _databases.PublishWorkspaceText(payload, destinationPath, grants, cancellationToken,
                [".json"], ".maiksb-conversation-export-", ConversationExportStagedCheckpointOverride) switch
            {
                WorkspaceDatabaseFiles.TextFilePublicationStatus.Exported => ConversationFileExportStatus.Exported,
                WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationExists => ConversationFileExportStatus.DestinationExists,
                WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed => ConversationFileExportStatus.DestinationNotAllowed,
                WorkspaceDatabaseFiles.TextFilePublicationStatus.Cancelled => ConversationFileExportStatus.Cancelled,
                _ => ConversationFileExportStatus.Failed
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ConversationFileExportStatus.Cancelled;
        }
        catch (Exception exception) when (exception is WorkspacePersistenceException or SqliteException or
                                               ArgumentException or IOException or UnauthorizedAccessException or
                                               NotSupportedException or System.Security.SecurityException)
        {
            return ConversationFileExportStatus.Failed;
        }
    }, CancellationToken.None);

    /// <summary>Returns the Markdown export capability bound to this workspace.</summary>
    public IWorkspaceNoteMarkdownExportStore NoteMarkdownExport => this;

    string IWorkspaceSnapshotStore.WorkspaceId => Id;

    string IWorkspaceNoteMarkdownExportStore.WorkspaceId => Id;

    Task<WorkspaceNoteMarkdownExportResult> IWorkspaceNoteMarkdownExportStore.ExportAsync(string workspaceId,
        string noteId, string destinationPath, CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (!string.Equals(workspaceId, Id, StringComparison.Ordinal))
            return new WorkspaceNoteMarkdownExportResult(WorkspaceNoteMarkdownExportStatus.WorkspaceMismatch);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var note = _values.GetNote(Id, noteId, cancellationToken, NoteExportReadCheckpointOverride);
            cancellationToken.ThrowIfCancellationRequested();
            if (note is null) return new WorkspaceNoteMarkdownExportResult(WorkspaceNoteMarkdownExportStatus.NoteNotFound);

            var grants = _values.GetGrants(cancellationToken, NoteExportGrantReadCheckpointOverride);
            cancellationToken.ThrowIfCancellationRequested();
            return _databases.ExportWorkspaceNoteMarkdown(note, destinationPath, grants, cancellationToken,
                NoteExportStagedCheckpointOverride, NoteExportCleanupCheckpointOverride);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new WorkspaceNoteMarkdownExportResult(WorkspaceNoteMarkdownExportStatus.Cancelled);
        }
        catch (Exception exception) when (exception is WorkspacePersistenceException or SqliteException or
                                               IOException or UnauthorizedAccessException or NotSupportedException or
                                               System.Security.SecurityException)
        {
            return new WorkspaceNoteMarkdownExportResult(WorkspaceNoteMarkdownExportStatus.Failed);
        }
    }, CancellationToken.None);

    string IWorkspaceMarkdownDraftCopyStore.WorkspaceId => Id;

    Task<MarkdownDraftCopyStatus> IWorkspaceMarkdownDraftCopyStore.ExportDraftCopyAsync(SourceGrant expected,
        byte[] rawBytes, string destination, Func<bool> isCurrent, CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var grants = _values.GetGrants(cancellationToken);
            bool GrantCurrent(IReadOnlyList<SourceGrant> current) => isCurrent() && expected.PermitsExplicitWrite &&
                current.Where(g => g.SourceId == expected.SourceId).ToArray() is [var match] && match == expected;
            if (!GrantCurrent(grants)) return MarkdownDraftCopyStatus.NotAuthorized;
            return _databases.PublishMarkdownDraftCopy(rawBytes, destination, grants, cancellationToken,
                isCurrent, DraftCopyStagedCheckpointOverride,
                publish => _values.PublishDraftCopyWhileAuthorized(expected, destination, isCurrent, cancellationToken, publish));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return MarkdownDraftCopyStatus.Cancelled; }
        catch (Exception exception) when (exception is WorkspacePersistenceException or SqliteException or
            IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        { return MarkdownDraftCopyStatus.Failed; }
    }, CancellationToken.None);

    string IWorkspaceMarkdownOriginalSaveStore.WorkspaceId => Id;

    Task<MarkdownOriginalSaveResult> IWorkspaceMarkdownOriginalSaveStore.SaveOriginalAsync(
        PreparedMarkdownSave candidate, Func<bool> isCurrent, CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = candidate.Original;
            var expected = original.Grant;
            if (original.Identity.WorkspaceId != Id || !expected.PermitsExplicitWrite ||
                !MarkdownEditPathPolicy.IsAllowed(original.Identity.RelativePath) ||
                !MarkdownEditPathPolicy.IsAllowedRoot(expected.Root) || !isCurrent() ||
                SourcePathRules.Overlaps(_databases.ManagedRoot, expected.Root) ||
                _values.GetGrants(cancellationToken).Where(g => g.SourceId == expected.SourceId).ToArray() is not [var grant] ||
                grant != expected)
                return new(MarkdownOriginalSaveStatus.NotAuthorized);
            return UnixMarkdownOriginalPublisher.Publish(_databases.ManagedRoot, candidate, isCurrent,
                cancellationToken, OriginalSaveStagedCheckpointOverride, OriginalSaveBeforeExchangeOverride,
                publish => _values.PublishOriginalWhileAuthorized(expected, isCurrent, cancellationToken, publish));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return new(MarkdownOriginalSaveStatus.Cancelled); }
        catch (Exception exception) when (exception is WorkspacePersistenceException or SqliteException or
            IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        { return new(MarkdownOriginalSaveStatus.Failed); }
    }, CancellationToken.None);

    string IWorkspaceMarkdownSourceCreateStore.WorkspaceId => Id;

    Task<MarkdownSourceCreateStatus> IWorkspaceMarkdownSourceCreateStore.CreateEntryAsync(
        SourceGrant expected, string relativePath, MarkdownSourceEntryKind kind, Func<bool> isCurrent, CancellationToken token) => Task.Run(() =>
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!expected.PermitsExplicitWrite || !isCurrent() || !Enum.IsDefined(kind) ||
                !MarkdownEditPathPolicy.IsAllowedRoot(expected.Root) ||
                !(kind == MarkdownSourceEntryKind.MarkdownFile ? MarkdownEditPathPolicy.IsAllowed(relativePath)
                    : MarkdownEditPathPolicy.IsAllowedDirectory(relativePath)) ||
                SourcePathRules.Overlaps(_databases.ManagedRoot, expected.Root) ||
                _values.GetGrants(token).Where(g => g.SourceId == expected.SourceId).ToArray() is not [var grant] || grant != expected)
                return MarkdownSourceCreateStatus.NotAuthorized;
            return UnixMarkdownSourceCreate.Create(_databases.ManagedRoot, expected, relativePath, kind, isCurrent, token,
                SourceCreateReadyOverride, publish => _values.PublishCreateWhileAuthorized(expected, isCurrent, token, publish));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return MarkdownSourceCreateStatus.Cancelled; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException or
            WorkspacePersistenceException or NotSupportedException) { return MarkdownSourceCreateStatus.Failed; }
    }, CancellationToken.None);

    string IWorkspaceMarkdownSourceMoveStore.WorkspaceId => Id;

    Task<MarkdownSourceMoveStatus> IWorkspaceMarkdownSourceMoveStore.MoveFileAsync(
        MarkdownEditSnapshot snapshot, string destination, Func<bool> isCurrent, CancellationToken token) => Task.Run(() =>
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var expected = snapshot.Grant;
            if (!expected.PermitsExplicitWrite || !isCurrent() || snapshot.Identity.WorkspaceId != Id ||
                snapshot.Identity.SourceId != expected.SourceId || !MarkdownEditPathPolicy.IsAllowedRoot(expected.Root) ||
                !MarkdownEditPathPolicy.IsAllowed(snapshot.Identity.RelativePath) || !MarkdownEditPathPolicy.IsAllowed(destination) ||
                SourcePathRules.Overlaps(_databases.ManagedRoot, expected.Root) ||
                _values.GetGrants(token).Where(g => g.SourceId == expected.SourceId).ToArray() is not [var grant] || grant != expected)
                return MarkdownSourceMoveStatus.NotAuthorized;
            return UnixMarkdownSourceMove.Move(snapshot, destination, isCurrent, token, SourceMoveReadyOverride,
                publish => _values.PublishMoveWhileAuthorized(expected, isCurrent, token, publish));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return MarkdownSourceMoveStatus.Cancelled; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException or
            WorkspacePersistenceException or NotSupportedException) { return MarkdownSourceMoveStatus.Failed; }
    }, CancellationToken.None);

    string IWorkspaceMarkdownSourceDeleteStore.WorkspaceId => Id;

    Task<MarkdownSourceDeleteResult> IWorkspaceMarkdownSourceDeleteStore.DeleteFileAsync(
        MarkdownEditSnapshot snapshot, Func<bool> isCurrent, CancellationToken token) => Task.Run(() =>
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var expected = snapshot.Grant;
            if (!expected.PermitsExplicitWrite || !isCurrent() || snapshot.Identity.WorkspaceId != Id ||
                snapshot.Identity.SourceId != expected.SourceId || !MarkdownEditPathPolicy.IsAllowedRoot(expected.Root) ||
                !MarkdownEditPathPolicy.IsAllowed(snapshot.Identity.RelativePath) ||
                SourcePathRules.Overlaps(_databases.ManagedRoot, expected.Root) ||
                _values.GetGrants(token).Where(g => g.SourceId == expected.SourceId).ToArray() is not [var grant] || grant != expected)
                return new MarkdownSourceDeleteResult(MarkdownSourceDeleteStatus.NotAuthorized);
            return UnixMarkdownSourceDelete.Delete(_databases.ManagedRoot, snapshot, isCurrent, token,
                SourceDeleteReadyOverride, SourceDeleteBeforeMoveOverride,
                publish => _values.PublishDeleteWhileAuthorized(expected, isCurrent, token, publish));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(MarkdownSourceDeleteStatus.Cancelled); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException or
            WorkspacePersistenceException or NotSupportedException) { return new(MarkdownSourceDeleteStatus.Failed); }
    }, CancellationToken.None);

    Task<WorkspaceSnapshotResult> IWorkspaceSnapshotStore.CreateSnapshotAsync(string workspaceId,
        string destinationPath, CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (!string.Equals(workspaceId, Id, StringComparison.Ordinal))
            return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.WorkspaceMismatch);
        if (cancellationToken.IsCancellationRequested)
            return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Cancelled);
        return _databases.CreateWorkspaceSnapshot(destinationPath, cancellationToken,
            SnapshotValidatedCheckpointOverride);
    }, CancellationToken.None);

    /// <summary>Opens or creates files under an explicit local data root and opaque ID.</summary>
    internal static Task<WorkspaceStore> OpenAsync(string localDataRoot, WorkspaceId workspaceId,
        CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var databases = WorkspaceDatabaseFiles.OpenAndInitialize(localDataRoot, workspaceId, cancellationToken);
        return new WorkspaceStore(databases, workspaceId);
    }, cancellationToken);

    /// <summary>Writes one authoritative key/value in a short transaction.</summary>
    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => _values.SetAsync(key, value, cancellationToken);

    /// <summary>Reads only the explicitly opened workspace; there is no default/global store.</summary>
    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => _values.GetAsync(key, cancellationToken);

    /// <summary>Saves a minimal reference through the authoritative store's grant-checked transaction.</summary>
    public async Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default)
    {
        try { return await _values.SaveBookmarkAsync(reference, _workspaceId, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Reads only bookmark references from this workspace's authoritative store.</summary>
    public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<BookmarkReference>>(() =>
    {
        EnsureWorkspace(workspaceId);
        try { return _values.ListBookmarks(_workspaceId, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Removes one workspace-local reference even when its source grant has since been revoked.</summary>
    public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        EnsureWorkspace(workspaceId);
        try { return _values.RemoveBookmark(_workspaceId, sourceId, relativePath, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Creates one independent note in this workspace's authoritative file.</summary>
    public async Task CreateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken = default)
    {
        try { await _values.CreateNoteAsync(note, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Reads one note from this workspace's authoritative file.</summary>
    public Task<WorkspaceNote?> GetNoteAsync(string noteId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try { return _values.GetNote(Id, noteId, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Lists notes stored for this workspace.</summary>
    public Task<IReadOnlyList<WorkspaceNote>> ListNotesAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<WorkspaceNote>>(() =>
    {
        try { return _values.ListNotes(Id, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<BookmarkReference>?> ReadNoteReferencesAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try { return _values.ReadNoteReferences(Id, cancellationToken); }
            catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
        }, cancellationToken);

    /// <summary>Atomically updates a note when its persisted revision matches the supplied precondition.</summary>
    public async Task<bool> UpdateNoteAsync(WorkspaceNote note, WorkspaceNote expectedSnapshot,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateNoteAsync(Id, note, expectedSnapshot, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Atomically deletes a note when its persisted revision matches the supplied precondition.</summary>
    public async Task<bool> DeleteNoteAsync(WorkspaceNote snapshot,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.DeleteNoteAsync(snapshot, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Creates one learning path in this workspace's authoritative file.</summary>
    public async Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default)
    {
        try { await _values.CreateLearningPathAsync(path, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Updates a learning path name in this workspace; does not create missing paths.</summary>
    public async Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateLearningPathAsync(path, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Reads one learning path from this workspace's authoritative file.</summary>
    public Task<WorkspaceLearningPath?> GetLearningPathAsync(string pathId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try { return _values.GetLearningPath(pathId, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Lists paths stored in this workspace's authoritative file.</summary>
    public Task<IReadOnlyList<WorkspaceLearningPath>> ListLearningPathsAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<WorkspaceLearningPath>>(() =>
    {
        try { return _values.ListLearningPaths(cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Opaque identity of the workspace represented by the lesson capability.</summary>
    string IWorkspaceLearningLessonStore.WorkspaceId => Id;

    /// <summary>Creates one lesson for an existing path in this workspace.</summary>
    public async Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default)
    {
        try { await _values.CreateLessonAsync(lesson, cancellationToken).ConfigureAwait(false); }
        catch (LearningPathNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Changes only an existing lesson title and returns the stored lesson.</summary>
    public async Task<WorkspaceLearningLesson?> UpdateLessonTitleAsync(string pathId, string lessonId, string title,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateLessonTitleAsync(pathId, lessonId, title, cancellationToken).ConfigureAwait(false); }
        catch (LearningPathNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Changes only an existing lesson's text and returns its stored current state.</summary>
    public async Task<WorkspaceLearningLesson?> UpdateLessonTextAsync(string pathId, string lessonId, string? text,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateLessonTextAsync(pathId, lessonId, text, cancellationToken).ConfigureAwait(false); }
        catch (LearningPathNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Changes only a lesson's explicit completion state in this workspace.</summary>
    public async Task<WorkspaceLearningLesson?> UpdateLessonCompletionAsync(string pathId, string lessonId,
        bool isCompleted, CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateLessonCompletionAsync(pathId, lessonId, isCompleted, cancellationToken).ConfigureAwait(false); }
        catch (LearningPathNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Reads one lesson from this explicitly opened workspace.</summary>
    public Task<WorkspaceLearningLesson?> GetLessonAsync(string lessonId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try { return _values.GetLesson(lessonId, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Lists lessons for one existing path in this explicitly opened workspace.</summary>
    public Task<IReadOnlyList<WorkspaceLearningLesson>> ListLessonsAsync(string pathId, CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<WorkspaceLearningLesson>>(() =>
    {
        try { return _values.ListLessons(pathId, cancellationToken); }
        catch (LearningPathNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Creates one exercise in this explicitly opened workspace.</summary>
    public async Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default)
    {
        try { await _values.CreateExerciseAsync(exercise, cancellationToken).ConfigureAwait(false); }
        catch (LearningLessonNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Creates one flashcard in this explicitly opened workspace.</summary>
    public async Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default)
    {
        try { await _values.CreateFlashcardAsync(flashcard, cancellationToken).ConfigureAwait(false); }
        catch (LearningLessonNotFoundException) { throw; }
        catch (LearningFlashcardLimitReachedException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Lists all flashcards for one existing lesson in this workspace.</summary>
    public Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId,
        CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<WorkspaceLearningFlashcard>>(() =>
    {
        try { return _values.ListFlashcards(lessonId, cancellationToken); }
        catch (LearningLessonNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Updates a card after its workspace-bound saved baseline has been revalidated.</summary>
    public async Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(LearningFlashcardEditBaseline baseline,
        string front, string back, CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateFlashcardAsync(Id, baseline, front, back, cancellationToken).ConfigureAwait(false); }
        catch (LearningLessonNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Reads one exercise from this explicitly opened workspace.</summary>
    public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try { return _values.GetExercise(exerciseId, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Lists every permitted exercise for one existing lesson in this workspace.</summary>
    public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<WorkspaceLearningExercise>>(() =>
    {
        try { return _values.ListExercises(lessonId, cancellationToken); }
        catch (LearningLessonNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Opaque identity of the workspace represented by the attempt capability.</summary>
    string IWorkspaceLearningExerciseAttemptStore.WorkspaceId => Id;

    Task<LearningExerciseAttemptWriteResult> IWorkspaceLearningExerciseAttemptStore.CreateAsync(
        WorkspaceLearningExerciseAttempt attempt, CancellationToken cancellationToken) =>
        _learningExerciseAttempts.CreateAsync(attempt, cancellationToken);

    Task<LearningExerciseAttemptListResult> IWorkspaceLearningExerciseAttemptStore.ListAsync(
        string lessonId, string exerciseId, CancellationToken cancellationToken) =>
        _learningExerciseAttempts.ListAsync(lessonId, exerciseId, cancellationToken);

    Task<LearningPathExportPayload> IWorkspaceLearningPathExportStore.PrepareAsync(string selectedPathId,
        CancellationToken cancellationToken) => new WorkspaceLearningPathExportStore(_databases.Workspace, _workspaceId,
            _learningSourceReferences).PrepareAsync(selectedPathId, cancellationToken);

    Task<LearningPathFileExportStatus> IWorkspaceLearningPathFileExportStore.ExportFileAsync(string selectedPathId,
        string expectedJson, string destinationPath, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        if (!MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(selectedPathId, out _) || string.IsNullOrEmpty(expectedJson) ||
            expectedJson.Length > WorkspaceLearningPathExport.MaximumBytes)
            return LearningPathFileExportStatus.Failed;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(destinationPath) || !Path.IsPathFullyQualified(destinationPath))
                return LearningPathFileExportStatus.Failed;
            if (OperatingSystem.IsWindows() && !WorkspaceDatabaseFiles.IsNormalWindowsDrivePath(destinationPath))
                return LearningPathFileExportStatus.DestinationNotAllowed;

            var read = await ((IWorkspaceLearningPathExportStore)this).PrepareAsync(selectedPathId, cancellationToken)
                .ConfigureAwait(false);
            if (read.Status == LearningPathExportStatus.NotFound) return LearningPathFileExportStatus.NotFound;
            if (read.Status == LearningPathExportStatus.Cancelled) return LearningPathFileExportStatus.Cancelled;
            if (read.Status != LearningPathExportStatus.Ready || read.Json is null)
                return LearningPathFileExportStatus.Failed;
            if (!string.Equals(read.Json, expectedJson, StringComparison.Ordinal))
                return LearningPathFileExportStatus.Conflict;
            var grants = _values.GetGrants(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            // Publish only the freshly validated snapshot, never a caller-provided payload.
            return _databases.PublishWorkspaceText(read.Json, destinationPath, grants, cancellationToken,
                [".json"], ".maiksb-learning-export-", LearningPathExportStagedCheckpointOverride) switch
            {
                WorkspaceDatabaseFiles.TextFilePublicationStatus.Exported => LearningPathFileExportStatus.Exported,
                WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationExists => LearningPathFileExportStatus.DestinationExists,
                WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed => LearningPathFileExportStatus.DestinationNotAllowed,
                WorkspaceDatabaseFiles.TextFilePublicationStatus.Cancelled => LearningPathFileExportStatus.Cancelled,
                _ => LearningPathFileExportStatus.Failed
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return LearningPathFileExportStatus.Cancelled;
        }
        catch (Exception exception) when (exception is WorkspacePersistenceException or SqliteException or
                                               ArgumentException or IOException or UnauthorizedAccessException or
                                               NotSupportedException or System.Security.SecurityException)
        {
            return LearningPathFileExportStatus.Failed;
        }
    }, CancellationToken.None);

    Task<LearningSourceReferenceResult> IWorkspaceLearningSourceReferenceStore.ReadAsync(LearningSourceOwner owner,
        CancellationToken cancellationToken) => _learningSourceReferences.ReadAsync(owner, cancellationToken);

    Task<LearningSourceReferenceResult> IWorkspaceLearningSourceReferenceStore.SaveAsync(
        WorkspaceLearningSourceReferences expected, WorkspaceLearningSourceReferences replacement,
        CancellationToken cancellationToken) => _learningSourceReferences.SaveAsync(expected, replacement, cancellationToken);

    /// <summary>Updates editable exercise text only after matching the exact workspace-bound saved baseline.</summary>
    public async Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline,
        string prompt, string? solutionHint, CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateExerciseAsync(Id, baseline, prompt, solutionHint, cancellationToken).ConfigureAwait(false); }
        catch (LearningLessonNotFoundException) { throw; }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Creates one validated experiment in this explicitly opened workspace.</summary>
    public async Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default)
    {
        try { await _values.CreateResearchExperimentAsync(experiment, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Reads one experiment from this explicitly opened workspace, retaining its stored identifier.</summary>
    public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try { return _values.GetResearchExperiment(experimentId, cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Updates only an existing experiment's question in its workspace transaction.</summary>
    public async Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateResearchExperimentQuestionAsync(experimentId, question, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Updates only raw observation text in one workspace-bound experiment transaction.</summary>
    public async Task<ResearchExperiment?> UpdateResearchExperimentRawObservationsAsync(string experimentId,
        string expectedRawObservations, string rawObservations, CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateResearchExperimentRawObservationsAsync(experimentId, expectedRawObservations, rawObservations, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Updates only an existing experiment's setup in its workspace transaction.</summary>
    public async Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateResearchExperimentSetupAsync(experimentId, setup, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Updates only an existing experiment's software and data versions in its workspace transaction.</summary>
    public async Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId, string softwareVersion, string dataVersion,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateResearchExperimentVersionsAsync(experimentId, softwareVersion, dataVersion, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Updates only ordered reproduction steps in one workspace transaction.</summary>
    public async Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
        IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateResearchExperimentReproductionStepsAsync(experimentId, reproductionSteps, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Updates only ordered source references in one workspace transaction.</summary>
    public async Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
        IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateResearchExperimentSourceReferencesAsync(experimentId, sourceReferences, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    public async Task<ResearchExperiment?> UpdateResearchExperimentMeasureAsync(string experimentId, int measureIndex,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.UpdateResearchExperimentMeasureAsync(experimentId, measureIndex, expectedMeasures, measure, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Appends one measure when the ordered saved measure snapshot still matches.</summary>
    public async Task<ResearchExperiment?> AppendResearchExperimentMeasureAsync(string experimentId,
        IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
        CancellationToken cancellationToken = default)
    {
        try { return await _values.AppendResearchExperimentMeasureAsync(experimentId, expectedMeasures, measure, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }

    /// <summary>Lists validated experiments stored in this explicitly opened workspace.</summary>
    public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<ResearchExperiment>>(() =>
    {
        try { return _values.ListResearchExperiments(cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Executes caller writes atomically in the authoritative file; exceptions roll back.</summary>
    public Task WriteAsync(Action<MaiksB.Studio.Persistence.WorkspaceWriteSession> write, CancellationToken cancellationToken = default) =>
        _values.WriteAsync(write, cancellationToken);

    Task<EmbeddingCacheEntry?> IWorkspaceEmbeddingCacheStore.ReadEmbeddingAsync(
        EmbeddingCacheKey key, SourceGrant expected, CancellationToken token) => Task.Run(() =>
    {
        if (key.WorkspaceId != Id || !key.IsValid() || !key.Matches(expected)) return null;
        EmbeddingCacheEntry? value = null;
        try { _values.PublishWhileAuthorized(expected, () => { _indexWriteAdmission.AdmitTransaction(); value = new DerivedEmbeddingCacheStore(_databases.Index).Read(key, token); }); }
        catch (InvalidOperationException) { return null; }
        catch (SqliteException error) { throw WorkspaceDatabaseFiles.ExplainSqliteError(error); }
        token.ThrowIfCancellationRequested();
        return value;
    }, token);

    Task<IReadOnlyList<EmbeddingCacheEntry>?> IWorkspaceEmbeddingCacheStore.ListEmbeddingsAsync(
        string workspaceId, SourceGrant expected, string modelId, string modelRevision, int dimensions,
        CancellationToken token) => Task.Run<IReadOnlyList<EmbeddingCacheEntry>?>(() =>
    {
        if (workspaceId != Id || !expected.IsEnabled ||
            !MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(expected.SourceId, out _) || expected.Generation < 0 ||
            !Enum.IsDefined(expected.Formats) || !EmbeddingCacheKey.IsValidProfile(modelId, modelRevision, dimensions)) return null;
        IReadOnlyList<EmbeddingCacheEntry>? values = null;
        try
        {
            _values.PublishWhileAuthorized(expected, () =>
            {
                _indexWriteAdmission.AdmitTransaction();
                values = new DerivedEmbeddingCacheStore(_databases.Index).List(Id, expected,
                    modelId, modelRevision, dimensions, token);
            });
        }
        catch (InvalidOperationException) { return null; }
        catch (SqliteException error) { throw WorkspaceDatabaseFiles.ExplainSqliteError(error); }
        token.ThrowIfCancellationRequested();
        return values;
    }, token);

    Task<bool> IWorkspaceEmbeddingCacheStore.SaveEmbeddingAsync(
        EmbeddingCacheEntry entry, SourceGrant expected, CancellationToken token) => Task.Run(() =>
    {
        if (entry.Key.WorkspaceId != Id || !entry.Key.IsValid() || !entry.Key.Matches(expected)) return false;
        bool written = false;
        try { _values.PublishWhileAuthorized(expected, () => written = new DerivedEmbeddingCacheStore(_databases.Index)
            .Save(entry, token, _indexWriteAdmission.AdmitTransaction)); }
        catch (InvalidOperationException) { return false; }
        catch (SqliteException error) { throw WorkspaceDatabaseFiles.ExplainSqliteError(error); }
        return written;
    }, token);

    private static bool IsReserved(string? key) => key != null &&
        (key.StartsWith(DerivedEmbeddingCacheStore.Prefix, StringComparison.Ordinal) ||
         key.StartsWith(DerivedBacklinks.Prefix, StringComparison.Ordinal));

    Task<IReadOnlyList<IndexedOrigin>?> IBacklinkIndex.ReadOriginsAsync(SourceGrant grant, MarkdownScanResult scan,
        OpenedSourceDocumentIdentity target, CancellationToken token) => Task.Run(() =>
    {
        IReadOnlyList<IndexedOrigin>? result = null;
        if (target.WorkspaceId != Id || grant.SourceId != target.SourceId || !grant.IsEnabled) return null;
        try
        {
            result = DerivedBacklinks.Read(() =>
            {
                string? payload = null;
                _values.PublishWhileAuthorized(grant, () =>
                {
                    _indexWriteAdmission.AdmitTransaction();
                    payload = DerivedBacklinks.ReadPayload(_databases.Index, grant);
                });
                return payload;
            }, grant, scan, target, token);
        }
        catch (WorkspaceOwnerRetiredException) { return null; }
        catch (Exception error) when (error is InvalidOperationException or WorkspaceDatabaseException or
            SqliteException or System.Text.Json.JsonException) { return null; }
        token.ThrowIfCancellationRequested();
        return result;
    }, token);

    /// <summary>Adds or replaces one derived index entry, never workspace content.</summary>
    public Task SetIndexEntryAsync(string key, string value, CancellationToken cancellationToken = default) => IsReserved(key)
        ? throw new ArgumentException("Reserved derived cache key.", nameof(key)) : _derivedIndex.SetEntryAsync(key!, value, cancellationToken);

    /// <summary>Reads one derived index entry.</summary>
    public Task<string?> GetIndexEntryAsync(string key, CancellationToken cancellationToken = default) => IsReserved(key)
        ? throw new ArgumentException("Reserved derived cache key.", nameof(key)) : _derivedIndex.GetEntryAsync(key!, cancellationToken);

    /// <summary>Clears only derived entries atomically; workspace data remains untouched.</summary>
    public Task RebuildIndexAsync(CancellationToken cancellationToken = default) =>
        _derivedIndex.RebuildAsync(cancellationToken, _indexWriteAdmission.AdmitTransaction);

    /// <summary>Explicitly grants one source root in authoritative workspace storage.</summary>
    public Task GrantSourceAsync(string sourceId, string root, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        _values.CommitGrant(sourceId, root, MaxSourcesPerWorkspace, SourceFormats.Markdown, null, false,
            () => _derivedIndex.DeleteSearchRows(sourceId), cancellationToken);
    }, cancellationToken);

    public Task<SourceGrant?> TryGrantAsync(string workspaceId, SourceGrant? expected, string sourceId, string root,
        SourceFormats formats, CancellationToken cancellationToken) => Task.Run(() =>
    {
        EnsureWorkspace(workspaceId);
        return _values.CommitGrant(sourceId, root, MaxSourcesPerWorkspace, formats, expected, true,
            () => _derivedIndex.DeleteSearchRows(sourceId), cancellationToken);
    }, cancellationToken);

    Task<SourceAccessModeChangeResult> ISourceAccessModeStore.ChangeAccessModeAsync(string workspaceId,
        SourceGrant expected, SourceAccessMode mode, CancellationToken cancellationToken) => Task.Run(() =>
    {
        EnsureWorkspace(workspaceId);
        ArgumentNullException.ThrowIfNull(expected);
        if (!Enum.IsDefined(mode) || !Enum.IsDefined(expected.AccessMode) || !expected.IsEnabled ||
            expected.Generation < 0 || !Enum.IsDefined(expected.Formats))
            return new SourceAccessModeChangeResult(SourceAccessModeChangeStatus.StaleOrUnavailable);
        try { return _values.ChangeAccessMode(expected, mode, cancellationToken); }
        catch (SqliteException error) { throw WorkspaceDatabaseFiles.ExplainSqliteError(error); }
    }, cancellationToken);

    public Task DisableGrantAsync(SourceGrant expected, CancellationToken cancellationToken) => Task.Run(() =>
    {
        try { cancellationToken.ThrowIfCancellationRequested(); _values.DisableGrant(expected.SourceId, expected); }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Disables one source in the authoritative workspace database.</summary>
    public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try { cancellationToken.ThrowIfCancellationRequested(); _values.DisableGrant(sourceId); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Removes stale derived records after authoritative revocation; safe to retry.</summary>
    public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _values.CleanupIfDisabled(sourceId, () => _derivedIndex.DeleteSearchRows(sourceId))
                ? SourceIndexCleanupDisposition.Completed : SourceIndexCleanupDisposition.SkippedAfterReauthorization;
        }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    });

    /// <summary>Reads source IDs with indexed rows from the explicitly bound derived database.</summary>
    public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId,
        CancellationToken cancellationToken = default) => Task.Run<IReadOnlyCollection<string>>(() =>
    {
        EnsureSearchWorkspace(workspaceId);
        try { return _derivedIndex.GetIndexedSourceIds(cancellationToken); }
        catch (WorkspaceDatabaseException) { throw; }
        catch (SqliteException exception) { throw WorkspaceDatabaseFiles.ExplainSqliteError(exception); }
    }, cancellationToken);

    /// <summary>Replaces one source's derived records only after a complete scan of that same root.</summary>
    private Task IndexCompleteSourceAsync(string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        if (scan.Status != ScanStatus.Complete || scan.SourcePath is null) throw new InvalidOperationException("Nur ein vollständiger Scan darf abgeglichen werden.");
        if (scan.Grant is not { } grant || scan.WorkspaceId != Id || grant.SourceId != sourceId ||
            !SourcePathRules.SamePath(grant.Root, scan.SourcePath))
            throw new InvalidOperationException("Scan und Freigabequelle stimmen nicht überein.");
        var snapshot = scan with { Documents = Array.AsReadOnly(scan.Documents.ToArray()) };
        if (snapshot.Documents.Any(document => !MaiksB.Studio.Infrastructure.Sources.MarkdownSourceScanner.AllowsPath(document.RelativePath, grant.Formats)))
            throw new InvalidOperationException("Ungültiger Dokumentpfad.");
        var resolver = Infrastructure.Sources.MarkdownSourceScanner.ClaimResolver(scan, grant);
        var backlinks = DerivedBacklinks.Build(Id, grant, snapshot, resolver, cancellationToken);
        _values.PublishWhileAuthorized(grant, () =>
            _derivedIndex.IndexCompleteSource(sourceId, snapshot, backlinks, cancellationToken, _indexWriteAdmission.AdmitTransaction));
    }, cancellationToken);

    Task<IReadOnlyList<SourceGrant>> ISourceGrantStore.GetSourceGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) => Task.Run<IReadOnlyList<SourceGrant>>(() =>
    {
        EnsureWorkspace(workspaceId);
        return _values.GetGrants(cancellationToken);
    }, cancellationToken);

    Task ISourceGrantStore.GrantSourceAsync(string workspaceId, string sourceId, string root,
        CancellationToken cancellationToken)
    {
        EnsureWorkspace(workspaceId);
        return GrantSourceAsync(sourceId, root, cancellationToken);
    }

    async Task ISourceIndexer.IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
        CancellationToken cancellationToken)
    {
        EnsureWorkspace(workspaceId);
        try { await IndexCompleteSourceAsync(sourceId, scan, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException error)
        {
            throw new SourceIndexUnavailableException(error);
        }
    }

    /// <summary>Returns active grants from this workspace after checking the requested identity.</summary>
    public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => Task.Run<IReadOnlyCollection<string>>(() =>
    {
        EnsureSearchWorkspace(workspaceId);
        return GetEnabledSourceIds(cancellationToken);
    }, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) => Task.Run<IReadOnlyCollection<SearchGrantVersion>>(() =>
    {
        EnsureSearchWorkspace(workspaceId);
        return _values.GetEnabledSearchGrants(MaxSourcesPerWorkspace, cancellationToken);
    }, cancellationToken);

    /// <summary>Runs a bounded AND search within an explicit scope and rechecks active grants after querying.</summary>
    public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
        IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => Task.Run<IReadOnlyList<SearchHit>>(async () =>
    {
        EnsureSearchWorkspace(workspaceId);
        ArgumentNullException.ThrowIfNull(sourceScope);
        var expression = SearchExpression(query);
        SearchQueryRules.ValidateLimit(limit);
        var scope = sourceScope.ToHashSet(StringComparer.Ordinal);
        if (scope.Count == 0) return Array.Empty<SearchHit>();
        var initial = _values.GetEnabledGrants(cancellationToken).Where(g => scope.Contains(g.SourceId)).ToHashSet();
        var initiallyEnabled = initial.Select(g => g.SourceId).ToArray();
        if (initiallyEnabled.Length == 0) return Array.Empty<SearchHit>();
        var hits = _derivedIndex.Search(_workspaceId.Value, expression, limit, initiallyEnabled);
        if (SearchQueryCompletedOverride is { } queryCompleted)
            await queryCompleted(cancellationToken).ConfigureAwait(false);
        var currentlyEnabled = _values.GetEnabledGrants(cancellationToken).Where(initial.Contains)
            .Select(g => g.SourceId).ToHashSet(StringComparer.Ordinal);
        return hits.Where(hit => scope.Contains(hit.SourceId) && currentlyEnabled.Contains(hit.SourceId)).Take(limit).ToArray();
    }, cancellationToken);

    /// <summary>Explicit metadata-only adapter candidate for a future owner-authorized MCP session.
    /// Desktop search and the synthetic production MCP host remain unchanged.</summary>
    internal IScopeIsolatedSearchIndex CreateScopedMetadataIndex() => new ScopedMetadataIndex(this);

    private sealed class ScopedMetadataIndex(WorkspaceStore store) : IScopeIsolatedSearchIndex
    {
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken token)
            => store.GetEnabledSourceIdsAsync(workspaceId, token);
        public Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(string workspaceId, CancellationToken token)
            => store.GetEnabledSearchGrantsAsync(workspaceId, token);

        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken token) => Task.Run<IReadOnlyList<SearchHit>>(async () =>
        {
            store.EnsureSearchWorkspace(workspaceId);
            ArgumentNullException.ThrowIfNull(sourceScope);
            var expression = SearchExpression(query);
            SearchQueryRules.ValidateLimit(limit);
            var scope = sourceScope.ToHashSet(StringComparer.Ordinal);
            if (scope.Count > MaxSourcesPerWorkspace) throw new SearchScopeUnavailableException();
            var initial = store._values.GetEnabledGrants(token).Where(g => scope.Contains(g.SourceId)).ToHashSet();
            if (initial.Count != scope.Count) throw new SearchScopeUnavailableException();
            var hits = new ScopedMetadataFts(store._databases.Index).Search(workspaceId, expression, limit,
                initial.Select(g => g.SourceId).ToArray(), token);
            if (store.SearchQueryCompletedOverride is { } queryCompleted) await queryCompleted(token).ConfigureAwait(false);
            if (!initial.SetEquals(store._values.GetEnabledGrants(token).Where(g => scope.Contains(g.SourceId))))
                throw new SearchScopeUnavailableException();
            token.ThrowIfCancellationRequested();
            return hits;
        }, token);
    }

    private void EnsureWorkspace(string workspaceId)
    {
        if (!string.Equals(_workspaceId.Value, workspaceId, StringComparison.Ordinal))
            throw new InvalidOperationException("Der Suchadapter ist an einen anderen Workspace gebunden.");
    }

    private void EnsureSearchWorkspace(string workspaceId)
    {
        if (!string.Equals(_workspaceId.Value, workspaceId, StringComparison.Ordinal))
            throw new SearchWorkspaceMismatchException();
    }

    /// <summary>Returns enabled grants for the concrete SQLite integration observation.</summary>
    internal Task<IReadOnlyList<SourceGrant>> ReadEnabledGrantsForTestAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<SourceGrant>>(() =>
        _values.GetEnabledGrants(cancellationToken), cancellationToken);

    private IReadOnlyList<string> GetEnabledSourceIds(CancellationToken cancellationToken) =>
        _values.GetEnabledSourceIds(MaxSourcesPerWorkspace, cancellationToken);

    void IWorkspaceIndexWriteRetirement.RetireIndexWrites() => _indexWriteAdmission.Retire();
    private static string SearchExpression(string query) =>
        string.Join(" AND ", SearchQueryRules.ValidateQuery(query).Select(term => "\"" + term + "\""));

    /// <summary>Runs database I/O off the caller/UI thread through Task.Run APIs.</summary>
    internal string WorkspaceFilePath => _databases.WorkspaceFilePath;

}
