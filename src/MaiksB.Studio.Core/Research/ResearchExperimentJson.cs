using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaiksB.Studio.Core.Research;

/// <summary>Projects manually recorded research experiments to deterministic JSON text without file access.</summary>
public static class ResearchExperimentJson
{
    /// <summary>The version of the explicit JSON export contract.</summary>
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// Returns a JSON document containing only the explicitly projected experiment fields. Input order and text
    /// are retained; source references are descriptive strings and are never opened or resolved.
    /// </summary>
    /// <param name="experiments">Experiments to export in the desired stable order.</param>
    /// <returns>Indented JSON text with schema version 1.</returns>
    public static string Export(IEnumerable<ResearchExperiment> experiments)
    {
        ArgumentNullException.ThrowIfNull(experiments);

        var document = new ExportDocument(CurrentSchemaVersion, experiments.Select(experiment => Project(experiment, false)).ToArray());
        return JsonSerializer.Serialize(document, SerializerOptions);
    }

    /// <summary>Returns schema version 2 with each saved raw observation preserved as a JSON string.</summary>
    /// <param name="experiments">Experiments to export in the desired stable order.</param>
    /// <returns>Indented JSON text with the version 1 projection plus raw observations.</returns>
    public static string ExportWithRawObservations(IEnumerable<ResearchExperiment> experiments)
    {
        ArgumentNullException.ThrowIfNull(experiments);

        var document = new ExportDocument(2, experiments.Select(experiment => Project(experiment, true)).ToArray());
        return JsonSerializer.Serialize(document, SerializerOptions);
    }

    private static ExportExperiment Project(ResearchExperiment experiment, bool includeRawObservations)
    {
        ArgumentNullException.ThrowIfNull(experiment);

        var kind = experiment.Kind switch
        {
            ResearchExperimentKind.Example => "example",
            ResearchExperimentKind.Simulation => "simulation",
            ResearchExperimentKind.Measurement => "measurement",
            _ => throw new ArgumentOutOfRangeException(nameof(experiment), "Unknown research experiment kind.")
        };

        return new ExportExperiment(kind, experiment.Question, experiment.Setup, experiment.SoftwareVersion,
            experiment.DataVersion, experiment.ReproductionSteps.ToArray(), experiment.SourceReferences.ToArray(),
            experiment.Measures.Select(measure => new ExportMeasure(measure.Name, measure.Value, measure.Unit))
                .ToArray(), includeRawObservations ? experiment.RawObservations : null);
    }

    private sealed record ExportDocument(
        [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
        [property: JsonPropertyName("experiments")] IReadOnlyList<ExportExperiment> Experiments);

    private sealed record ExportExperiment(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("question")] string Question,
        [property: JsonPropertyName("setup")] string Setup,
        [property: JsonPropertyName("softwareVersion")] string SoftwareVersion,
        [property: JsonPropertyName("dataVersion")] string DataVersion,
        [property: JsonPropertyName("reproductionSteps")] IReadOnlyList<string> ReproductionSteps,
        [property: JsonPropertyName("sourceReferences")] IReadOnlyList<string> SourceReferences,
        [property: JsonPropertyName("measures")] IReadOnlyList<ExportMeasure> Measures,
        [property: JsonPropertyName("rawObservations"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? RawObservations);

    private sealed record ExportMeasure(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("value")] string Value,
        [property: JsonPropertyName("unit")] string? Unit);
}
