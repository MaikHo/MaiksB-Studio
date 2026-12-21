using System.Reflection;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

/// <summary>Checks research data through the existing snapshot and detached restore test mechanisms.</summary>
public sealed class ResearchExperimentSnapshotRoundTripTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ResearchExperimentsRoundTripThroughWorkspaceSnapshotAndExistingDetachedProbe()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-research-snapshot-tests", Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "workspace-a");
        var otherRoot = Path.Combine(root, "workspace-b");
        var detachedRoot = Path.Combine(root, "detached-target");
        var snapshotPath = Path.Combine(root, "snapshot.sqlite");
        Directory.CreateDirectory(root);

        try
        {
            var sourceId = WorkspaceId.Create();
            var otherId = WorkspaceId.Create();
            var source = await WorkspaceStore.OpenAsync(sourceRoot, sourceId);
            var other = await WorkspaceStore.OpenAsync(otherRoot, otherId);
            var operations = new ResearchExperimentOperations();

            var expected = new[]
            {
                await Create(operations, sourceId, source, ResearchExperimentKind.Example, "Example question — Δ", "worked setup with spaces",
                    ["first step", "second\tstep"], ["paper: alpha", "dataset: beta"],
                    [new("count", "2", "items"), new("ratio", "0.5", null)], string.Empty),
                await Create(operations, sourceId, source, ResearchExperimentKind.Simulation, "Simulation question?", "simulated setup",
                    ["seed 17", "run deterministic model"], ["model notes"],
                    [new("iterations", "17", "runs"), new("state", "stable")], string.Empty),
                await Create(operations, sourceId, source, ResearchExperimentKind.Measurement, "Measured value?", "bench rig µ-2",
                    ["warm up", "measure once"], ["lab log Ω", "instrument card"],
                    [new("latency", "12.4", "ms"), new("temperature", "21.0", "°C")],
                    " raw note with spaces  \r\nUnicode: λ, 雪\nlast line\r")
            };

            var foreign = await Create(operations, otherId, other, ResearchExperimentKind.Measurement, "B only", "foreign synthetic workspace",
                ["do not copy"], ["B source"], [new("marker", "workspace-b") , new("sentinel", "private-to-b")], "B raw data");

            var sourceBefore = await ReadExperiments(sourceId, source);
            Assert.Equal(expected.Select(x => x.Id).Order(StringComparer.Ordinal),
                sourceBefore.Select(x => x.Id).Order(StringComparer.Ordinal));
            var exportsBefore = ExportAll(sourceBefore);
            var otherBefore = await ReadExperiments(otherId, other);
            Assert.Equal([foreign.Id], otherBefore.Select(x => x.Id));

            var snapshot = await new CreateWorkspaceSnapshot().ExecuteAsync(sourceId,
                (IWorkspaceSnapshotStore)source, snapshotPath);
            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshot.Status);

            // Mutate A after the immutable snapshot so the detached result must remain a view of snapshot time.
            var postSnapshot = await Create(operations, sourceId, source, ResearchExperimentKind.Example, "Created after snapshot", "later state",
                ["later step"], ["later source"], [new("later", "excluded") , new("later-two", "excluded")], "not in snapshot");
            var sourceBytes = await File.ReadAllBytesAsync(source.WorkspaceFilePath);
            var otherBytes = await File.ReadAllBytesAsync(other.WorkspaceFilePath);
            var snapshotBytes = await File.ReadAllBytesAsync(snapshotPath);

            var probe = typeof(WorkspaceRestoreProbeTests).GetMethod("RestoreProbeAsync",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(probe);
            var invocation = Assert.IsAssignableFrom<Task>(probe!.Invoke(null, [snapshotPath, sourceId, detachedRoot]));
            await invocation;
            Assert.Equal("Restored", invocation.GetType().GetProperty("Result")?.GetValue(invocation)?.ToString());

            var detached = await WorkspaceStore.OpenAsync(detachedRoot, sourceId);
            var restored = await ReadExperiments(sourceId, detached);
            Assert.Equal(sourceBefore.Select(x => x.Id), restored.Select(x => x.Id));
            Assert.DoesNotContain(restored, item => item.Id == postSnapshot.Id);
            Assert.DoesNotContain(restored, item => item.Id == foreign.Id);
            Assert.Equal(exportsBefore, ExportAll(restored));

            Assert.Equal(sourceBytes, await File.ReadAllBytesAsync(source.WorkspaceFilePath));
            Assert.Equal(otherBytes, await File.ReadAllBytesAsync(other.WorkspaceFilePath));
            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<ResearchExperiment> Create(ResearchExperimentOperations operations, WorkspaceId id,
        WorkspaceStore store, ResearchExperimentKind kind, string question, string setup, string[] steps,
        string[] sources, ResearchExperimentMeasure[] measures, string rawObservations)
    {
        Assert.True(ResearchExperiment.TryCreate(kind, question, setup, "software 10.0", "dataset v3",
            steps, sources, measures, out var experiment));
        var created = await operations.CreateAsync(id, (IWorkspaceResearchExperimentStore)store, experiment!);
        Assert.Equal(ResearchExperimentOperationStatus.Completed, created.Status);
        if (rawObservations.Length > 0)
        {
            var update = await operations.UpdateRawObservationsAsync(id, (IWorkspaceResearchExperimentStore)store,
                experiment!.Id, string.Empty, rawObservations);
            Assert.Equal(ResearchExperimentOperationStatus.Completed, update.Status);
            return update.Experiment!;
        }
        return created.Experiment!;
    }

    private static async Task<IReadOnlyList<ResearchExperiment>> ReadExperiments(WorkspaceId id, WorkspaceStore store)
    {
        var result = await new ResearchExperimentOperations().ListAsync(id, (IWorkspaceResearchExperimentStore)store);
        Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
        return result.Experiments;
    }

    private static string[] ExportAll(IReadOnlyList<ResearchExperiment> experiments) =>
    [
        ResearchExperimentJson.Export(experiments),
        ResearchExperimentJson.ExportWithRawObservations(experiments),
        string.Join("\n---\n", experiments.Select(ResearchExperimentMarkdown.Render)),
        ResearchExperimentCsv.Export(experiments)
    ];
}
