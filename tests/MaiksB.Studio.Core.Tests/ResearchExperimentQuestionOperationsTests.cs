using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class ResearchExperimentQuestionOperationsTests
{
    [Fact]
    public async Task MeasureUpdateValidatesBindingIndexAndAllTextBeforeCallingStore()
    {
        var workspace = WorkspaceId.Create();
        var experiment = CreateExperiment();
        var store = new MemoryStore(workspace.Value, experiment);
        var operations = new ResearchExperimentOperations();
        var expected = experiment.Measures.ToArray();
        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
            (await operations.UpdateMeasureAsync(WorkspaceId.Create(), store, experiment.Id, 0, expected, new("new", "2"))).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
            (await operations.UpdateMeasureAsync(workspace, store, experiment.Id, -1, expected, new("new", "2"))).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
            (await operations.UpdateMeasureAsync(workspace, store, experiment.Id, 0, expected, new(" ", "2"))).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
            (await operations.UpdateMeasureAsync(workspace, store, experiment.Id, 0, expected, new("new", " "))).Status);
        var result = await operations.UpdateMeasureAsync(workspace, store, experiment.Id, 0, expected, new("latency", "4", null));
        Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
        Assert.Equal("4", result.Experiment!.Measures[0].Value);
    }

    [Fact]
    public async Task MeasureAppendRequiresBoundWorkspaceValidInputAndPreservesDuplicateExactRows()
    {
        var workspace = WorkspaceId.Create();
        var experiment = CreateExperiment();
        var store = new MemoryStore(workspace.Value, experiment);
        var operations = new ResearchExperimentOperations();
        var expected = experiment.Measures.ToArray();
        var addition = new ResearchExperimentMeasure(" latency ", " 12.50 ", " ");
        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
            (await operations.AppendMeasureAsync(WorkspaceId.Create(), store, experiment.Id, expected, addition)).Status);
        Assert.Equal(0, store.MeasureAppendCalls);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidExperimentId,
            (await operations.AppendMeasureAsync(workspace, store, " ", expected, addition)).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
            (await operations.AppendMeasureAsync(workspace, store, experiment.Id, expected, new(" ", "2"))).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
            (await operations.AppendMeasureAsync(workspace, store, experiment.Id, expected, new("valid", "\t"))).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
            (await operations.AppendMeasureAsync(workspace, store, experiment.Id, expected, new("valid", "2", "  "))).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidMeasure,
            (await operations.AppendMeasureAsync(workspace, store, experiment.Id,
                expected.Append(new ResearchExperimentMeasure(" ", "3")).ToArray(), new("valid", "2"))).Status);
        Assert.Equal(0, store.MeasureAppendCalls);

        var result = await operations.AppendMeasureAsync(workspace, store, experiment.Id, expected,
            new("latency", "12.5", "ms"));
        Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
        Assert.Equal(expected, result.Experiment!.Measures.Take(expected.Length));
        Assert.Equal(expected[0], result.Experiment.Measures[^1]);
    }

    [Fact]
    public async Task UpdatesOnlyTheQuestionAndRejectsWrongWorkspaceMissingInvalidAndCancelledRequests()
    {
        var workspace = WorkspaceId.Create();
        var otherWorkspace = WorkspaceId.Create();
        var experiment = CreateExperiment();
        var store = new MemoryStore(workspace.Value, experiment);
        var operations = new ResearchExperimentOperations();

        var updated = await operations.UpdateQuestionAsync(workspace, store, experiment.Id, "new exact question\nline 2");
        Assert.Equal(ResearchExperimentOperationStatus.Completed, updated.Status);
        Assert.Equal("new exact question\nline 2", updated.Experiment?.Question);
        Assert.Equal(experiment.Id, updated.Experiment?.Id);
        Assert.Equal(experiment.Kind, updated.Experiment?.Kind);
        Assert.Equal(experiment.Setup, updated.Experiment?.Setup);
        Assert.Equal(experiment.SoftwareVersion, updated.Experiment?.SoftwareVersion);
        Assert.Equal(experiment.DataVersion, updated.Experiment?.DataVersion);
        Assert.Equal(experiment.ReproductionSteps, updated.Experiment?.ReproductionSteps);
        Assert.Equal(experiment.SourceReferences, updated.Experiment?.SourceReferences);
        Assert.Equal(experiment.Measures, updated.Experiment?.Measures);

        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
            (await operations.UpdateQuestionAsync(otherWorkspace, store, experiment.Id, "ignored")).Status);
        Assert.Equal(ResearchExperimentOperationStatus.NotFound,
            (await operations.UpdateQuestionAsync(workspace, store, Guid.NewGuid().ToString("N"), "ignored")).Status);
        Assert.Equal(ResearchExperimentOperationStatus.InvalidQuestion,
            (await operations.UpdateQuestionAsync(workspace, store, experiment.Id, " \t ")).Status);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operations.UpdateQuestionAsync(workspace, store, experiment.Id, "ignored", cancellation.Token));
        Assert.Equal("new exact question\nline 2", store.Entry.Question);
    }

    [Fact]
    public async Task SetupRequiresBoundWorkspaceExistingRecordAndNonblankText()
    {
        var workspace = WorkspaceId.Create();
        var original = CreateExperiment();
        var store = new MemoryStore(workspace.Value, original);
        var operations = new ResearchExperimentOperations();
        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
            (await operations.UpdateSetupAsync(default, store, original.Id, "ignored")).Status);
        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
            (await operations.UpdateSetupAsync(WorkspaceId.Create(), store, original.Id, "ignored")).Status);
        foreach (var invalid in new[] { "", " \t\n" })
            Assert.Equal(ResearchExperimentOperationStatus.InvalidSetup,
                (await operations.UpdateSetupAsync(workspace, store, original.Id, invalid)).Status);
        Assert.Equal(ResearchExperimentOperationStatus.NotFound,
            (await operations.UpdateSetupAsync(workspace, store, "missing", "ignored")).Status);
        Assert.Same(original, store.Entry);
        var result = await operations.UpdateSetupAsync(workspace, store, original.Id, " line one\nline two ");
        Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
        Assert.Equal(" line one\nline two ", result.Experiment?.Setup);
        Assert.Equal(original.Question, store.Entry.Question);
    }

    [Fact]
    public async Task VersionsRequireBoundWorkspaceAndBothFieldsBeforeCallingStore()
    {
        var workspace = WorkspaceId.Create();
        var original = CreateExperiment();
        var store = new MemoryStore(workspace.Value, original);
        var operations = new ResearchExperimentOperations();
        foreach (var foreign in new[] { default(WorkspaceId), WorkspaceId.Create() })
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateVersionsAsync(foreign, store, original.Id, "tool", "data")).Status);
        foreach (var (software, data) in new[] { (" ", "data"), ("tool", "\t") })
            Assert.Equal(ResearchExperimentOperationStatus.InvalidVersions,
                (await operations.UpdateVersionsAsync(workspace, store, original.Id, software, data)).Status);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operations.UpdateVersionsAsync(workspace, store, original.Id, "tool", "data", new CancellationToken(true)));
        Assert.Equal(0, store.VersionCalls);
        Assert.Equal(ResearchExperimentOperationStatus.NotFound,
            (await operations.UpdateVersionsAsync(workspace, store, "missing", "tool", "data")).Status);
        var result = await operations.UpdateVersionsAsync(workspace, store, original.Id, "tool", "data");
        Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
        Assert.Same(original, result.Experiment);
    }

    [Fact]
    public async Task ReproductionStepsRequireNonemptyEntriesAndPreserveOrderAndDuplicates()
    {
        var workspace = WorkspaceId.Create();
        var original = CreateExperiment();
        var store = new MemoryStore(workspace.Value, original);
        var operations = new ResearchExperimentOperations();
        foreach (var foreign in new[] { default(WorkspaceId), WorkspaceId.Create() })
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateReproductionStepsAsync(foreign, store, original.Id, ["ignored"])).Status);
        foreach (var invalid in new IReadOnlyList<string>[] { [], ["one", " "] })
            Assert.Equal(ResearchExperimentOperationStatus.InvalidReproductionSteps,
                (await operations.UpdateReproductionStepsAsync(workspace, store, original.Id, invalid)).Status);
        Assert.Equal(ResearchExperimentOperationStatus.NotFound,
            (await operations.UpdateReproductionStepsAsync(workspace, store, "missing", ["ignored"])).Status);
        var result = await operations.UpdateReproductionStepsAsync(workspace, store, original.Id, ["repeat", "second", "repeat"]);
        Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
        Assert.Equal(["repeat", "second", "repeat"], store.Entry.ReproductionSteps);
        Assert.Equal(original.Id, result.Experiment?.Id);
        Assert.Equal(original.Question, result.Experiment?.Question);
        Assert.Equal(original.Setup, result.Experiment?.Setup);
        Assert.Equal(original.SourceReferences, result.Experiment?.SourceReferences);
        Assert.Equal(original.Measures, result.Experiment?.Measures);
    }

    [Fact]
    public async Task SourceReferencesRequireBoundWorkspaceNonemptyLinesAndPreserveOrderAndDuplicates()
    {
        var workspace = WorkspaceId.Create();
        var original = CreateExperiment();
        var store = new MemoryStore(workspace.Value, original);
        var operations = new ResearchExperimentOperations();
        foreach (var foreign in new[] { default(WorkspaceId), WorkspaceId.Create() })
            Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
                (await operations.UpdateSourceReferencesAsync(foreign, store, original.Id, ["ignored"])).Status);
        foreach (var invalid in new IReadOnlyList<string>[] { [], ["one", " "] })
            Assert.Equal(ResearchExperimentOperationStatus.InvalidSourceReferences,
                (await operations.UpdateSourceReferencesAsync(workspace, store, original.Id, invalid)).Status);
        Assert.Equal(ResearchExperimentOperationStatus.NotFound,
            (await operations.UpdateSourceReferencesAsync(workspace, store, "missing", ["ignored"])).Status);
        var result = await operations.UpdateSourceReferencesAsync(workspace, store, original.Id,
            ["repeat", "second", "repeat"]);
        Assert.Equal(ResearchExperimentOperationStatus.Completed, result.Status);
        Assert.Equal(["repeat", "second", "repeat"], store.Entry.SourceReferences);
        Assert.Equal(original.Id, result.Experiment?.Id);
        Assert.Equal(original.Question, result.Experiment?.Question);
        Assert.Equal(original.ReproductionSteps, result.Experiment?.ReproductionSteps);
        Assert.Equal(original.Measures, result.Experiment?.Measures);
    }

    private static ResearchExperiment CreateExperiment()
    {
        Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, "original question", "setup",
            "software-version", "data-version", ["step one", "step two"], ["source one", "source two"],
            [new ResearchExperimentMeasure("latency", "12.5", "ms")], out var experiment));
        return Assert.IsType<ResearchExperiment>(experiment);
    }

    private sealed class MemoryStore(string workspaceId, ResearchExperiment entry) : IWorkspaceResearchExperimentStore
    {
        public int MeasureAppendCalls { get; private set; }
        public string WorkspaceId { get; } = workspaceId;
        public ResearchExperiment Entry { get; private set; } = entry;
        public Task CreateResearchExperimentAsync(ResearchExperiment experiment, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Entry.Id != experimentId) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(Entry.Id, Entry.Kind, Entry.Question, Entry.Setup, Entry.SoftwareVersion,
                    Entry.DataVersion, reproductionSteps, Entry.SourceReferences, Entry.Measures, out var updated))
                throw new ArgumentException("Invalid reproduction steps", nameof(reproductionSteps));
            Entry = updated!;
            return Task.FromResult(updated);
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Entry.Id != experimentId) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(Entry.Id, Entry.Kind, Entry.Question, Entry.Setup, Entry.SoftwareVersion,
                    Entry.DataVersion, Entry.ReproductionSteps, sourceReferences, Entry.Measures, out var updated))
                throw new ArgumentException("Invalid source references", nameof(sourceReferences));
            Entry = updated!;
            return Task.FromResult(updated);
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentMeasureAsync(string experimentId, int measureIndex,
            IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Entry.Id != experimentId || !Entry.Measures.SequenceEqual(expectedMeasures)) return Task.FromResult<ResearchExperiment?>(null);
            var measures = Entry.Measures.ToArray(); measures[measureIndex] = measure;
            if (!ResearchExperiment.TryRestore(Entry.Id, Entry.Kind, Entry.Question, Entry.Setup, Entry.SoftwareVersion,
                    Entry.DataVersion, Entry.ReproductionSteps, Entry.SourceReferences, measures, out var updated))
                throw new ArgumentException("Invalid measure", nameof(measure));
            Entry = updated!; return Task.FromResult(updated);
        }
        public Task<ResearchExperiment?> AppendResearchExperimentMeasureAsync(string experimentId,
            IReadOnlyList<ResearchExperimentMeasure> expectedMeasures, ResearchExperimentMeasure measure,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MeasureAppendCalls++;
            if (Entry.Id != experimentId || !Entry.Measures.SequenceEqual(expectedMeasures)) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(Entry.Id, Entry.Kind, Entry.Question, Entry.Setup, Entry.SoftwareVersion,
                    Entry.DataVersion, Entry.ReproductionSteps, Entry.SourceReferences, Entry.Measures.Append(measure), out var updated))
                throw new ArgumentException("Invalid measure", nameof(measure));
            Entry = updated!;
            return Task.FromResult(updated);
        }
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Entry.Id != experimentId) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(Entry.Id, Entry.Kind, question, Entry.Setup, Entry.SoftwareVersion,
                    Entry.DataVersion, Entry.ReproductionSteps, Entry.SourceReferences, Entry.Measures, out var updated))
                throw new ArgumentException("Invalid question", nameof(question));
            Entry = updated!;
            return Task.FromResult(updated);
        }
        public int VersionCalls { get; private set; }
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default)
        {
            VersionCalls++;
            return Task.FromResult<ResearchExperiment?>(experimentId == Entry.Id ? Entry : null);
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Entry.Id != experimentId) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(Entry.Id, Entry.Kind, Entry.Question, setup, Entry.SoftwareVersion,
                    Entry.DataVersion, Entry.ReproductionSteps, Entry.SourceReferences, Entry.Measures, out var updated))
                throw new ArgumentException("Invalid setup", nameof(setup));
            Entry = updated!;
            return Task.FromResult(updated);
        }
    }
}
