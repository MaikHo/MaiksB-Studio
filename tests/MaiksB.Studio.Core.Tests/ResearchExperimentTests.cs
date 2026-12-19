using MaiksB.Studio.Core.Research;
using System.Globalization;
using System.Text.Json;

namespace MaiksB.Studio.Core.Tests;

public sealed class ResearchExperimentTests
{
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
