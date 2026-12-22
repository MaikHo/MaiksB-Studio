using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;

namespace MaiksB.Studio.Tests;

public sealed class ResearchExperimentQuestionPersistenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task UnicodeWritesPreserveExactTextAndRejectUnpairedSurrogatesBeforeSerialization()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            const string valid = "😀\uFFFD";
            const string bad = "x\uD800";
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var operations = new ResearchExperimentOperations();
            Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Example, valid, valid, valid, valid,
                [valid], [valid], [new(valid, valid, valid)], out var target));
            var id = target!.Id;
            var measures = target.Measures;
            var replacement = new ResearchExperimentMeasure("name", "value", bad);
            Assert.Equal(ResearchExperimentOperationStatus.Completed,
                (await operations.CreateAsync(workspace, store, target)).Status);
            var neighbor = CreateExperiment("neighbor");
            await store.CreateResearchExperimentAsync(neighbor);
            var path = store.WorkspaceFilePath;
            var other = ReadStoredJson(path, neighbor.Id);
            var extended = JsonNode.Parse(ReadStoredJson(path, id))!.AsObject();
            extended["FutureField"] = "unchanged";
            SetStoredJson(path, id, extended.ToJsonString());
            Assert.Equal(ResearchExperimentOperationStatus.Completed,
                (await operations.UpdateRawObservationsAsync(workspace, store, id, "", valid)).Status);
            var before = ReadStoredJson(path, id);
            Assert.Equal("unchanged", JsonNode.Parse(before)!["FutureField"]!.GetValue<string>());

            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateQuestionAsync(WorkspaceId.Create(), store, id, bad)).Status);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                operations.UpdateQuestionAsync(workspace, store, id, bad, new CancellationToken(true)));

            Assert.Equal(ResearchExperimentOperationStatus.InvalidQuestion,
                (await operations.UpdateQuestionAsync(workspace, store, id, bad)).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentQuestionAsync(id, bad));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidSetup,
                (await operations.UpdateSetupAsync(workspace, store, id, bad)).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentSetupAsync(id, bad));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidVersions,
                (await operations.UpdateVersionsAsync(workspace, store, id, bad, valid)).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentVersionsAsync(id, bad, valid));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidVersions,
                (await operations.UpdateVersionsAsync(workspace, store, id, valid, bad)).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentVersionsAsync(id, valid, bad));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidReproductionSteps,
                (await operations.UpdateReproductionStepsAsync(workspace, store, id, [valid, bad])).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentReproductionStepsAsync(id, [valid, bad]));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidSourceReferences,
                (await operations.UpdateSourceReferencesAsync(workspace, store, id, [valid, bad])).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentSourceReferencesAsync(id, [valid, bad]));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidRawObservations,
                (await operations.UpdateRawObservationsAsync(workspace, store, id, valid, bad)).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentRawObservationsAsync(id, valid, bad));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
                (await operations.UpdateMeasureAsync(workspace, store, id, 0, measures, replacement)).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.UpdateResearchExperimentMeasureAsync(id, 0, measures, replacement));
            Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
                (await operations.AppendMeasureAsync(workspace, store, id, measures, replacement)).Status);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.AppendResearchExperimentMeasureAsync(id, measures, replacement));

            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            Assert.Equal(before, ReadStoredJson(reopened.WorkspaceFilePath, id));
            Assert.Equal(other, ReadStoredJson(reopened.WorkspaceFilePath, neighbor.Id));
            var row = (await reopened.GetResearchExperimentAsync(id))!;
            Assert.All(new[] { row.Question, row.Setup, row.SoftwareVersion, row.DataVersion,
                row.ReproductionSteps.Single(), row.SourceReferences.Single(), row.RawObservations },
                text => Assert.Equal(valid, text));
            Assert.Equal(measures.Single(), Assert.Single(row.Measures));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RawObservationsAreOptionalExactTransactionalAndDoNotChangeExportsOrOtherFields()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var workspace = WorkspaceId.Create();
            var otherWorkspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var capability = (IWorkspaceResearchExperimentStore)store;
            var target = CreateExperiment("raw observation persistence");
            var other = CreateExperiment("untouched experiment");
            await capability.CreateResearchExperimentAsync(target);
            await capability.CreateResearchExperimentAsync(other);
            var otherJson = ReadStoredJson(store.WorkspaceFilePath, other.Id);
            var originalJson = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            Assert.Null(originalJson["RawObservations"]);
            var extended = JsonNode.Parse(originalJson.ToJsonString())!.AsObject();
            extended["FutureField"] = new JsonObject { ["opaque"] = "preserve" };
            extended["CreatedAtUtcTicks"] = 638702352000000000L;
            SetStoredJson(store.WorkspaceFilePath, target.Id, extended.ToJsonString());

            var legacy = (await capability.GetResearchExperimentAsync(target.Id))!;
            Assert.Equal(string.Empty, legacy.RawObservations);
            var markdown = ResearchExperimentMarkdown.Render(legacy);
            var json = ResearchExperimentJson.Export([legacy]);
            var csv = ResearchExperimentCsv.Export([legacy]);
            const string raw = "  first line\r\n\tsecond line  \n雪だるま ☃ — café 😀  ";
            var saved = await new ResearchExperimentOperations().UpdateRawObservationsAsync(workspace, capability,
                target.Id, legacy.RawObservations, raw);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, saved.Status);
            Assert.Equal(raw, saved.Experiment!.RawObservations);
            var savedJson = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            Assert.Equal(raw, savedJson["RawObservations"]!.GetValue<string>());
            Assert.Equal("preserve", savedJson["FutureField"]!["opaque"]!.GetValue<string>());
            Assert.Equal(638702352000000000L, savedJson["CreatedAtUtcTicks"]!.GetValue<long>());
            var expectedJson = JsonNode.Parse(extended.ToJsonString())!.AsObject();
            expectedJson["RawObservations"] = raw;
            Assert.True(JsonNode.DeepEquals(expectedJson, savedJson));
            Assert.Equal(markdown, ResearchExperimentMarkdown.Render(saved.Experiment));
            Assert.Equal(json, ResearchExperimentJson.Export([saved.Experiment]));
            Assert.Equal(csv, ResearchExperimentCsv.Export([saved.Experiment]));
            Assert.Equal(otherJson, ReadStoredJson(store.WorkspaceFilePath, other.Id));

            store = await WorkspaceStore.OpenAsync(root, workspace);
            capability = (IWorkspaceResearchExperimentStore)store;
            Assert.Equal(raw, (await capability.GetResearchExperimentAsync(target.Id))!.RawObservations);
            var beforeStale = ReadStoredJson(store.WorkspaceFilePath, target.Id);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await new ResearchExperimentOperations().UpdateRawObservationsAsync(workspace, capability,
                    target.Id, "stale draft", "must not overwrite")).Status);
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await new ResearchExperimentOperations().UpdateRawObservationsAsync(otherWorkspace, capability,
                    target.Id, raw, "must not write")).Status);
            Assert.Equal(ResearchExperimentOperationStatus.InvalidRawObservations,
                (await new ResearchExperimentOperations().UpdateRawObservationsAsync(workspace, capability,
                    target.Id, raw, new string('x', ResearchExperiment.MaximumRawObservationsLength + 1))).Status);
            Assert.Equal(beforeStale, ReadStoredJson(store.WorkspaceFilePath, target.Id));

            var maximum = new string('雪', ResearchExperiment.MaximumRawObservationsLength);
            var maximumSaved = await new ResearchExperimentOperations().UpdateRawObservationsAsync(workspace,
                capability, target.Id, raw, maximum);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, maximumSaved.Status);
            Assert.Equal(maximum, maximumSaved.Experiment!.RawObservations);
            var cleared = await new ResearchExperimentOperations().UpdateRawObservationsAsync(workspace, capability,
                target.Id, maximum, string.Empty);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, cleared.Status);
            Assert.Equal(string.Empty, cleared.Experiment!.RawObservations);
            Assert.Null(JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!["RawObservations"]);
            var reopened = (IWorkspaceResearchExperimentStore)await WorkspaceStore.OpenAsync(root, workspace);
            Assert.Equal(string.Empty, (await reopened.GetResearchExperimentAsync(target.Id))!.RawObservations);

            var corrupt = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            corrupt["RawObservations"] = 7;
            SetStoredJson(store.WorkspaceFilePath, target.Id, corrupt.ToJsonString());
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await capability.GetResearchExperimentAsync(target.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MeasureAppendAddsOneExactDuplicateRowAndPreservesLegacyJsonAndExports()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var target = CreateExperiment("measure append");
            await store.CreateResearchExperimentAsync(target);
            var json = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            json["CreatedAtUtcTicks"] = 638702352000000000L;
            json["FutureField"] = new JsonObject { ["opaque"] = "preserved" };
            json["Measures"]![0]!["FutureMeasureField"] = new JsonObject { ["opaque"] = "kept" };
            SetStoredJson(store.WorkspaceFilePath, target.Id, json.ToJsonString());

            var capability = (IWorkspaceResearchExperimentStore)store;
            var operations = new ResearchExperimentOperations();
            var expected = target.Measures.ToArray();
            var duplicate = expected[1];
            var appended = await operations.AppendMeasureAsync(workspace, capability, target.Id, expected, duplicate);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, appended.Status);
            Assert.Equal(expected.Append(duplicate), appended.Experiment!.Measures);
            var savedJson = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            Assert.Equal("preserved", savedJson["FutureField"]!["opaque"]!.GetValue<string>());
            Assert.Equal("kept", savedJson["Measures"]![0]!["FutureMeasureField"]!["opaque"]!.GetValue<string>());
            Assert.Null(savedJson["Measures"]![savedJson["Measures"]!.AsArray().Count - 1]!["Unit"]);
            Assert.Equal(638702352000000000L, savedJson["CreatedAtUtcTicks"]!.GetValue<long>());
            Assert.Equal(3, savedJson["Measures"]!.AsArray().Count);

            var staleBefore = ReadStoredJson(store.WorkspaceFilePath, target.Id);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.AppendMeasureAsync(workspace, capability, target.Id, [new("stale", "snapshot")], new("ignored", "1"))).Status);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.AppendMeasureAsync(workspace, capability, "missing", expected, new("ignored", "1"))).Status);
            Assert.Equal(staleBefore, ReadStoredJson(store.WorkspaceFilePath, target.Id));
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.AppendMeasureAsync(WorkspaceId.Create(), capability, target.Id, expected, new("ignored", "1"))).Status);
            Assert.Equal(staleBefore, ReadStoredJson(store.WorkspaceFilePath, target.Id));
            foreach (var invalid in new[] { new ResearchExperimentMeasure(" ", "1"), new("valid", "\t"), new("valid", "2", " ") })
            {
                Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
                    (await operations.AppendMeasureAsync(workspace, capability, target.Id, expected, invalid)).Status);
                await Assert.ThrowsAsync<ArgumentException>(() => capability.AppendResearchExperimentMeasureAsync(target.Id, expected, invalid));
                Assert.Equal(staleBefore, ReadStoredJson(store.WorkspaceFilePath, target.Id));
            }
            Assert.Equal(ResearchExperimentOperationStatus.InvalidExperimentId,
                (await operations.AppendMeasureAsync(workspace, capability, "\t", expected, duplicate)).Status);
            Assert.Equal(staleBefore, ReadStoredJson(store.WorkspaceFilePath, target.Id));

            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            var persisted = (await reopened.GetResearchExperimentAsync(target.Id))!;
            Assert.Equal(expected.Append(duplicate), persisted.Measures);
            Assert.Contains("count", ResearchExperimentJson.Export([persisted]));
            Assert.Contains("count", ResearchExperimentMarkdown.Render(persisted));
            Assert.Contains("count", ResearchExperimentCsv.Export([persisted]));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MeasureUpdateChangesOneIndexedEntryAndRejectsStaleSnapshots()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var target = CreateExperiment("measure edit");
            await store.CreateResearchExperimentAsync(target);
            var json = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            json["CreatedAtUtcTicks"] = 638702352000000000L;
            json["FutureField"] = "untouched";
            json["Measures"]![0]!["FutureMeasureField"] = new JsonObject { ["opaque"] = "kept" };
            SetStoredJson(store.WorkspaceFilePath, target.Id, json.ToJsonString());

            var capability = (IWorkspaceResearchExperimentStore)store;
            var operations = new ResearchExperimentOperations();
            var expected = target.Measures.ToArray();
            var replacement = new ResearchExperimentMeasure("latency,\nms", "line1\nline2", null);
            var saved = await operations.UpdateMeasureAsync(workspace, capability, target.Id, 0, expected, replacement);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, saved.Status);
            Assert.Equal(replacement, saved.Experiment!.Measures[0]);
            Assert.Equal(expected[1], saved.Experiment.Measures[1]);
            var savedJson = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            Assert.Equal("untouched", savedJson["FutureField"]!.GetValue<string>());
            Assert.Equal("kept", savedJson["Measures"]![0]!["FutureMeasureField"]!["opaque"]!.GetValue<string>());
            Assert.Null(savedJson["Measures"]![0]!["Unit"]);
            Assert.Equal(638702352000000000L, savedJson["CreatedAtUtcTicks"]!.GetValue<long>());
            var beforeStale = ReadStoredJson(store.WorkspaceFilePath, target.Id);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.UpdateMeasureAsync(workspace, capability, target.Id, 0, expected, new("other", "4"))).Status);
            Assert.Equal(beforeStale, ReadStoredJson(store.WorkspaceFilePath, target.Id));
            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            Assert.Equal(replacement, (await reopened.GetResearchExperimentAsync(target.Id))!.Measures[0]);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task QuestionUpdateUsesTheExistingWorkspaceRecordAndPreservesEveryOtherValue()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-Studio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var workspaceId = WorkspaceId.Create();
            var otherWorkspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspaceId);
            var capability = (IWorkspaceResearchExperimentStore)store;
            var operations = new ResearchExperimentOperations();
            var target = CreateExperiment("original question");
            var other = CreateExperiment("other record");
            await capability.CreateResearchExperimentAsync(target);
            await capability.CreateResearchExperimentAsync(other);
            var otherJson = ReadStoredJson(store.WorkspaceFilePath, other.Id);
            var targetWithExtension = JsonNode.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id))!.AsObject();
            targetWithExtension["CreatedAtUtcTicks"] = 638702352000000000L;
            targetWithExtension["FutureField"] = new JsonObject
            {
                ["opaque"] = "keep-this-value",
                ["revision"] = 17
            };
            SetStoredJson(store.WorkspaceFilePath, target.Id, targetWithExtension.ToJsonString());

            var changed = await operations.UpdateQuestionAsync(workspaceId, capability, target.Id, "exact replacement\nquestion");
            Assert.Equal(ResearchExperimentOperationStatus.Completed, changed.Status);
            var updated = Assert.IsType<ResearchExperiment>(changed.Experiment);
            Assert.Equal("exact replacement\nquestion", updated.Question);
            AssertUnchanged(target, updated);
            using (var updatedJson = System.Text.Json.JsonDocument.Parse(ReadStoredJson(store.WorkspaceFilePath, target.Id)))
            {
                var futureField = updatedJson.RootElement.GetProperty("FutureField");
                Assert.Equal("keep-this-value", futureField.GetProperty("opaque").GetString());
                Assert.Equal(17, futureField.GetProperty("revision").GetInt32());
            }
            Assert.Equal(otherJson, ReadStoredJson(store.WorkspaceFilePath, other.Id));

            store = await WorkspaceStore.OpenAsync(root, workspaceId);
            capability = (IWorkspaceResearchExperimentStore)store;
            var reopened = Assert.IsType<ResearchExperiment>(await capability.GetResearchExperimentAsync(target.Id));
            Assert.Equal("exact replacement\nquestion", reopened.Question);
            AssertUnchanged(target, reopened);
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateQuestionAsync(otherWorkspaceId, capability, target.Id, "ignored")).Status);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.UpdateQuestionAsync(workspaceId, capability, Guid.NewGuid().ToString("N"), "ignored")).Status);
            Assert.Equal(ResearchExperimentOperationStatus.InvalidQuestion,
                (await operations.UpdateQuestionAsync(workspaceId, capability, target.Id, " \t ")).Status);

            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    operations.UpdateQuestionAsync(workspaceId, capability, target.Id, "ignored", cancellation.Token));
            }
            Assert.Equal("exact replacement\nquestion", (await capability.GetResearchExperimentAsync(target.Id))?.Question);

            var beforeSetup = ReadStoredJson(store.WorkspaceFilePath, target.Id);
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateSetupAsync(otherWorkspaceId, capability, target.Id, "ignored")).Status);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.UpdateSetupAsync(workspaceId, capability, "missing", "ignored")).Status);
            Assert.Equal(ResearchExperimentOperationStatus.InvalidSetup,
                (await operations.UpdateSetupAsync(workspaceId, capability, target.Id, " \n")).Status);
            await Assert.ThrowsAsync<ArgumentException>(() => capability.UpdateResearchExperimentSetupAsync(target.Id, " "));
            Assert.Equal(beforeSetup, ReadStoredJson(store.WorkspaceFilePath, target.Id));

            const string setup = "first line\nsecond line";
            var result = await operations.UpdateSetupAsync(workspaceId, capability, target.Id, setup);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
            var afterSetup = await WorkspaceStore.OpenAsync(root, workspaceId);
            Assert.Equal(setup, (await afterSetup.GetResearchExperimentAsync(target.Id))?.Setup);
            var expected = JsonNode.Parse(beforeSetup)!;
            expected["Setup"] = setup;
            Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(ReadStoredJson(afterSetup.WorkspaceFilePath, target.Id))));

            var beforeVersions = ReadStoredJson(store.WorkspaceFilePath, target.Id);
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateVersionsAsync(otherWorkspaceId, capability, target.Id, "new", "new")).Status);
            foreach (var (software, data) in new[] { ("new", " "), ("", "new") })
            {
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    capability.UpdateResearchExperimentVersionsAsync(target.Id, software, data));
                Assert.Equal(beforeVersions, ReadStoredJson(store.WorkspaceFilePath, target.Id));
            }

            var pair = await operations.UpdateVersionsAsync(workspaceId, capability, target.Id, "nightly build", "March snapshot");
            Assert.Equal(ResearchExperimentOperationStatus.Completed, pair.Status);
            Assert.Equal("nightly build", pair.Experiment?.SoftwareVersion);
            Assert.Equal("March snapshot", pair.Experiment?.DataVersion);
            expected["SoftwareVersion"] = "nightly build";
            expected["DataVersion"] = "March snapshot";
            var afterVersions = await WorkspaceStore.OpenAsync(root, workspaceId);
            Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(ReadStoredJson(afterVersions.WorkspaceFilePath, target.Id))));
            Assert.Equal(otherJson, ReadStoredJson(afterVersions.WorkspaceFilePath, other.Id));

            var beforeSteps = ReadStoredJson(afterVersions.WorkspaceFilePath, target.Id);
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateReproductionStepsAsync(otherWorkspaceId, capability, target.Id, ["wrong workspace"])).Status);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.UpdateReproductionStepsAsync(workspaceId, capability, "missing", ["missing"])).Status);
            Assert.Equal(ResearchExperimentOperationStatus.InvalidReproductionSteps,
                (await operations.UpdateReproductionStepsAsync(workspaceId, capability, target.Id, [])).Status);
            Assert.Equal(ResearchExperimentOperationStatus.InvalidReproductionSteps,
                (await operations.UpdateReproductionStepsAsync(workspaceId, capability, target.Id, ["one", " "])).Status);
            Assert.Equal(beforeSteps, ReadStoredJson(afterVersions.WorkspaceFilePath, target.Id));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                capability.UpdateResearchExperimentReproductionStepsAsync(target.Id, ["one", " "]));
            Assert.Equal(beforeSteps, ReadStoredJson(afterVersions.WorkspaceFilePath, target.Id));

            var stepChange = await operations.UpdateReproductionStepsAsync(workspaceId, capability, target.Id,
                ["repeat", "second", "repeat"]);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, stepChange.Status);
            Assert.Equal(["repeat", "second", "repeat"], stepChange.Experiment!.ReproductionSteps);
            expected["ReproductionSteps"] = System.Text.Json.JsonSerializer.SerializeToNode(new[] { "repeat", "second", "repeat" });
            var afterStepsStore = await WorkspaceStore.OpenAsync(root, workspaceId);
            var reopenedSteps = Assert.IsType<ResearchExperiment>(await afterStepsStore.GetResearchExperimentAsync(target.Id));
            Assert.Equal(["repeat", "second", "repeat"], reopenedSteps.ReproductionSteps);
            Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(ReadStoredJson(afterStepsStore.WorkspaceFilePath, target.Id))));
            Assert.Equal(otherJson, ReadStoredJson(afterStepsStore.WorkspaceFilePath, other.Id));

            var beforeSources = ReadStoredJson(afterStepsStore.WorkspaceFilePath, target.Id);
            foreach (var invalid in new IReadOnlyList<string>[] { [], ["valid", "  "] })
            {
                Assert.Equal(ResearchExperimentOperationStatus.InvalidSourceReferences,
                    (await operations.UpdateSourceReferencesAsync(workspaceId, capability, target.Id, invalid)).Status);
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    capability.UpdateResearchExperimentSourceReferencesAsync(target.Id, invalid));
                Assert.Equal(beforeSources, ReadStoredJson(afterStepsStore.WorkspaceFilePath, target.Id));
            }
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateSourceReferencesAsync(otherWorkspaceId, capability, target.Id, ["wrong workspace"])).Status);
            Assert.Equal(ResearchExperimentOperationStatus.NotFound,
                (await operations.UpdateSourceReferencesAsync(workspaceId, capability, "missing", ["missing"])).Status);
            var sourceChange = await operations.UpdateSourceReferencesAsync(workspaceId, capability, target.Id,
                ["repeat source", "second source", "repeat source"]);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, sourceChange.Status);
            Assert.Equal(["repeat source", "second source", "repeat source"], sourceChange.Experiment!.SourceReferences);
            expected["SourceReferences"] = System.Text.Json.JsonSerializer.SerializeToNode(new[] { "repeat source", "second source", "repeat source" });
            var afterSourcesStore = await WorkspaceStore.OpenAsync(root, workspaceId);
            var reopenedSources = Assert.IsType<ResearchExperiment>(await afterSourcesStore.GetResearchExperimentAsync(target.Id));
            Assert.Equal(target.Id, reopenedSources.Id);
            Assert.Equal(638702352000000000L, JsonNode.Parse(ReadStoredJson(afterSourcesStore.WorkspaceFilePath, target.Id))!["CreatedAtUtcTicks"]!.GetValue<long>());
            Assert.Equal(["repeat source", "second source", "repeat source"], reopenedSources.SourceReferences);
            Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(ReadStoredJson(afterSourcesStore.WorkspaceFilePath, target.Id))));
            Assert.Equal(otherJson, ReadStoredJson(afterSourcesStore.WorkspaceFilePath, other.Id));

            SetStoredJson(store.WorkspaceFilePath, target.Id, "{");
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                capability.UpdateResearchExperimentQuestionAsync(target.Id, "should not be written"));
            Assert.Equal("{", ReadStoredJson(store.WorkspaceFilePath, target.Id));
            Assert.Equal(otherJson, ReadStoredJson(store.WorkspaceFilePath, other.Id));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ResearchExperiment CreateExperiment(string question)
    {
        Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, question, "setup",
            "software-version", "data-version", ["step one", "step two"], ["source one", "source two"],
            [new ResearchExperimentMeasure("latency", "12.5", "ms"), new ResearchExperimentMeasure("count", "3")],
            out var experiment));
        return Assert.IsType<ResearchExperiment>(experiment);
    }

    private static void AssertUnchanged(ResearchExperiment expected, ResearchExperiment actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.Setup, actual.Setup);
        Assert.Equal(expected.SoftwareVersion, actual.SoftwareVersion);
        Assert.Equal(expected.DataVersion, actual.DataVersion);
        Assert.Equal(expected.ReproductionSteps, actual.ReproductionSteps);
        Assert.Equal(expected.SourceReferences, actual.SourceReferences);
        Assert.Equal(expected.Measures, actual.Measures);
    }

    private static string ReadStoredJson(string databasePath, string id)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", "research.experiment.v1:" + id);
        return Assert.IsType<string>(command.ExecuteScalar());
    }

    private static void SetStoredJson(string databasePath, string id, string value)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$key", "research.experiment.v1:" + id);
        command.Parameters.AddWithValue("$value", value);
        Assert.Equal(1, command.ExecuteNonQuery());
    }
}
