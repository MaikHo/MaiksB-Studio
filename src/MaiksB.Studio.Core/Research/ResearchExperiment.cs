using System.Text;

namespace MaiksB.Studio.Core.Research;

/// <summary>Identifies how an experiment record should be interpreted.</summary>
public enum ResearchExperimentKind
{
    /// <summary>A worked example, not presented as a simulation or measurement.</summary>
    Example,
    /// <summary>A simulation, not presented as a real-world measurement.</summary>
    Simulation,
    /// <summary>A measurement, not presented as an example or simulation.</summary>
    Measurement
}

/// <summary>A manually recorded named value and optional unit.</summary>
/// <param name="Name">The label for the recorded measure.</param>
/// <param name="Value">The manually recorded value.</param>
/// <param name="Unit">Optional manually recorded unit.</param>
public sealed record ResearchExperimentMeasure(string Name, string Value, string? Unit = null);

/// <summary>Manual, descriptive experiment data with no execution or persistence behavior.</summary>
public sealed class ResearchExperiment
{
    /// <summary>Maximum UTF-16 code units accepted for one manually entered raw observation field.</summary>
    public const int MaximumRawObservationsLength = 4096;
    private ResearchExperiment(string id, ResearchExperimentKind kind, string question, string setup,
        string softwareVersion, string dataVersion, IReadOnlyList<string> reproductionSteps,
        IReadOnlyList<string> sourceReferences, IReadOnlyList<ResearchExperimentMeasure> measures,
        string rawObservations)
    {
        Id = id;
        Kind = kind;
        Question = question;
        Setup = setup;
        SoftwareVersion = softwareVersion;
        DataVersion = dataVersion;
        ReproductionSteps = reproductionSteps;
        SourceReferences = sourceReferences;
        Measures = measures;
        RawObservations = rawObservations;
    }

    /// <summary>Stable opaque identifier for this validated manual entry.</summary>
    public string Id { get; }

    /// <summary>The explicitly selected example, simulation, or measurement kind.</summary>
    public ResearchExperimentKind Kind { get; }

    /// <summary>The question the experiment record addresses.</summary>
    public string Question { get; }

    /// <summary>The manually described setup.</summary>
    public string Setup { get; }

    /// <summary>The manually recorded software version or state.</summary>
    public string SoftwareVersion { get; }

    /// <summary>The manually recorded data version or state.</summary>
    public string DataVersion { get; }

    /// <summary>Ordered, manually entered steps needed to reproduce the recorded setup.</summary>
    public IReadOnlyList<string> ReproductionSteps { get; }

    /// <summary>Ordered source references supplied with the record; these grant no access to a source.</summary>
    public IReadOnlyList<string> SourceReferences { get; }

    /// <summary>Ordered, manually recorded measures.</summary>
    public IReadOnlyList<ResearchExperimentMeasure> Measures { get; }

    /// <summary>Optional manually recorded plain-text observations, kept separate from measurements.</summary>
    public string RawObservations { get; }

    /// <summary>
    /// Creates a record only when its required text and collections are present. Input order and text are retained;
    /// collection inputs are copied so later caller mutations do not change the record.
    /// </summary>
    public static bool TryCreate(ResearchExperimentKind kind, string? question, string? setup,
        string? softwareVersion, string? dataVersion, IEnumerable<string>? reproductionSteps,
        IEnumerable<string>? sourceReferences, IEnumerable<ResearchExperimentMeasure>? measures,
        out ResearchExperiment? experiment)
    {
        experiment = null;
        if (!Enum.IsDefined(kind) || !HasText(question) || !HasText(setup) ||
            !HasText(softwareVersion) || !HasText(dataVersion) ||
            !TryCopyText(reproductionSteps, out var steps) ||
            !TryCopyText(sourceReferences, out var sources) ||
            !TryCopyMeasures(measures, out var copiedMeasures))
            return false;

        experiment = new ResearchExperiment(Guid.NewGuid().ToString("N"), kind, question!, setup!, softwareVersion!, dataVersion!,
            Array.AsReadOnly(steps), Array.AsReadOnly(sources), Array.AsReadOnly(copiedMeasures), string.Empty);
        return true;
    }

    /// <summary>Rehydrates a validated stored record while preserving its original stable identifier.</summary>
    /// <remarks>This never creates a replacement identifier. Invalid or missing stored identifiers fail.</remarks>
    public static bool TryRestore(string? id, ResearchExperimentKind kind, string? question, string? setup,
        string? softwareVersion, string? dataVersion, IEnumerable<string>? reproductionSteps,
        IEnumerable<string>? sourceReferences, IEnumerable<ResearchExperimentMeasure>? measures,
        out ResearchExperiment? experiment) => TryRestore(id, kind, question, setup, softwareVersion, dataVersion,
            reproductionSteps, sourceReferences, measures, string.Empty, out experiment);

    /// <summary>Rehydrates a validated stored record while preserving its identifier and optional observations.</summary>
    public static bool TryRestore(string? id, ResearchExperimentKind kind, string? question, string? setup,
        string? softwareVersion, string? dataVersion, IEnumerable<string>? reproductionSteps,
        IEnumerable<string>? sourceReferences, IEnumerable<ResearchExperimentMeasure>? measures,
        string? rawObservations, out ResearchExperiment? experiment)
    {
        experiment = null;
        if (!Guid.TryParseExact(id, "N", out var parsedId) ||
            !string.Equals(parsedId.ToString("N"), id, StringComparison.Ordinal) || !Enum.IsDefined(kind) ||
            !HasText(question) || !HasText(setup) || !HasText(softwareVersion) || !HasText(dataVersion) ||
            !TryCopyText(reproductionSteps, out var steps) ||
            !TryCopyText(sourceReferences, out var sources) ||
            !TryCopyMeasures(measures, out var copiedMeasures) || !IsValidRawObservations(rawObservations))
            return false;

        experiment = new ResearchExperiment(id!, kind, question!, setup!, softwareVersion!, dataVersion!,
            Array.AsReadOnly(steps), Array.AsReadOnly(sources), Array.AsReadOnly(copiedMeasures), rawObservations!);
        return true;
    }

    /// <summary>Snapshots a nonempty list of required, well-formed text values in input order.</summary>
    public static bool TryCopyText(IEnumerable<string>? values, out string[] copied)
    {
        copied = [];
        if (values is null) return false;
        copied = values.ToArray();
        return copied.Length > 0 && copied.All(HasText);
    }

    private static bool TryCopyMeasures(IEnumerable<ResearchExperimentMeasure>? values,
        out ResearchExperimentMeasure[] copied)
    {
        copied = [];
        if (values is null) return false;
        copied = values.ToArray();
        return copied.Length > 0 && copied.All(IsValidMeasure);
    }

    /// <summary>Checks the required label and value and any supplied unit before JSON serialization.</summary>
    public static bool IsValidMeasure(ResearchExperimentMeasure? measure) =>
        measure is not null && HasText(measure.Name) && HasText(measure.Value) &&
        (measure.Unit is null || HasText(measure.Unit));

    /// <summary>Accepts nonblank, well-formed UTF-16 without normalizing or replacing input.</summary>
    public static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value) && IsWellFormed(value);

    /// <summary>Allows empty observations and whitespace within the UTF-16 limit.</summary>
    public static bool IsValidRawObservations(string? value) =>
        value is not null && value.Length <= MaximumRawObservationsLength && IsWellFormed(value);

    private static bool IsWellFormed(string value)
    {
        for (var index = 0; index < value.Length;)
        {
            if (!Rune.TryGetRuneAt(value, index, out var rune)) return false;
            index += rune.Utf16SequenceLength;
        }
        return true;
    }
}
