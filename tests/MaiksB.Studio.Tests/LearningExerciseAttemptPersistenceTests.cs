using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningExerciseAttemptPersistenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task AttemptsAreInsertOnlyWorkspaceBoundOrderedAndReadableAfterStoreReopen()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await new WorkspaceStoreFactory().OpenAsync(root, workspace, CancellationToken.None);
            var attempts = Assert.IsAssignableFrom<IWorkspaceLearningExerciseAttemptStore>(session);
            Assert.Equal(workspace.Value, attempts.WorkspaceId);
            var path = WorkspaceLearningPath.Create("Path");
            await ((IWorkspaceLearningPathStore)session).CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await ((IWorkspaceLearningLessonStore)session).CreateLessonAsync(lesson);
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(exercise);

            var when = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
            var first = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                LearningExerciseAttemptOutcome.Correct, when, when.AddDays(2));
            var second = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                LearningExerciseAttemptOutcome.Incorrect, when.AddMinutes(1));
            Assert.True(WorkspaceLearningExerciseAttempt.TryCreateStored(first.Id, workspace.Value, lesson.Id,
                exercise.Id, LearningExerciseAttemptOutcome.Incorrect, when.AddDays(5).UtcTicks, null,
                out var collidingPayload));

            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempts.CreateAsync(first, cancelled.Token));
            }
            Assert.Empty((await attempts.ListAsync(lesson.Id, exercise.Id)).Attempts);
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await attempts.CreateAsync(first)).Status);
            Assert.Equal(LearningExerciseAttemptWriteStatus.DuplicateId,
                (await attempts.CreateAsync(first)).Status);
            Assert.Equal(LearningExerciseAttemptWriteStatus.DuplicateId,
                (await attempts.CreateAsync(collidingPayload!)).Status);
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await attempts.CreateAsync(second)).Status);

            var reopenedSession = await new WorkspaceStoreFactory().OpenAsync(root, workspace, CancellationToken.None);
            var reopened = Assert.IsAssignableFrom<IWorkspaceLearningExerciseAttemptStore>(reopenedSession);
            Assert.Equal(workspace.Value, reopened.WorkspaceId);
            var listed = await reopened.ListAsync(lesson.Id, exercise.Id);
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, listed.Status);
            Assert.Equal(new[] { first, second }, listed.Attempts);
            var reopenedDatabases = WorkspaceDatabaseFiles.OpenAndInitialize(root, workspace, CancellationToken.None);
            using var connection = reopenedDatabases.Workspace.Open();
            using var schema = connection.CreateCommand();
            schema.CommandText = "PRAGMA user_version;";
            Assert.Equal(10L, Convert.ToInt64(schema.ExecuteScalar()));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task AttemptRestoreRebindsOnlyWorkspaceIdentityAndPreservesOriginalSnapshot()
    {
        var root = NewRoot();
        try
        {
            var liveRoot = Path.Combine(root, "live");
            var restoredRoot = Path.Combine(root, "restored");
            var snapshot = Path.Combine(root, "backup.sqlite");
            var oldId = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(liveRoot, oldId);
            var path = WorkspaceLearningPath.Create("Path");
            await live.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await live.CreateLessonAsync(lesson);
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
            await ((IWorkspaceLearningExerciseStore)live).CreateExerciseAsync(exercise);
            var when = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
            var attempt = WorkspaceLearningExerciseAttempt.Create(oldId, exercise,
                LearningExerciseAttemptOutcome.Incorrect, when, when.AddDays(1));
            var attempts = (IWorkspaceLearningExerciseAttemptStore)live;
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await attempts.CreateAsync(attempt)).Status);
            var originalAttempts = new List<WorkspaceLearningExerciseAttempt> { attempt };
            // Cross the 128-entry rewrite page boundary; timestamps uniquely define list ordering.
            for (var index = 1; index < 130; index++)
            {
                var next = WorkspaceLearningExerciseAttempt.Create(oldId, exercise,
                    LearningExerciseAttemptOutcome.Correct, when.AddMinutes(index));
                Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await attempts.CreateAsync(next)).Status);
                originalAttempts.Add(next);
            }
            // Unknown metadata with literal UTF-8 must not expand beyond the bounded JSON limit during restore.
            var liveDb = WorkspaceDatabaseFiles.OpenAndInitialize(liveRoot, oldId, CancellationToken.None);
            string raw;
            using (var connection = liveDb.Workspace.Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """UPDATE workspace_values SET value=substr(value,1,length(value)-1) || ',"future":"' || $metadata || '"}' WHERE key=$key RETURNING value;""";
                command.Parameters.AddWithValue("$metadata", new string('ä', 6000));
                command.Parameters.AddWithValue("$key", "learning.exercise-attempt.v1:" + attempt.Id);
                raw = Assert.IsType<string>(command.ExecuteScalar());
            }
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(oldId, (IWorkspaceSnapshotStore)live, snapshot)).Status);
            var before = await File.ReadAllBytesAsync(snapshot);
            var result = await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshot, restoredRoot);
            Assert.Equal(WorkspaceRestoreStatus.Restored, result.Status);
            var newId = Assert.IsType<WorkspaceId>(result.WorkspaceId);
            Assert.NotEqual(oldId, newId);
            var restored = (IWorkspaceLearningExerciseAttemptStore)await new WorkspaceStoreFactory().OpenAsync(restoredRoot, newId, default);
            var all = (await restored.ListAsync(lesson.Id, exercise.Id)).Attempts;
            Assert.Equal(originalAttempts.Select(x => x.Id), all.Select(x => x.Id));
            Assert.All(all, x => Assert.Equal(newId.Value, x.WorkspaceId));
            var item = all[0];
            Assert.Equal(newId.Value, item.WorkspaceId);
            Assert.Equal(attempt.Id, item.Id);
            Assert.Equal(attempt.Outcome, item.Outcome);
            Assert.Equal(attempt.AttemptedAtUtc, item.AttemptedAtUtc);
            Assert.Equal(attempt.NextReviewAtUtc, item.NextReviewAtUtc);
            var restoredDb = WorkspaceDatabaseFiles.OpenAndInitialize(restoredRoot, newId, CancellationToken.None);
            using (var connection = restoredDb.Workspace.Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                command.Parameters.AddWithValue("$key", "learning.exercise-attempt.v1:" + attempt.Id);
                Assert.Equal(raw.Replace(oldId.Value, newId.Value, StringComparison.Ordinal), command.ExecuteScalar());
            }
            Assert.Equal(before, await File.ReadAllBytesAsync(snapshot));
            Assert.Equal(originalAttempts, (await attempts.ListAsync(lesson.Id, exercise.Id)).Attempts);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("foreign")]
    [InlineData("dangling")]
    [InlineData("long-nul")]
    [InlineData("blob-key")]
    public async Task RestoreRejectsInvalidAttemptWithoutPublishingTarget(string invalid)
    {
        var root = NewRoot();
        try
        {
            var liveRoot = Path.Combine(root, "live");
            var target = Path.Combine(root, "restored");
            var snapshot = Path.Combine(root, "backup.sqlite");
            var workspace = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(liveRoot, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await live.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await live.CreateLessonAsync(lesson);
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
            await ((IWorkspaceLearningExerciseStore)live).CreateExerciseAsync(exercise);
            var attempt = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                LearningExerciseAttemptOutcome.Correct, DateTimeOffset.UtcNow);
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed,
                (await ((IWorkspaceLearningExerciseAttemptStore)live).CreateAsync(attempt)).Status);
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(workspace, (IWorkspaceSnapshotStore)live, snapshot)).Status);
            using (var connection = SqliteTestConnectionFactory.Open(snapshot, SqliteOpenMode.ReadWrite))
            using (var update = connection.CreateCommand())
            {
                update.CommandText = invalid switch
                {
                    "long-nul" => "UPDATE workspace_values SET value=value || char(0) || printf('%.*c',20000,'x') WHERE key=$key;",
                    "blob-key" => "UPDATE workspace_values SET key=CAST(key AS BLOB) WHERE key=$key;",
                    _ => "UPDATE workspace_values SET value=json_set(value,$property,$id) WHERE key=$key;"
                };
                update.Parameters.AddWithValue("$key", "learning.exercise-attempt.v1:"+attempt.Id);
                if (invalid is not ("long-nul" or "blob-key"))
                {
                    update.Parameters.AddWithValue("$property", invalid == "foreign" ? "$.WorkspaceId" : "$.ExerciseId");
                    update.Parameters.AddWithValue("$id", WorkspaceId.Create().Value);
                }
                Assert.Equal(1, update.ExecuteNonQuery());
            }
            var bytes = await File.ReadAllBytesAsync(snapshot);
            Assert.Equal(WorkspaceRestoreStatus.Rejected,
                (await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshot, target)).Status);
            Assert.False(Directory.Exists(target));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(snapshot));
            Assert.Equal(attempt, Assert.Single((await ((IWorkspaceLearningExerciseAttemptStore)live).ListAsync(lesson.Id, exercise.Id)).Attempts));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ConcurrentAttemptsAtLimitBoundaryCommitExactlyOneWithoutPartialRows()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await session.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await session.CreateLessonAsync(lesson);
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(exercise);

            var databasesA = WorkspaceDatabaseFiles.OpenAndInitialize(root, workspace, CancellationToken.None);
            var databasesB = WorkspaceDatabaseFiles.OpenAndInitialize(root, workspace, CancellationToken.None);
            IWorkspaceLearningExerciseAttemptStore storeA = new WorkspaceLearningExerciseAttemptStore(
                databasesA.Workspace, workspace);
            IWorkspaceLearningExerciseAttemptStore storeB = new WorkspaceLearningExerciseAttemptStore(
                databasesB.Workspace, workspace);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var ready = new CountdownEvent(2);
            var when = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
            for (var index = 0; index < WorkspaceLearningExerciseAttempt.MaximumPerExercise - 1; index++)
            {
                var existing = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                    LearningExerciseAttemptOutcome.Unanswered, when.AddTicks(index));
                Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await storeA.CreateAsync(existing)).Status);
            }
            Assert.Equal(WorkspaceLearningExerciseAttempt.MaximumPerExercise - 1,
                (await storeA.ListAsync(lesson.Id, exercise.Id)).Attempts.Count);

            var candidateA = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                LearningExerciseAttemptOutcome.Correct, when.AddDays(1));
            var candidateB = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                LearningExerciseAttemptOutcome.Incorrect, when.AddDays(2));
            async Task<LearningExerciseAttemptWriteResult> RunAtGateAsync(
                IWorkspaceLearningExerciseAttemptStore store, WorkspaceLearningExerciseAttempt candidate)
            {
                ready.Signal();
                await start.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return await store.CreateAsync(candidate);
            }

            var taskA = Task.Run(() => RunAtGateAsync(storeA, candidateA));
            var taskB = Task.Run(() => RunAtGateAsync(storeB, candidateB));
            Assert.True(ready.Wait(TimeSpan.FromSeconds(5)), "Both independent stores should reach the common start gate.");
            start.SetResult();
            var results = await Task.WhenAll(taskA, taskB).WaitAsync(TimeSpan.FromSeconds(15));

            var winner = Assert.Single(results, result => result.Status == LearningExerciseAttemptWriteStatus.Completed);
            Assert.Single(results, result => result.Status == LearningExerciseAttemptWriteStatus.LimitReached);
            var reopenedDatabases = WorkspaceDatabaseFiles.OpenAndInitialize(root, workspace, CancellationToken.None);
            IWorkspaceLearningExerciseAttemptStore reopened = new WorkspaceLearningExerciseAttemptStore(
                reopenedDatabases.Workspace, workspace);
            var final = await reopened.ListAsync(lesson.Id, exercise.Id);
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, final.Status);
            Assert.Equal(WorkspaceLearningExerciseAttempt.MaximumPerExercise, final.Attempts.Count);
            var winnerId = Assert.IsType<WorkspaceLearningExerciseAttempt>(winner.Attempt).Id;
            var loserId = winnerId == candidateA.Id ? candidateB.Id : candidateA.Id;
            Assert.Contains(final.Attempts, item => item.Id == winnerId);
            Assert.DoesNotContain(final.Attempts, item => item.Id == loserId);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task AttemptsRejectWrongWorkspaceMissingParentsAndStopAtThePerExerciseLimit()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var otherWorkspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await session.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await session.CreateLessonAsync(lesson);
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(exercise);

            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, workspace, CancellationToken.None);
            IWorkspaceLearningExerciseAttemptStore attempts = new WorkspaceLearningExerciseAttemptStore(
                databases.Workspace, workspace);
            var otherDatabases = WorkspaceDatabaseFiles.OpenAndInitialize(root, otherWorkspace, CancellationToken.None);
            IWorkspaceLearningExerciseAttemptStore otherAttempts = new WorkspaceLearningExerciseAttemptStore(
                otherDatabases.Workspace, otherWorkspace);
            var otherSession = await WorkspaceStore.OpenAsync(root, otherWorkspace);
            await otherSession.CreateLearningPathAsync(path);
            await otherSession.CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)otherSession).CreateExerciseAsync(exercise);
            var when = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
            var foreign = WorkspaceLearningExerciseAttempt.Create(otherWorkspace, exercise,
                LearningExerciseAttemptOutcome.Correct, when);
            Assert.Equal(LearningExerciseAttemptWriteStatus.WorkspaceMismatch,
                (await attempts.CreateAsync(foreign)).Status);

            var missingExercise = WorkspaceLearningExercise.Create(lesson.Id, "Not saved");
            var missing = WorkspaceLearningExerciseAttempt.Create(workspace, missingExercise,
                LearningExerciseAttemptOutcome.Correct, when);
            Assert.Equal(LearningExerciseAttemptWriteStatus.NotFound, (await attempts.CreateAsync(missing)).Status);

            for (var index = 0; index < WorkspaceLearningExerciseAttempt.MaximumPerExercise; index++)
            {
                var attempt = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                    LearningExerciseAttemptOutcome.Unanswered, when.AddTicks(index));
                Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await attempts.CreateAsync(attempt)).Status);
            }
            var limitAttempt = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
                LearningExerciseAttemptOutcome.Correct, when.AddDays(1));
            Assert.Equal(WorkspaceLearningExerciseAttempt.MaximumPerExercise,
                (await attempts.ListAsync(lesson.Id, exercise.Id)).Attempts.Count);
            Assert.Equal(LearningExerciseAttemptWriteStatus.LimitReached,
                (await attempts.CreateAsync(limitAttempt)).Status);
            Assert.Empty((await otherAttempts.ListAsync(lesson.Id, exercise.Id)).Attempts);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task LegacyLessonParentRemainsReadableButAmbiguousParentAndOversizedAttemptFailClosed()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var path = WorkspaceLearningPath.Create("Path");
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Legacy lesson");
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
            await session.CreateLearningPathAsync(path);
            await session.CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(exercise);
            var attempts = (IWorkspaceLearningExerciseAttemptStore)session;
            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, id, CancellationToken.None);
            using var connection = databases.Workspace.Open();
            void Update(string key, string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.Parameters.AddWithValue("$key", key);
                Assert.Equal(1, command.ExecuteNonQuery());
            }
            var lessonKey = "learning.lesson.v1:" + lesson.Id;
            Update(lessonKey, "UPDATE workspace_values SET value=json_remove(value,'$.IsCompleted') WHERE key=$key;");
            var first = WorkspaceLearningExerciseAttempt.Create(id, exercise, LearningExerciseAttemptOutcome.Correct, DateTimeOffset.UtcNow);
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await attempts.CreateAsync(first)).Status);
            Assert.Equal(first, Assert.Single((await attempts.ListAsync(lesson.Id, exercise.Id)).Attempts));
            Update(lessonKey, """UPDATE workspace_values SET value=substr(value,1,length(value)-1) || ',"IsCompleted":true,"IsCompleted":false}' WHERE key=$key;""");
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => attempts.ListAsync(lesson.Id, exercise.Id));
            var second = WorkspaceLearningExerciseAttempt.Create(id, exercise, LearningExerciseAttemptOutcome.Incorrect, DateTimeOffset.UtcNow);
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => attempts.CreateAsync(second));
            Update(lessonKey, "UPDATE workspace_values SET value=json_remove(json_remove(value,'$.IsCompleted'),'$.IsCompleted') WHERE key=$key;");
            Assert.Equal(first, Assert.Single((await attempts.ListAsync(lesson.Id, exercise.Id)).Attempts));
            Update("learning.exercise-attempt.v1:" + first.Id,
                "UPDATE workspace_values SET value=value || char(0) || printf('%.*c',20000,'x') WHERE key=$key;");
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => attempts.ListAsync(lesson.Id, exercise.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => attempts.CreateAsync(second));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task OrphanedLessonCannotCreateAttemptsOrReturnHistory()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, id);
            var path = WorkspaceLearningPath.Create("Removed parent");
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
            await session.CreateLearningPathAsync(path);
            await session.CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)session).CreateExerciseAsync(exercise);
            var attempts = (IWorkspaceLearningExerciseAttemptStore)session;
            var first = WorkspaceLearningExerciseAttempt.Create(id, exercise, LearningExerciseAttemptOutcome.Correct, DateTimeOffset.UtcNow);
            Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, (await attempts.CreateAsync(first)).Status);
            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, id, CancellationToken.None);
            using var connection = databases.Workspace.Open();
            using (var delete = connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM learning_paths WHERE path_id=$id;";
                delete.Parameters.AddWithValue("$id", path.Id);
                Assert.Equal(1, delete.ExecuteNonQuery());
            }
            var second = WorkspaceLearningExerciseAttempt.Create(id, exercise, LearningExerciseAttemptOutcome.Incorrect, DateTimeOffset.UtcNow);
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => attempts.ListAsync(lesson.Id, exercise.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => attempts.CreateAsync(second));
            using var query = connection.CreateCommand();
            query.CommandText = "SELECT count(*) FROM workspace_values WHERE key LIKE 'learning.exercise-attempt.v1:%';";
            Assert.Equal(1L, query.ExecuteScalar());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public void BytePrefixUsesActualDatabaseEncodingAndRejectsBlobKeys(string encoding)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var setup = connection.CreateCommand();
        setup.CommandText = $"PRAGMA encoding='{encoding}'; CREATE TABLE workspace_values(key TEXT PRIMARY KEY NOT NULL,value TEXT NOT NULL);";
        setup.ExecuteNonQuery();
        var id = WorkspaceId.Create();
        var lesson = WorkspaceLearningLesson.Create(WorkspaceLearningPath.Create("Path").Id, "Lesson");
        var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
        var attempt = WorkspaceLearningExerciseAttempt.Create(id, exercise, LearningExerciseAttemptOutcome.Correct, DateTimeOffset.UtcNow);
        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
        insert.Parameters.AddWithValue("$key", "learning.exercise-attempt.v1:" + attempt.Id);
        insert.Parameters.AddWithValue("$value", System.Text.Json.JsonSerializer.Serialize(new
        {
            attempt.Id, attempt.WorkspaceId, attempt.LessonId, attempt.ExerciseId, attempt.Outcome,
            AttemptedAtUtcTicks = attempt.AttemptedAtUtc.UtcTicks, NextReviewAtUtcTicks = (long?)null
        }));
        Assert.Equal(1, insert.ExecuteNonQuery());
        Assert.Equal(attempt, Assert.Single(WorkspaceLearningExerciseAttemptStore.ReadAttemptRows(connection, null, default)).Attempt);
        using var corrupt = connection.CreateCommand();
        corrupt.CommandText = "UPDATE workspace_values SET key=CAST(key AS BLOB);";
        Assert.Equal(1, corrupt.ExecuteNonQuery());
        Assert.Throws<WorkspaceDatabaseException>(() =>
            WorkspaceLearningExerciseAttemptStore.ReadAttemptRows(connection, null, default).ToArray());
        corrupt.CommandText = "UPDATE workspace_values SET key=$raw;";
        corrupt.Parameters.AddWithValue("$raw", System.Text.Encoding.ASCII.GetBytes("learning.exercise-attempt.v1:" + attempt.Id));
        Assert.Equal(1, corrupt.ExecuteNonQuery());
        Assert.Throws<WorkspaceDatabaseException>(() =>
            WorkspaceLearningExerciseAttemptStore.ReadAttemptRows(connection, null, default).ToArray());
    }

    private static string NewRoot()
    {
        // Match WorkspaceSnapshotRestorerTests: macOS exposes the temp directory under /var,
        // which is a system symlink. The production explicit-root policy must keep rejecting it.
        var tempRoot = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp")
            ? "/private/tmp"
            : Path.GetTempPath();
        var root = Path.Combine(tempRoot, "maiksb-learning-attempt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        MaiksB.Studio.Infrastructure.Sources.MarkdownSourceScanner.ValidateExplicitRoot(root);
        return root;
    }
}
