using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using System.Globalization;
using System.Text.Json;

namespace MaiksB.Studio.Core.Tests;

public sealed class ResearchExperimentTests
{
    [Theory]
    [InlineData(0xD800)]
    [InlineData(0xDC00)]
    public void RejectsUnpairedSurrogatesInManualFields(int codeUnit)
    {
        var text = "x" + (char)codeUnit;
        AssertRejected(question: text);
        AssertRejected(setup: text);
        AssertRejected(softwareVersion: text);
        AssertRejected(dataVersion: text);
        AssertRejected(reproductionSteps: ["step", text]);
        AssertRejected(sourceReferences: ["source", text]);
        AssertRejected(measures: [new(text, "1")]);
        AssertRejected(measures: [new("count", text)]);
        AssertRejected(measures: [new("count", "1", text)]);
        Assert.False(ResearchExperiment.TryRestore(Guid.NewGuid().ToString("N"), ResearchExperimentKind.Example,
            "q", "s", "v", "d", ["step"], ["source"], [new("count", "1")], text, out _));
    }

    [Fact]
    public void TryCreateRejectsMissingRequiredFieldsAndCollections()
    {
        AssertRejected(question: null);
        AssertRejected(setup: " ");
        AssertRejected(softwareVersion: null);
        AssertRejected(dataVersion: "");
        AssertRejected(reproductionSteps: []);
        AssertRejected(sourceReferences: []);
        AssertRejected(measures: []);
        AssertRejected(reproductionSteps: [" "]);
        AssertRejected(sourceReferences: [""]);
        AssertRejected(measures: [new ResearchExperimentMeasure("latency", " ", "ms")]);
        AssertRejected(kind: (ResearchExperimentKind)999);
        Assert.False(ResearchExperiment.TryCreate(ResearchExperimentKind.Example, "q", "setup", "tool", "data",
            null, null, null, out var missingCollections));
        Assert.Null(missingCollections);
    }

    [Fact]
    public void KindRemainsExplicitAndMarkdownDistinguishesAllThreeKinds()
    {
        var examples = Enum.GetValues<ResearchExperimentKind>()
            .Select(kind => Create(kind))
            .Select(ResearchExperimentMarkdown.Render)
            .ToArray();

        Assert.Contains("`Example`", examples[0], StringComparison.Ordinal);
        Assert.Contains("`Simulation`", examples[1], StringComparison.Ordinal);
        Assert.Contains("`Measurement`", examples[2], StringComparison.Ordinal);
        Assert.Equal(3, examples.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void MarkdownIsStableForSameInputAndKeepsDataInLiteralCodeSpans()
    {
        var experiment = Create(ResearchExperimentKind.Measurement,
            question: "Does `sample` [work]?",
            reproductionSteps: ["Run step\nagain", "Use ``quoted`` input"]);

        var first = ResearchExperimentMarkdown.Render(experiment);
        var second = ResearchExperimentMarkdown.Render(experiment);

        Assert.Equal(first, second);
        Assert.Contains("``Does `sample` [work]?``", first, StringComparison.Ordinal);
        Assert.Contains("~~~\nRun step\nagain\n~~~", first, StringComparison.Ordinal);
        Assert.Contains("```Use ``quoted`` input```", first, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkdownPreservesTwoReproductionLinesLiterallyWithLf()
    {
        var experiment = Create(ResearchExperimentKind.Measurement,
            reproductionSteps: ["first line\nsecond line"]);

        var markdown = ResearchExperimentMarkdown.Render(experiment);

        Assert.Contains("~~~\nfirst line\nsecond line\n~~~\n", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void TryCreateCopiesCallerCollections()
    {
        var steps = new List<string> { "step 1" };
        var experiment = Create(ResearchExperimentKind.Example, reproductionSteps: steps);
        steps[0] = "changed";

        Assert.Equal("step 1", experiment.ReproductionSteps[0]);
    }

    [Fact]
    public void JsonExportIsParseableStableVersionedAndKeepsKindsAndListOrder()
    {
        var experiments = new[]
        {
            Create(ResearchExperimentKind.Measurement, question: "third"),
            Create(ResearchExperimentKind.Example, question: "first"),
            Create(ResearchExperimentKind.Simulation, question: "second")
        };

        var first = ResearchExperimentJson.Export(experiments);
        var second = ResearchExperimentJson.Export(experiments);

        Assert.Equal(first, second);
        using var json = JsonDocument.Parse(first);
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(["schemaVersion", "experiments"], root.EnumerateObject().Select(property => property.Name));
        var exported = root.GetProperty("experiments").EnumerateArray().ToArray();
        Assert.Equal(["measurement", "example", "simulation"],
            exported.Select(item => item.GetProperty("kind").GetString()));
        Assert.Equal(["third", "first", "second"],
            exported.Select(item => item.GetProperty("question").GetString()));
        Assert.Equal(["kind", "question", "setup", "softwareVersion", "dataVersion", "reproductionSteps",
                "sourceReferences", "measures"],
            exported[0].EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void JsonV1BytesRemainThePinnedProjectionWhenRawObservationsExist()
    {
        var experiment = Create(ResearchExperimentKind.Example, question: "golden question");
        Assert.True(ResearchExperiment.TryRestore(experiment.Id, experiment.Kind, experiment.Question, experiment.Setup,
            experiment.SoftwareVersion, experiment.DataVersion, experiment.ReproductionSteps,
            experiment.SourceReferences, experiment.Measures, "must stay out", out var withRaw));

        const string expected = """
            {
              "schemaVersion": 1,
              "experiments": [
                {
                  "kind": "example",
                  "question": "golden question",
                  "setup": "Synthetic setup",
                  "softwareVersion": "tool 1.0",
                  "dataVersion": "dataset v1",
                  "reproductionSteps": [
                    "Record the synthetic observation"
                  ],
                  "sourceReferences": [
                    "https://example.invalid/source"
                  ],
                  "measures": [
                    {
                      "name": "duration",
                      "value": "12",
                      "unit": "ms"
                    }
                  ]
                }
              ]
            }
            """;
        Assert.Equal(expected, ResearchExperimentJson.Export([withRaw!]));
    }

    [Fact]
    public void JsonExportPreservesLiteralStringsAndIncludesOptionalUnitsAsNull()
    {
        const string question = "line one\nquoted: \"literal\"";
        const string sourceReference = "source\n\"reference\"";
        const string measureValue = "12\n\"raw value\"";
        Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, question, "setup", "tool",
            "data", ["step\n\"two\""], [sourceReference],
            [new ResearchExperimentMeasure("duration", measureValue, "ms"),
                new ResearchExperimentMeasure("note", "not converted", null)], out var experiment));

        using var json = JsonDocument.Parse(ResearchExperimentJson.Export([experiment!]));
        var exported = json.RootElement.GetProperty("experiments")[0];
        Assert.Equal(question, exported.GetProperty("question").GetString());
        Assert.Equal("step\n\"two\"", exported.GetProperty("reproductionSteps")[0].GetString());
        Assert.Equal(sourceReference, exported.GetProperty("sourceReferences")[0].GetString());
        var measures = exported.GetProperty("measures").EnumerateArray().ToArray();
        Assert.Equal("12\n\"raw value\"", measures[0].GetProperty("value").GetString());
        Assert.Equal("ms", measures[0].GetProperty("unit").GetString());
        Assert.Equal(JsonValueKind.Null, measures[1].GetProperty("unit").ValueKind);
        Assert.Equal("not converted", measures[1].GetProperty("value").GetString());
    }

    [Fact]
    public void JsonV2AddsOnlyRawObservationStringAndKeepsItsExactTextAndOrder()
    {
        const string raw = "  Δ observation\r\nline two\nend  ";
        var experiment = Create(ResearchExperimentKind.Measurement, question: "Unicode 🧪");
        Assert.True(ResearchExperiment.TryRestore(experiment.Id, experiment.Kind, experiment.Question, experiment.Setup,
            experiment.SoftwareVersion, experiment.DataVersion, experiment.ReproductionSteps,
            experiment.SourceReferences, experiment.Measures, raw, out var withRaw));

        var jsonText = ResearchExperimentJson.ExportWithRawObservations([withRaw!]);
        Assert.Equal(jsonText, ResearchExperimentJson.ExportWithRawObservations([withRaw!]));
        using var json = JsonDocument.Parse(jsonText);
        var root = json.RootElement;
        Assert.Equal(2, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(["schemaVersion", "experiments"], root.EnumerateObject().Select(property => property.Name));
        var item = root.GetProperty("experiments")[0];
        Assert.Equal(["kind", "question", "setup", "softwareVersion", "dataVersion", "reproductionSteps",
                "sourceReferences", "measures", "rawObservations"],
            item.EnumerateObject().Select(property => property.Name));
        Assert.Equal(raw, item.GetProperty("rawObservations").GetString());

        var empty = ResearchExperimentJson.ExportWithRawObservations([experiment]);
        using var emptyJson = JsonDocument.Parse(empty);
        Assert.Equal(string.Empty, emptyJson.RootElement.GetProperty("experiments")[0]
            .GetProperty("rawObservations").GetString());
    }

    [Fact]
    public void CsvExportUsesStableFlatColumnsAndPreservesInputOrderAndValues()
    {
        var first = Create(ResearchExperimentKind.Measurement, question: "second", reproductionSteps: ["step 2"]);
        Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Example, "first", "setup", "tool 1", "data 1",
            ["step 1", "step 1b"], ["source 1", "source 2"],
            [new ResearchExperimentMeasure("duration", "12.50", "ms"),
                new ResearchExperimentMeasure("temperature", "-3.25", "°C")], out var second));

        var priorCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var csv = ResearchExperimentCsv.Export([second!, first]);
            Assert.Equal(csv, ResearchExperimentCsv.Export([second!, first]));
            Assert.StartsWith("\"experiment_index\",\"kind\",\"question\",\"setup\",\"software_version\",\"data_version\",\"reproduction_steps\",\"source_references\",\"measure_name\",\"measure_value\",\"measure_unit\"\r\n", csv, StringComparison.Ordinal);
            Assert.Contains("\"1\",\"example\",\"first\",\"setup\",\"tool 1\",\"data 1\",\"step 1\nstep 1b\",\"source 1\nsource 2\",\"duration\",\"12.50\",\"ms\"\r\n", csv, StringComparison.Ordinal);
            Assert.Contains("\"1\",\"example\",\"first\",\"setup\",\"tool 1\",\"data 1\",\"step 1\nstep 1b\",\"source 1\nsource 2\",\"temperature\",\"-3.25\",\"°C\"\r\n", csv, StringComparison.Ordinal);
            Assert.Contains("\"2\",\"measurement\",\"second\"", csv, StringComparison.Ordinal);
            Assert.EndsWith("\r\n", csv, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = priorCulture;
        }
    }

    [Fact]
    public void CsvExportQuotesCommasQuotesAndLineBreaksAndUsesEmptyCellForMissingUnit()
    {
        var experiment = Create(ResearchExperimentKind.Measurement, question: "question, with \"quotes\"\r\nnext",
            reproductionSteps: ["first\r\nsecond"]);
        Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, "question", "setup", "tool",
            "data", ["step"], ["source, \"quoted\"\r\nnext"],
            [new ResearchExperimentMeasure("note, name", "line 1\r\nline 2, \"quoted\"", null)], out var withEmptyUnit));

        var csv = ResearchExperimentCsv.Export([experiment, withEmptyUnit!]);

        Assert.Contains("\"question, with \"\"quotes\"\"\r\nnext\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"first\r\nsecond\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"source, \"\"quoted\"\"\r\nnext\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"note, name\",\"line 1\r\nline 2, \"\"quoted\"\"\",\"\"\r\n", csv, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("  +SUM(A1:A2)", "'  +SUM(A1:A2)")]
    [InlineData("\t@command", "'\t@command")]
    [InlineData("-1+1", "'-1+1")]
    [InlineData("-12.50", "-12.50")]
    [InlineData("+2.5e3", "+2.5e3")]
    public void CsvExportDefensivelyNeutralizesFormulaLikeFreeText(string value, string expected)
    {
        var experiment = Create(ResearchExperimentKind.Measurement);
        Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, "synthetic question", "setup",
            "tool", "data", ["step"], ["source"], [new ResearchExperimentMeasure("note", value)],
            out var withFormulaLikeValue));

        var csv = ResearchExperimentCsv.Export([experiment, withFormulaLikeValue!]);

        Assert.Contains($"\"note\",\"{expected}\",\"\"\r\n", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void CsvExportRejectsNullInputAndPreservesEmptyInputHeader()
    {
        Assert.Throws<ArgumentNullException>(() => ResearchExperimentCsv.Export(null!));
        Assert.Equal("\"experiment_index\",\"kind\",\"question\",\"setup\",\"software_version\",\"data_version\",\"reproduction_steps\",\"source_references\",\"measure_name\",\"measure_value\",\"measure_unit\"\r\n",
            ResearchExperimentCsv.Export([]));
    }

    [Fact]
    public async Task WorkspaceOperationsCreateAndReadOnlyThroughTheMatchingCapability()
    {
        var firstWorkspace = WorkspaceId.Create();
        var secondWorkspace = WorkspaceId.Create();
        var firstStore = new MemoryResearchExperimentStore(firstWorkspace.Value);
        var secondStore = new MemoryResearchExperimentStore(secondWorkspace.Value);
        var operations = new ResearchExperimentOperations();
        var experiment = Create(ResearchExperimentKind.Simulation, question: "synthetic workspace-bound question",
            reproductionSteps: ["record state", "compare result"]);
        var originalJson = ResearchExperimentJson.Export([experiment]);
        var originalMarkdown = ResearchExperimentMarkdown.Render(experiment);
        var originalCsv = ResearchExperimentCsv.Export([experiment]);

        Assert.True(Guid.TryParseExact(experiment.Id, "N", out _));
        var created = await operations.CreateAsync(firstWorkspace, firstStore, experiment);
        Assert.Equal(ResearchExperimentOperationStatus.Completed, created.Status);
        Assert.Equal(experiment.Id, Assert.IsType<ResearchExperiment>(created.Experiment).Id);

        var read = await operations.GetAsync(firstWorkspace, firstStore, experiment.Id);
        var listed = await operations.ListAsync(firstWorkspace, firstStore);
        var stored = Assert.IsType<ResearchExperiment>(read.Experiment);
        Assert.Equal(ResearchExperimentOperationStatus.Completed, read.Status);
        Assert.Equal(ResearchExperimentOperationStatus.Completed, listed.Status);
        Assert.Equal(experiment.Id, stored.Id);
        Assert.Equal(ResearchExperimentKind.Simulation, stored.Kind);
        Assert.Equal(experiment.Question, stored.Question);
        Assert.Equal(experiment.Setup, stored.Setup);
        Assert.Equal(experiment.SoftwareVersion, stored.SoftwareVersion);
        Assert.Equal(experiment.DataVersion, stored.DataVersion);
        Assert.Equal(experiment.ReproductionSteps, stored.ReproductionSteps);
        Assert.Equal(experiment.SourceReferences, stored.SourceReferences);
        Assert.Equal(experiment.Measures, stored.Measures);
        Assert.Equal(stored, Assert.Single(listed.Experiments));
        Assert.Equal(originalJson, ResearchExperimentJson.Export([stored]));
        Assert.Equal(originalMarkdown, ResearchExperimentMarkdown.Render(stored));
        Assert.Equal(originalCsv, ResearchExperimentCsv.Export([stored]));

        var otherExperiment = Create(ResearchExperimentKind.Example, question: "second workspace example");
        Assert.Equal(ResearchExperimentOperationStatus.Completed,
            (await operations.CreateAsync(secondWorkspace, secondStore, otherExperiment)).Status);
        Assert.Equal(otherExperiment.Id,
            (await operations.GetAsync(secondWorkspace, secondStore, otherExperiment.Id)).Experiment?.Id);
        Assert.DoesNotContain(firstStore.Entries.Values, entry => entry.Id == otherExperiment.Id);

        var createsBeforeMismatch = firstStore.CreateCount;
        var readsBeforeMismatch = firstStore.GetCount;
        var listsBeforeMismatch = firstStore.ListCount;
        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch,
            (await operations.CreateAsync(secondWorkspace, firstStore, experiment)).Status);
        var mismatchedRead = await operations.GetAsync(secondWorkspace, firstStore, experiment.Id);
        var mismatchedList = await operations.ListAsync(secondWorkspace, firstStore);
        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch, mismatchedRead.Status);
        Assert.Null(mismatchedRead.Experiment);
        Assert.Equal(ResearchExperimentOperationStatus.WorkspaceMismatch, mismatchedList.Status);
        Assert.Empty(mismatchedList.Experiments);
        Assert.Equal(createsBeforeMismatch, firstStore.CreateCount);
        Assert.Equal(readsBeforeMismatch, firstStore.GetCount);
        Assert.Equal(listsBeforeMismatch, firstStore.ListCount);
        Assert.Equal(experiment, Assert.Single(firstStore.Entries.Values));
        Assert.Equal(otherExperiment, Assert.Single(secondStore.Entries.Values));
    }

    [Fact]
    public async Task PreCancelledWorkspaceOperationsDoNotAccessTheCapability()
    {
        var workspace = WorkspaceId.Create();
        var store = new MemoryResearchExperimentStore(workspace.Value);
        var operations = new ResearchExperimentOperations();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operations.CreateAsync(workspace, store, Create(ResearchExperimentKind.Example), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operations.GetAsync(workspace, store, "some-id", cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operations.ListAsync(workspace, store, cancellation.Token));

        Assert.Equal(0, store.CreateCount);
        Assert.Equal(0, store.GetCount);
        Assert.Equal(0, store.ListCount);
        Assert.Equal(0, store.WorkspaceIdReadCount);
        Assert.Empty(store.Entries);
    }

    private sealed class MemoryResearchExperimentStore(string workspaceId) : IWorkspaceResearchExperimentStore
    {
        private readonly string _workspaceId = workspaceId;
        public string WorkspaceId
        {
            get
            {
                WorkspaceIdReadCount++;
                return _workspaceId;
            }
        }
        public Dictionary<string, ResearchExperiment> Entries { get; } = new(StringComparer.Ordinal);
        public int CreateCount { get; private set; }
        public int GetCount { get; private set; }
        public int ListCount { get; private set; }
        public int WorkspaceIdReadCount { get; private set; }

        public Task CreateResearchExperimentAsync(ResearchExperiment experiment,
            CancellationToken cancellationToken = default)
        {
            CreateCount++;
            cancellationToken.ThrowIfCancellationRequested();
            Entries.Add(experiment.Id, experiment);
            return Task.CompletedTask;
        }

        public Task<ResearchExperiment?> UpdateResearchExperimentQuestionAsync(string experimentId, string question,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Entries.TryGetValue(experimentId, out var current)) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(current.Id, current.Kind, question, current.Setup,
                    current.SoftwareVersion, current.DataVersion, current.ReproductionSteps,
                    current.SourceReferences, current.Measures, out var updated))
                throw new ArgumentException("Invalid question", nameof(question));
            Entries[experimentId] = updated!;
            return Task.FromResult(updated);
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentVersionsAsync(string experimentId,
            string softwareVersion, string dataVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> UpdateResearchExperimentSetupAsync(string experimentId, string setup,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Entries.TryGetValue(experimentId, out var current)) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(current.Id, current.Kind, current.Question, setup,
                    current.SoftwareVersion, current.DataVersion, current.ReproductionSteps,
                    current.SourceReferences, current.Measures, out var updated))
                throw new ArgumentException("Invalid setup", nameof(setup));
            Entries[experimentId] = updated!;
            return Task.FromResult(updated);
        }
        public Task<ResearchExperiment?> UpdateResearchExperimentReproductionStepsAsync(string experimentId,
            IReadOnlyList<string> reproductionSteps, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Entries.TryGetValue(experimentId, out var current)) return Task.FromResult<ResearchExperiment?>(null);
            if (!ResearchExperiment.TryRestore(current.Id, current.Kind, current.Question, current.Setup,
                    current.SoftwareVersion, current.DataVersion, reproductionSteps, current.SourceReferences,
                    current.Measures, out var updated)) throw new ArgumentException("Invalid reproduction steps", nameof(reproductionSteps));
            Entries[experimentId] = updated!;
            return Task.FromResult(updated);
        }

        public Task<ResearchExperiment?> UpdateResearchExperimentSourceReferencesAsync(string experimentId,
            IReadOnlyList<string> sourceReferences, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResearchExperiment?> GetResearchExperimentAsync(string experimentId,
            CancellationToken cancellationToken = default)
        {
            GetCount++;
            cancellationToken.ThrowIfCancellationRequested();
            Entries.TryGetValue(experimentId, out var experiment);
            return Task.FromResult(experiment);
        }

        public Task<IReadOnlyList<ResearchExperiment>> ListResearchExperimentsAsync(
            CancellationToken cancellationToken = default)
        {
            ListCount++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<ResearchExperiment>>(Entries.Values.ToArray());
        }
    }

    private static ResearchExperiment Create(ResearchExperimentKind kind,
        string question = "Synthetic question", IEnumerable<string>? reproductionSteps = null)
    {
        Assert.True(ResearchExperiment.TryCreate(kind, question, "Synthetic setup", "tool 1.0", "dataset v1",
            reproductionSteps ?? ["Record the synthetic observation"], ["https://example.invalid/source"],
            [new ResearchExperimentMeasure("duration", "12", "ms")], out var experiment));
        return experiment!;
    }

    private static void AssertRejected(ResearchExperimentKind kind = ResearchExperimentKind.Example,
        string? question = "Synthetic question", string? setup = "Synthetic setup",
        string? softwareVersion = "tool 1.0", string? dataVersion = "dataset v1",
        IEnumerable<string>? reproductionSteps = null, IEnumerable<string>? sourceReferences = null,
        IEnumerable<ResearchExperimentMeasure>? measures = null)
    {
        Assert.False(ResearchExperiment.TryCreate(kind, question, setup, softwareVersion, dataVersion,
            reproductionSteps ?? ["step"], sourceReferences ?? ["synthetic source"],
            measures ?? [new ResearchExperimentMeasure("duration", "12", "ms")], out var experiment));
        Assert.Null(experiment);
    }
}
