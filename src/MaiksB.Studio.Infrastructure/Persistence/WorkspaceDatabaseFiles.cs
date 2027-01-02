using Microsoft.Data.Sqlite;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Persistence;

/// <summary>Owns the two role-bound SQLite files and their shared connection/schema policy.</summary>
internal sealed class WorkspaceDatabaseFiles
{
    internal enum DatabaseKind { Workspace, Index }
    private const int SchemaVersion = 10;
    private const int PreviousSchemaVersion = 7;
    private const int PreviousRevisionSchemaVersion = 6;
    private const int PreviousSchemaWithoutNotesVersion = 4;
    private const int PreviousBookmarkSchemaVersion = 3;
    private const int LegacySchemaVersion = 1;
    private const string NotesTableDdl = "CREATE TABLE notes (note_id TEXT PRIMARY KEY NOT NULL, content TEXT NOT NULL CHECK(length(content) <= 1000000), created_utc_ticks INTEGER NOT NULL, updated_utc_ticks INTEGER NOT NULL CHECK(updated_utc_ticks >= created_utc_ticks), revision INTEGER NOT NULL CHECK(revision >= 0), source_workspace_id TEXT, source_id TEXT, source_relative_path TEXT, source_revision TEXT, CHECK((source_workspace_id IS NULL AND source_id IS NULL AND source_relative_path IS NULL AND source_revision IS NULL) OR (source_workspace_id IS NOT NULL AND source_id IS NOT NULL AND source_relative_path IS NOT NULL AND source_revision IS NOT NULL)));";
    private const string LearningPathsTableDdl = "CREATE TABLE learning_paths (path_id TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 120), created_utc_ticks INTEGER NOT NULL);";
    private static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(2);
    private readonly string _workspacePath;
    private readonly string _indexPath;
    private readonly string _managedRoot;
    private readonly WorkspaceId _workspaceId;

    private WorkspaceDatabaseFiles(string workspacePath, string indexPath, string managedRoot, WorkspaceId workspaceId)
    {
        _workspacePath = workspacePath;
        _indexPath = indexPath;
        _managedRoot = managedRoot;
        _workspaceId = workspaceId;
        Workspace = new WorkspaceRole(this);
        Index = new IndexRole(this);
    }

    internal string ManagedRoot => _managedRoot;
    internal WorkspaceRole Workspace { get; }
    internal IndexRole Index { get; }

    internal sealed class WorkspaceRole(WorkspaceDatabaseFiles databases) : IWorkspaceDatabaseOpener
    {
        public SqliteConnection Open() => databases.OpenVerified(databases._workspacePath, DatabaseKind.Workspace);
    }

    internal sealed class IndexRole(WorkspaceDatabaseFiles databases) : IIndexDatabaseOpener
    {
        public SqliteConnection Open() => databases.OpenVerified(databases._indexPath, DatabaseKind.Index);
    }

    internal static WorkspaceDatabaseFiles OpenAndInitialize(string localDataRoot, WorkspaceId workspaceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(localDataRoot);
        if (string.IsNullOrEmpty(workspaceId.Value))
            throw new ArgumentException("Eine gültige Workspace-ID ist erforderlich.", nameof(workspaceId));
        var managedRoot = Path.GetFullPath(localDataRoot);
        var directory = Path.Combine(managedRoot, workspaceId.Value);
        Directory.CreateDirectory(directory);
        var workspacePath = Path.Combine(directory, "workspace.sqlite");
        var indexPath = Path.Combine(directory, "index.sqlite");
        if (File.Exists(workspacePath)) ValidateDatabase(workspacePath, workspaceId, DatabaseKind.Workspace);
        if (File.Exists(indexPath)) ValidateDatabase(indexPath, workspaceId, DatabaseKind.Index);
        Initialize(workspacePath, workspaceId, DatabaseKind.Workspace, cancellationToken);
        Initialize(indexPath, workspaceId, DatabaseKind.Index, cancellationToken);
        return new WorkspaceDatabaseFiles(workspacePath, indexPath, managedRoot, workspaceId);
    }

    internal string WorkspaceFilePath => _workspacePath;

    /// <summary>Copies only the validated authoritative database to a same-directory temporary file.</summary>
    internal WorkspaceSnapshotResult CreateWorkspaceSnapshot(string destinationPath,
        CancellationToken cancellationToken, Action? afterValidation = null)
    {
        string? temporaryPath = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(destinationPath))
                return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Failed);

            var fullDestination = Path.GetFullPath(destinationPath);
            if (IsInsideManagedRoot(_managedRoot, fullDestination))
                return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.DestinationNotAllowed);
            if (File.Exists(fullDestination))
                return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.DestinationExists);
            var directory = Path.GetDirectoryName(fullDestination);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Failed);

            var stagingPath = Path.Combine(directory, $".maiksb-snapshot-{Guid.NewGuid():N}.tmp");
            using (CreateSnapshotStagingFile(stagingPath))
            {
                // Only this successful CreateNew makes the path ours to remove in finally.
                temporaryPath = stagingPath;
            }

            using (var source = Workspace.Open())
            using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = temporaryPath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
                DefaultTimeout = (int)BusyTimeout.TotalSeconds
            }.ToString()))
            {
                destination.Open();
                source.BackupDatabase(destination);
            }

            cancellationToken.ThrowIfCancellationRequested();
            ValidateSnapshot(temporaryPath);
            cancellationToken.ThrowIfCancellationRequested();
            afterValidation?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (!NoReplaceFilePublisher.TryPublish(temporaryPath, fullDestination))
                return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.DestinationExists);
            // The destination is published; finally removes only this call's staging link best effort.
            return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Created);
        }
        catch (OperationCanceledException)
        {
            return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Cancelled);
        }
        catch (ArgumentException exception) when (exception.ParamName is "path" or "destinationPath")
        {
            return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Failed);
        }
        catch (Exception exception) when (exception is WorkspaceDatabaseException or SqliteException or
                                               IOException or UnauthorizedAccessException or
                                               NotSupportedException or System.Security.SecurityException)
        {
            // This boundary exposes only a safe status; adapter diagnostics never enter Core/UI results.
            return new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Failed);
        }
        finally
        {
            if (temporaryPath is not null) DeleteSnapshotTemporaryFiles(temporaryPath);
        }
    }

    private static void DeleteTextExportTemporaryFile(string path, Action? beforeDelete = null)
    {
        try
        {
            beforeDelete?.Invoke();
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
    }

    internal enum TextFilePublicationStatus { Exported, DestinationExists, DestinationNotAllowed, Cancelled, Failed, NotAuthorized, OutcomeUnknown, Unsupported }

    /// <summary>Publishes only the supplied authoritative note text to a caller-selected Markdown file.</summary>
    internal WorkspaceNoteMarkdownExportResult ExportWorkspaceNoteMarkdown(WorkspaceNote note,
        string destinationPath, IReadOnlyList<SourceGrant> grants, CancellationToken cancellationToken,
        Action? afterStaging = null, Action? afterPublicationBeforeCleanup = null) =>
        new(PublishWorkspaceText(note.Content, destinationPath, grants, cancellationToken,
            [".md", ".markdown"], ".maiksb-note-export-", afterStaging, afterPublicationBeforeCleanup) switch
        {
            TextFilePublicationStatus.Exported => WorkspaceNoteMarkdownExportStatus.Exported,
            TextFilePublicationStatus.DestinationExists => WorkspaceNoteMarkdownExportStatus.DestinationExists,
            TextFilePublicationStatus.DestinationNotAllowed => WorkspaceNoteMarkdownExportStatus.DestinationNotAllowed,
            TextFilePublicationStatus.Cancelled => WorkspaceNoteMarkdownExportStatus.Cancelled,
            _ => WorkspaceNoteMarkdownExportStatus.Failed
        });

    // Windows accepts both separators in UNC roots, including mixed forms.
    // These are rejected lexically, without resolving or contacting a network host.
    internal static bool HasWindowsUncOrDevicePrefix(string path) =>
        path.Length >= 2 && IsWindowsPathSeparator(path[0]) && IsWindowsPathSeparator(path[1]);

    internal static bool IsNormalWindowsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        IsWindowsPathSeparator(path[2]) && path.AsSpan(2).IndexOf(':') < 0;

    private static bool IsWindowsPathSeparator(char character) => character is '/' or '\\';

    internal MarkdownDraftCopyStatus PublishMarkdownDraftCopy(byte[] bytes, string destinationPath,
        IReadOnlyList<SourceGrant> grants, CancellationToken token, Func<bool> mayPublish, Action? afterStaging,
        Func<Func<TextFilePublicationStatus>, TextFilePublicationStatus> publishUnderGrant) =>
        PublishWorkspaceBytes(bytes, destinationPath, grants, token, [".md", ".markdown", ".mdown"],
            ".maiksb-draft-copy-", afterStaging, null, mayPublish, requireCheckedParent: true, publishUnderGrant) switch
        {
            TextFilePublicationStatus.Exported => MarkdownDraftCopyStatus.Exported,
            TextFilePublicationStatus.DestinationExists => MarkdownDraftCopyStatus.DestinationExists,
            TextFilePublicationStatus.DestinationNotAllowed => MarkdownDraftCopyStatus.DestinationNotAllowed,
            TextFilePublicationStatus.NotAuthorized => MarkdownDraftCopyStatus.NotAuthorized,
            TextFilePublicationStatus.OutcomeUnknown => MarkdownDraftCopyStatus.OutcomeUnknown,
            TextFilePublicationStatus.Unsupported => MarkdownDraftCopyStatus.Unsupported,
            TextFilePublicationStatus.Cancelled => MarkdownDraftCopyStatus.Cancelled,
            _ => MarkdownDraftCopyStatus.Failed
        };

    /// <summary>Publishes validated local text into one explicitly selected file without replacement.</summary>
    internal TextFilePublicationStatus PublishWorkspaceText(string text, string destinationPath,
        IReadOnlyList<SourceGrant> grants, CancellationToken cancellationToken, string[] extensions,
        string stagingPrefix, Action? afterStaging = null, Action? afterPublicationBeforeCleanup = null) =>
        PublishWorkspaceBytes(new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text),
            destinationPath, grants, cancellationToken, extensions, stagingPrefix, afterStaging, afterPublicationBeforeCleanup);

    private TextFilePublicationStatus PublishWorkspaceBytes(byte[] content, string destinationPath,
        IReadOnlyList<SourceGrant> grants, CancellationToken cancellationToken, string[] extensions,
        string stagingPrefix, Action? afterStaging, Action? afterPublicationBeforeCleanup,
        Func<bool>? mayPublish = null, bool requireCheckedParent = false,
        Func<Func<TextFilePublicationStatus>, TextFilePublicationStatus>? publishUnderGrant = null)
    {
        string? temporaryPath = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(destinationPath) ||
                !extensions.Contains(Path.GetExtension(destinationPath), StringComparer.OrdinalIgnoreCase))
                return TextFilePublicationStatus.Failed;

            // Network shares are not an export route. Mounted filesystems cannot be identified reliably here.
            if (destinationPath.StartsWith("\\\\", StringComparison.Ordinal) ||
                destinationPath.StartsWith("//", StringComparison.Ordinal) ||
                (OperatingSystem.IsWindows() && HasWindowsUncOrDevicePrefix(destinationPath)))
                return TextFilePublicationStatus.DestinationNotAllowed;

            var fullDestination = Path.GetFullPath(destinationPath);
            if (IsInsideManagedRoot(_managedRoot, fullDestination) ||
                grants.Any(grant => SourcePathRules.Overlaps(grant.Root, fullDestination)))
                return TextFilePublicationStatus.DestinationNotAllowed;
            if (File.Exists(fullDestination))
                return TextFilePublicationStatus.DestinationExists;
            var directory = Path.GetDirectoryName(fullDestination);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return TextFilePublicationStatus.Failed;

            if (requireCheckedParent)
            {
                if (!Path.IsPathFullyQualified(destinationPath) || content.LongLength > new MarkdownScanLimits().MaxFileBytes ||
                    !MarkdownEditPathPolicy.IsAllowed(Path.GetRelativePath(Path.GetPathRoot(fullDestination)!, fullDestination)
                        .Replace(Path.DirectorySeparatorChar, '/'))) return TextFilePublicationStatus.DestinationNotAllowed;
                MaiksB.Studio.Infrastructure.Sources.MarkdownSourceScanner.ValidateExplicitRoot(directory);
                if (mayPublish?.Invoke() != true) return TextFilePublicationStatus.NotAuthorized;
                return MaiksB.Studio.Infrastructure.Sources.UnixMarkdownTarget.IsSupported && publishUnderGrant is not null
                    ? UnixMarkdownCopyPublisher.Publish(Path.GetDirectoryName(_workspacePath)!, directory, Path.GetFileName(fullDestination), content,
                        mayPublish, cancellationToken, afterStaging, publishUnderGrant)
                    : TextFilePublicationStatus.Unsupported;
            }
            var stagingPath = Path.Combine(directory, $"{stagingPrefix}{Guid.NewGuid():N}.tmp");
            using (var staging = CreateSnapshotStagingFile(stagingPath))
            {
                temporaryPath = stagingPath;
                staging.Write(content);
                staging.Flush(flushToDisk: true);
            }

            afterStaging?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (requireCheckedParent) MaiksB.Studio.Infrastructure.Sources.MarkdownSourceScanner.ValidateExplicitRoot(directory);
            if (mayPublish is not null && !mayPublish()) return TextFilePublicationStatus.NotAuthorized;
            cancellationToken.ThrowIfCancellationRequested();
            if (!NoReplaceFilePublisher.TryPublish(temporaryPath, fullDestination))
                return TextFilePublicationStatus.DestinationExists;
            var publishedStagingPath = temporaryPath;
            temporaryPath = null;
            // Publication is committed. Cleanup is best-effort and cannot turn success into failure.
            DeleteTextExportTemporaryFile(publishedStagingPath, afterPublicationBeforeCleanup);
            return TextFilePublicationStatus.Exported;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return TextFilePublicationStatus.Cancelled;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or
                                               NotSupportedException or DllNotFoundException or EntryPointNotFoundException or
                                               System.Security.SecurityException)
        {
            return TextFilePublicationStatus.Failed;
        }
        finally
        {
            if (temporaryPath is not null) DeleteTextExportTemporaryFile(temporaryPath);
        }
    }

    private static void DeleteSnapshotTemporaryFiles(string path)
    {
        foreach (var candidate in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            try { if (File.Exists(candidate)) File.Delete(candidate); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }
    }

    private static FileStream CreateSnapshotStagingFile(string path)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    private static bool IsInsideManagedRoot(string managedRoot, string targetPath)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(managedRoot));
        var target = Path.GetFullPath(targetPath);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (string.Equals(root, target, comparison)) return true;
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return target.StartsWith(prefix, comparison);
    }

    private void ValidateSnapshot(string path)
        => ValidateWorkspaceSnapshotReadOnly(path, _workspaceId, allowPreviousVersion: false);

    /// <summary>Read-only validation of one supported workspace-role snapshot bound to its stored identity.</summary>
    /// <remarks>This internal verifier supports the snapshot publication check and isolated persistence tests;
    /// it does not open a workspace, create an index, or activate a resource owner.</remarks>
    internal static void ValidateWorkspaceSnapshotReadOnly(string path, WorkspaceId workspaceId, bool allowPreviousVersion = true)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
            throw new WorkspaceDatabaseException("Die Snapshot-Datei ist leer oder fehlt.");
        using var connection = Open(path, SqliteOpenMode.ReadOnly);
        var version = ReadSchemaVersion(connection);
        if (version != SchemaVersion && !(allowPreviousVersion && version is 8 or 9)) throw UnsupportedSchema(version);
        ValidateCurrentSchema(connection, workspaceId, DatabaseKind.Workspace);
    }

    internal static void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length > 256) throw new ArgumentException("Der Schlüssel ist zu lang.", nameof(key));
    }
    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = (int)BusyTimeout.TotalSeconds
        }.ToString());
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA busy_timeout = {(int)BusyTimeout.TotalMilliseconds}; PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private SqliteConnection OpenVerified(string path, DatabaseKind expectedKind)
    {
        try
        {
            var connection = Open(path, SqliteOpenMode.ReadWrite);
            try
            {
                var version = ReadSchemaVersion(connection);
                if (version != SchemaVersion)
                    throw UnsupportedSchema(version);
                ValidateCurrentSchema(connection, _workspaceId, expectedKind);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (WorkspaceDatabaseException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            throw ExplainSqliteError(exception);
        }
    }

    private static void ValidateDatabase(string path, WorkspaceId id, DatabaseKind kind)
    {
        // A zero-byte file is demonstrably empty. SQLite will initialize it after the pair preflight.
        if (new FileInfo(path).Length == 0) return;
        try
        {
            using var connection = Open(path, SqliteOpenMode.ReadOnly);
            var version = ReadSchemaVersion(connection);
            if (version > SchemaVersion) throw UnsupportedSchema(version);
            if (version == 0)
            {
                var objects = ReadSchemaObjects(connection);
                if (objects.Count != 0)
                    throw new WorkspaceDatabaseException("Die vorhandene SQLite-Datei enthält bereits eigene Tabellen oder Objekte, aber keine Studio-Schemamarkierung. Sie wurde nicht geändert.");
                return;
            }

            using var transaction = connection.BeginTransaction(deferred: true);
            if (version == LegacySchemaVersion)
                ValidateLegacySchema(connection, transaction, id, kind);
            else if (version is 8 or 9 or SchemaVersion)
                ValidateCurrentSchema(connection, transaction, id, kind);
            else if (version == PreviousSchemaVersion)
                ValidateVersionSevenSchema(connection, transaction, id, kind);
            else if (version == PreviousRevisionSchemaVersion)
                ValidateVersionSixSchema(connection, transaction, id, kind);
            else if (version == 5)
                ValidateVersionFiveSchema(connection, transaction, id, kind);
            else if (version == PreviousSchemaWithoutNotesVersion)
                ValidateVersionFourSchema(connection, transaction, id, kind);
            else if (version == PreviousBookmarkSchemaVersion)
                ValidateVersionThreeSchema(connection, transaction, id, kind);
            else if (version == 2)
                ValidateVersionTwoSchema(connection, transaction, id, kind);
            else
                throw UnsupportedSchema(version);
            transaction.Commit();
        }
        catch (WorkspaceDatabaseException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            throw ExplainSqliteError(exception);
        }
    }

    private static void Initialize(string path, WorkspaceId id, DatabaseKind kind, CancellationToken token)
    {
        try
        {
            using var connection = Open(path, SqliteOpenMode.ReadWriteCreate);
            Initialize(connection, id, kind, token);
        }
        catch (WorkspaceDatabaseException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            throw ExplainSqliteError(exception);
        }
    }

    /// <summary>Initializes or upgrades one already-open, role-bound SQLite file in one transaction.</summary>
    /// <remarks>The production path opens this connection through the fixed per-role path; this overload
    /// keeps the exact transaction body testable on one concrete SQLite handle.</remarks>
    internal static void Initialize(SqliteConnection connection, WorkspaceId id, DatabaseKind kind, CancellationToken token = default)
    {
        try
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            var version = ReadSchemaVersion(connection, transaction);
            if (version > SchemaVersion) throw UnsupportedSchema(version);

            if (version == 0)
            {
                var objects = ReadSchemaObjects(connection, transaction);
                if (objects.Count != 0)
                    throw new WorkspaceDatabaseException("Die vorhandene SQLite-Datei enthält bereits eigene Tabellen oder Objekte, aber keine Studio-Schemamarkierung. Sie wurde nicht geändert.");

                Execute(connection, transaction,
                    "CREATE TABLE workspace_identity (id TEXT NOT NULL, kind TEXT NOT NULL);" +
                    (kind == DatabaseKind.Workspace
                    ? "CREATE TABLE workspace_values (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); CREATE TABLE source_grants (source_id TEXT PRIMARY KEY NOT NULL, root TEXT NOT NULL, enabled INTEGER NOT NULL CHECK(enabled IN (0,1))); CREATE TABLE bookmarks (workspace_id TEXT NOT NULL, source_id TEXT NOT NULL, relative_path TEXT NOT NULL, revision TEXT NOT NULL, PRIMARY KEY(workspace_id,source_id,relative_path));" + NotesTableDdl + LearningPathsTableDdl
                        : "CREATE TABLE index_entries (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61');"));
                Execute(connection, transaction,
                    "INSERT INTO workspace_identity(id, kind) VALUES($id, $kind);",
                    ("$id", id.Value), ("$kind", KindName(kind)));
            }
            else if (version == LegacySchemaVersion)
            {
                // Version 1 had no role marker. Infer it only from the complete, known legacy table set.
                ValidateLegacySchema(connection, transaction, id, kind);
                Execute(connection, transaction,
                    "ALTER TABLE workspace_identity ADD COLUMN kind TEXT NOT NULL DEFAULT 'workspace';");
                Execute(connection, transaction,
                    "UPDATE workspace_identity SET kind = $kind;", ("$kind", KindName(kind)));
                Execute(connection, transaction, kind == DatabaseKind.Workspace
                    ? "CREATE TABLE source_grants (source_id TEXT PRIMARY KEY NOT NULL, root TEXT NOT NULL, enabled INTEGER NOT NULL CHECK(enabled IN (0,1))); CREATE TABLE bookmarks (workspace_id TEXT NOT NULL, source_id TEXT NOT NULL, relative_path TEXT NOT NULL, revision TEXT NOT NULL, PRIMARY KEY(workspace_id,source_id,relative_path));" + NotesTableDdl + LearningPathsTableDdl
                    : "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61');");
            }
            else if (version is 8 or 9 or SchemaVersion)
            {
                ValidateCurrentSchema(connection, transaction, id, kind);
            }
            else if (version == PreviousSchemaVersion)
            {
                ValidateVersionSevenSchema(connection, transaction, id, kind);
                if (kind == DatabaseKind.Workspace) Execute(connection, transaction, LearningPathsTableDdl);
            }
            else if (version == PreviousRevisionSchemaVersion)
            {
                ValidateVersionSixSchema(connection, transaction, id, kind);
                if (kind == DatabaseKind.Workspace) MigrateNotesToSeven(connection, transaction);
                if (kind == DatabaseKind.Workspace) Execute(connection, transaction, LearningPathsTableDdl);
            }
            else if (version == 5)
            {
                ValidateVersionFiveSchema(connection, transaction, id, kind);
                if (kind == DatabaseKind.Workspace)
                {
                    Execute(connection, transaction,
                        "ALTER TABLE notes ADD COLUMN revision INTEGER NOT NULL DEFAULT 0 CHECK(revision >= 0);");
                    MigrateNotesToSeven(connection, transaction);
                    Execute(connection, transaction, LearningPathsTableDdl);
                }
            }
            else if (version == 2)
            {
                ValidateVersionTwoSchema(connection, transaction, id, kind);
                Execute(connection, transaction, kind == DatabaseKind.Workspace
                    ? "CREATE TABLE source_grants (source_id TEXT PRIMARY KEY NOT NULL, root TEXT NOT NULL, enabled INTEGER NOT NULL CHECK(enabled IN (0,1))); CREATE TABLE bookmarks (workspace_id TEXT NOT NULL, source_id TEXT NOT NULL, relative_path TEXT NOT NULL, revision TEXT NOT NULL, PRIMARY KEY(workspace_id,source_id,relative_path));" + NotesTableDdl + LearningPathsTableDdl
                    : "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61');");
            }
            else if (version == PreviousSchemaWithoutNotesVersion)
            {
                ValidateVersionFourSchema(connection, transaction, id, kind);
                if (kind == DatabaseKind.Workspace)
                    Execute(connection, transaction, NotesTableDdl + LearningPathsTableDdl);
            }
            else if (version == PreviousBookmarkSchemaVersion)
            {
                ValidateVersionThreeSchema(connection, transaction, id, kind);
                if (kind == DatabaseKind.Workspace)
                    Execute(connection, transaction,
                        "CREATE TABLE bookmarks (workspace_id TEXT NOT NULL, source_id TEXT NOT NULL, relative_path TEXT NOT NULL, revision TEXT NOT NULL, PRIMARY KEY(workspace_id,source_id,relative_path));" + NotesTableDdl + LearningPathsTableDdl);
            }
            else
            {
                throw UnsupportedSchema(version);
            }

            if (version < SchemaVersion)
            {
                if (kind == DatabaseKind.Workspace && version < 9)
                    Execute(connection, transaction, """
                        ALTER TABLE source_grants ADD COLUMN formats INTEGER NOT NULL DEFAULT 0 CHECK(formats IN (0,1));
                        ALTER TABLE source_grants ADD COLUMN generation INTEGER NOT NULL DEFAULT 0
                            CHECK(typeof(generation)='integer' AND generation>=0);
                        """);
                if (kind == DatabaseKind.Workspace)
                    Execute(connection, transaction, """
                        ALTER TABLE source_grants ADD COLUMN access_mode INTEGER NOT NULL DEFAULT 0
                            CHECK(typeof(access_mode)='integer' AND access_mode IN (0,1)
                                AND (enabled=1 OR access_mode=0));
                        """);
                Execute(connection, transaction, $"PRAGMA user_version = {SchemaVersion};");
                ValidateCurrentSchema(connection, transaction, id, kind);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch (WorkspaceDatabaseException)
        {
            throw;
        }
        catch (SqliteException exception)
        {
            throw ExplainSqliteError(exception);
        }
    }

    private static void ValidateLegacySchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, "workspace_identity", "id");
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        EnsureObjectSet(connection, transaction, "workspace_identity", expectedTable);
        EnsureIdentity(connection, transaction, id, kind, isLegacy: true);
    }

    private static void ValidateCurrentSchema(SqliteConnection connection, WorkspaceId id, DatabaseKind kind) =>
        ValidateCurrentSchema(connection, null, id, kind);

    private static void ValidateVersionSevenSchema(SqliteConnection connection, SqliteTransaction? transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        var expected = kind == DatabaseKind.Workspace
            ? new[] { "workspace_identity", expectedTable, "source_grants", "bookmarks", "notes" }
            : new[] { "workspace_identity", expectedTable, "search_fts", "search_fts_config", "search_fts_content", "search_fts_data", "search_fts_docsize", "search_fts_idx" };
        var actual = ReadSchemaObjects(connection, transaction);
        if (actual.Any(item => item.Type != "table" || !expected.Contains(item.Name, StringComparer.Ordinal)) ||
            expected.Any(name => !actual.Any(item => item.Name == name)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
        if (kind == DatabaseKind.Workspace)
        {
            EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled");
            EnsureColumns(connection, transaction, "bookmarks", "workspace_id", "source_id", "relative_path", "revision");
            EnsureColumns(connection, transaction, "notes", "note_id", "content", "created_utc_ticks", "updated_utc_ticks", "revision", "source_workspace_id", "source_id", "source_relative_path", "source_revision");
            ValidateNoteReferences(connection, transaction, id);
        }
        else EnsureColumns(connection, transaction, "search_fts", "source_id", "relative_path", "revision", "content");
    }

    private static void ValidateCurrentSchema(SqliteConnection connection, SqliteTransaction? transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        var expected = kind == DatabaseKind.Workspace
            ? new[] { "workspace_identity", expectedTable, "source_grants", "bookmarks", "notes", "learning_paths" }
            : new[] { "workspace_identity", expectedTable, "search_fts", "search_fts_config", "search_fts_content", "search_fts_data", "search_fts_docsize", "search_fts_idx" };
        var actual = ReadSchemaObjects(connection, transaction);
        if (actual.Any(item => item.Type != "table" || !expected.Contains(item.Name, StringComparer.Ordinal)) ||
            expected.Any(name => !actual.Any(item => item.Name == name)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
        if (kind == DatabaseKind.Workspace)
        {
            if (ReadSchemaVersion(connection, transaction) == 8)
                EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled");
            else
            {
                if (ReadSchemaVersion(connection, transaction) == SchemaVersion)
                    EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled", "formats", "generation", "access_mode");
                else
                    EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled", "formats", "generation");
                using var check = connection.CreateCommand();
                check.Transaction = transaction;
                check.CommandText = """
                    SELECT 1 FROM source_grants WHERE typeof(formats)<>'integer' OR formats NOT IN (0,1)
                        OR typeof(generation)<>'integer' OR generation<0 LIMIT 1;
                    """;
                if (check.ExecuteScalar() is not null)
                    throw new WorkspaceDatabaseException("Ungültige Quellenfreigabe.");
            }
            if (ReadSchemaVersion(connection, transaction) == SchemaVersion)
            {
                using var access = connection.CreateCommand();
                access.Transaction = transaction;
                access.CommandText = """
                    SELECT 1 FROM source_grants WHERE typeof(access_mode)<>'integer' OR access_mode NOT IN (0,1)
                        OR (access_mode=1 AND (typeof(enabled)<>'integer' OR enabled<>1)) LIMIT 1;
                    """;
                if (access.ExecuteScalar() is not null)
                    throw new WorkspaceDatabaseException("Ungültiger Quellenzugriffsmodus.");
            }
            EnsureColumns(connection, transaction, "bookmarks", "workspace_id", "source_id", "relative_path", "revision");
            EnsureColumns(connection, transaction, "notes", "note_id", "content", "created_utc_ticks", "updated_utc_ticks", "revision", "source_workspace_id", "source_id", "source_relative_path", "source_revision");
            EnsureColumns(connection, transaction, "learning_paths", "path_id", "name", "created_utc_ticks");
            ValidateNoteReferences(connection, transaction, id);
        }
        else
        {
            EnsureColumns(connection, transaction, "search_fts", "source_id", "relative_path", "revision", "content");
        }
    }

    private static void ValidateNoteReferences(SqliteConnection connection, SqliteTransaction? transaction,
        WorkspaceId workspaceId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT source_workspace_id,source_id,source_relative_path,source_revision FROM notes WHERE source_workspace_id IS NOT NULL OR source_id IS NOT NULL OR source_relative_path IS NOT NULL OR source_revision IS NOT NULL;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2) || reader.IsDBNull(3) ||
                !WorkspaceId.TryParse(reader.GetString(0), out var savedWorkspace) || savedWorkspace != workspaceId ||
                !BookmarkReference.TryCreate(savedWorkspace, reader.GetString(1), reader.GetString(2), reader.GetString(3), out _))
                throw new WorkspaceDatabaseException("Die Workspace-Datenbank enthält eine ungültige optionale Notizreferenz.");
        }
    }

    private static void ValidateVersionSixSchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        var expected = kind == DatabaseKind.Workspace
            ? new[] { "workspace_identity", expectedTable, "source_grants", "bookmarks", "notes" }
            : new[] { "workspace_identity", expectedTable, "search_fts", "search_fts_config", "search_fts_content", "search_fts_data", "search_fts_docsize", "search_fts_idx" };
        var actual = ReadSchemaObjects(connection, transaction);
        if (actual.Any(item => item.Type != "table" || !expected.Contains(item.Name, StringComparer.Ordinal)) ||
            expected.Any(name => !actual.Any(item => item.Name == name)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
        if (kind == DatabaseKind.Workspace)
        {
            EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled");
            EnsureColumns(connection, transaction, "bookmarks", "workspace_id", "source_id", "relative_path", "revision");
            EnsureColumns(connection, transaction, "notes", "note_id", "content", "created_utc_ticks", "updated_utc_ticks", "revision");
        }
        else EnsureColumns(connection, transaction, "search_fts", "source_id", "relative_path", "revision", "content");
    }

    private static void MigrateNotesToSeven(SqliteConnection connection, SqliteTransaction transaction)
    {
        Execute(connection, transaction, "CREATE TABLE notes_v7 (note_id TEXT PRIMARY KEY NOT NULL, content TEXT NOT NULL CHECK(length(content) <= 1000000), created_utc_ticks INTEGER NOT NULL, updated_utc_ticks INTEGER NOT NULL CHECK(updated_utc_ticks >= created_utc_ticks), revision INTEGER NOT NULL CHECK(revision >= 0), source_workspace_id TEXT, source_id TEXT, source_relative_path TEXT, source_revision TEXT, CHECK((source_workspace_id IS NULL AND source_id IS NULL AND source_relative_path IS NULL AND source_revision IS NULL) OR (source_workspace_id IS NOT NULL AND source_id IS NOT NULL AND source_relative_path IS NOT NULL AND source_revision IS NOT NULL))); INSERT INTO notes_v7(note_id,content,created_utc_ticks,updated_utc_ticks,revision) SELECT note_id,content,created_utc_ticks,updated_utc_ticks,revision FROM notes; DROP TABLE notes; ALTER TABLE notes_v7 RENAME TO notes;");
    }

    private static void ValidateVersionFiveSchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        var expected = kind == DatabaseKind.Workspace
            ? new[] { "workspace_identity", expectedTable, "source_grants", "bookmarks", "notes" }
            : new[] { "workspace_identity", expectedTable, "search_fts", "search_fts_config", "search_fts_content", "search_fts_data", "search_fts_docsize", "search_fts_idx" };
        var actual = ReadSchemaObjects(connection, transaction);
        if (actual.Any(item => item.Type != "table" || !expected.Contains(item.Name, StringComparer.Ordinal)) ||
            expected.Any(name => !actual.Any(item => item.Name == name)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
        if (kind == DatabaseKind.Workspace)
        {
            EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled");
            EnsureColumns(connection, transaction, "bookmarks", "workspace_id", "source_id", "relative_path", "revision");
            EnsureColumns(connection, transaction, "notes", "note_id", "content", "created_utc_ticks", "updated_utc_ticks");
        }
        else EnsureColumns(connection, transaction, "search_fts", "source_id", "relative_path", "revision", "content");
    }

    private static void ValidateVersionFourSchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        var expected = kind == DatabaseKind.Workspace
            ? new[] { "workspace_identity", expectedTable, "source_grants", "bookmarks" }
            : new[] { "workspace_identity", expectedTable, "search_fts", "search_fts_config", "search_fts_content", "search_fts_data", "search_fts_docsize", "search_fts_idx" };
        var actual = ReadSchemaObjects(connection, transaction);
        if (actual.Any(item => item.Type != "table" || !expected.Contains(item.Name, StringComparer.Ordinal)) ||
            expected.Any(name => !actual.Any(item => item.Name == name)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
        if (kind == DatabaseKind.Workspace)
        {
            EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled");
            EnsureColumns(connection, transaction, "bookmarks", "workspace_id", "source_id", "relative_path", "revision");
        }
        else EnsureColumns(connection, transaction, "search_fts", "source_id", "relative_path", "revision", "content");
    }

    private static void ValidateVersionThreeSchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var expectedTable = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        var oppositeTable = kind == DatabaseKind.Workspace ? "index_entries" : "workspace_values";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        if (ObjectExists(connection, transaction, oppositeTable)) throw WrongKind(kind);
        EnsureColumns(connection, transaction, expectedTable, "key", "value");
        var expected = kind == DatabaseKind.Workspace
            ? new[] { "workspace_identity", expectedTable, "source_grants" }
            : new[] { "workspace_identity", expectedTable, "search_fts", "search_fts_config", "search_fts_content", "search_fts_data", "search_fts_docsize", "search_fts_idx" };
        var actual = ReadSchemaObjects(connection, transaction);
        if (actual.Any(item => item.Type != "table" || !expected.Contains(item.Name, StringComparer.Ordinal)) ||
            expected.Any(name => !actual.Any(item => item.Name == name)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
        if (kind == DatabaseKind.Workspace) EnsureColumns(connection, transaction, "source_grants", "source_id", "root", "enabled");
        else EnsureColumns(connection, transaction, "search_fts", "source_id", "relative_path", "revision", "content");
    }

    private static void ValidateVersionTwoSchema(SqliteConnection connection, SqliteTransaction transaction,
        WorkspaceId id, DatabaseKind kind)
    {
        var table = kind == DatabaseKind.Workspace ? "workspace_values" : "index_entries";
        EnsureColumns(connection, transaction, "workspace_identity", "id", "kind");
        EnsureIdentity(connection, transaction, id, kind, isLegacy: false);
        EnsureColumns(connection, transaction, table, "key", "value");
        EnsureObjectSet(connection, transaction, "workspace_identity", table);
    }

    private static void EnsureObjectSet(SqliteConnection connection, SqliteTransaction? transaction,
        params string[] expectedTables)
    {
        var objects = ReadSchemaObjects(connection, transaction);
        if (objects.Count != expectedTables.Length ||
            objects.Any(item => item.Type != "table" || !expectedTables.Contains(item.Name, StringComparer.Ordinal)))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält kein vollständiges, unterstütztes Studio-Schema. Sie wurde nicht geändert.");
    }

    private static void EnsureColumns(SqliteConnection connection, SqliteTransaction? transaction,
        string table, params string[] expectedColumns)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info('{table}');";
        using var reader = command.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read()) columns.Add(reader.GetString(1));
        if (!columns.SequenceEqual(expectedColumns, StringComparer.Ordinal))
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält beschädigte oder unbekannte Studio-Metadaten. Sie wurde nicht geändert.");
    }

    private static void EnsureIdentity(SqliteConnection connection, SqliteTransaction? transaction,
        WorkspaceId expectedId, DatabaseKind expectedKind, bool isLegacy)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = isLegacy
            ? "SELECT id FROM workspace_identity;"
            : "SELECT id, kind FROM workspace_identity;";
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält keine Workspace-Zuordnung und wurde nicht geändert.");
        var actualId = reader.GetString(0);
        var actualKind = isLegacy ? KindName(expectedKind) : reader.GetString(1);
        if (reader.Read())
            throw new WorkspaceDatabaseException("Die SQLite-Datei enthält mehr als eine Workspace-Zuordnung und wurde nicht geändert.");
        if (!string.Equals(actualId, expectedId.Value, StringComparison.Ordinal))
            throw new WorkspaceDatabaseException("Die SQLite-Datei gehört zu einer anderen Workspace-ID und wurde nicht geöffnet.");
        if (!string.Equals(actualKind, KindName(expectedKind), StringComparison.Ordinal))
            throw UnexpectedKind(expectedKind, actualKind);
    }

    private static bool ObjectExists(SqliteConnection connection, SqliteTransaction? transaction, string name)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE name = $name LIMIT 1;";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is not null;
    }

    private static List<(string Type, string Name)> ReadSchemaObjects(SqliteConnection connection,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT type, name FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name;";
        using var reader = command.ExecuteReader();
        var objects = new List<(string Type, string Name)>();
        while (reader.Read()) objects.Add((reader.GetString(0), reader.GetString(1)));
        return objects;
    }

    private static int ReadSchemaVersion(SqliteConnection connection, SqliteTransaction? transaction = null) =>
        Convert.ToInt32(Scalar(connection, "PRAGMA user_version;", transaction));

    private static WorkspaceDatabaseException UnsupportedSchema(int version) =>
        new($"Die Datenbank verwendet Schema {version}; unterstützt wird {SchemaVersion}. Die Datenbankdatei wurde von der Anwendung nicht geändert.");

    private static WorkspaceDatabaseException WrongKind(DatabaseKind expectedKind) =>
        new($"Die Datenbankdatei enthält die Rolle '{KindName(expectedKind == DatabaseKind.Workspace ? DatabaseKind.Index : DatabaseKind.Workspace)}', erwartet wird '{KindName(expectedKind)}'. Die Datei wurde nicht geändert.");

    private static WorkspaceDatabaseException UnexpectedKind(DatabaseKind expectedKind, string actualKind) =>
        new($"Die Datenbankdatei enthält die Rolle '{actualKind}', erwartet wird '{KindName(expectedKind)}'. Die Datei wurde nicht geändert.");

    private static string KindName(DatabaseKind kind) => kind == DatabaseKind.Workspace ? "workspace" : "index";

    internal static WorkspaceDatabaseException ExplainSqliteError(SqliteException exception) => exception.SqliteErrorCode switch
    {
        11 or 26 => new("Die Datei ist keine lesbare SQLite-Datenbank oder ihre SQLite-Struktur ist beschädigt. Die Anwendung hat keine Studio-Änderungen daran vorgenommen.", exception),
        5 or 6 => new("Die SQLite-Datenbank ist belegt. Der Zugriff wurde nach höchstens zwei Sekunden abgebrochen; Workspace-Daten wurden nicht geschrieben.", exception),
        _ => new("Die SQLite-Datei ist beschädigt oder enthält kein unterstütztes Studio-Schema. Die Anwendung hat keine Studio-Änderungen daran vorgenommen.", exception)
    };

    private static object? Scalar(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    internal static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql,
        params (string Name, string Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

}
