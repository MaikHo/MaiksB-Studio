using MaiksB.Studio.Core.Research;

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
