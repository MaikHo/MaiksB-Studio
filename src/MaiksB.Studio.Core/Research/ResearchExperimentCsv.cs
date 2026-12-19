using System.Globalization;
using System.Text;

namespace MaiksB.Studio.Core.Research;

/// <summary>Projects manually recorded research measures to deterministic CSV text without file access.</summary>
public static class ResearchExperimentCsv
{
    private static readonly string[] Columns =
    [
        "experiment_index", "kind", "question", "setup", "software_version", "data_version",
        "reproduction_steps", "source_references", "measure_name", "measure_value", "measure_unit"
    ];

    /// <summary>
    /// Exports one row per measure in experiment and measure input order. Experiment metadata and its ordered
    /// steps and source references are repeated on each row; steps and references are joined with line feeds.
    /// Values remain text exactly as entered, except a leading apostrophe is added to formula-like free text
    /// for spreadsheet safety. This defensive measure is not a guarantee for every spreadsheet client.
    /// </summary>
    /// <param name="experiments">Experiments in the desired stable order.</param>
    /// <returns>CSV with a fixed header, comma separators, CRLF record endings, and RFC-style quoted cells.</returns>
    public static string Export(IEnumerable<ResearchExperiment> experiments)
    {
        ArgumentNullException.ThrowIfNull(experiments);

        var output = new StringBuilder();
        AppendRecord(output, Columns);
        var experimentIndex = 0;
        foreach (var experiment in experiments)
        {
            ArgumentNullException.ThrowIfNull(experiment);
            experimentIndex++;
            var kind = experiment.Kind switch
            {
                ResearchExperimentKind.Example => "example",
                ResearchExperimentKind.Simulation => "simulation",
                ResearchExperimentKind.Measurement => "measurement",
                _ => throw new ArgumentOutOfRangeException(nameof(experiments), "Unknown research experiment kind.")
            };

            var steps = string.Join('\n', experiment.ReproductionSteps);
            var sources = string.Join('\n', experiment.SourceReferences);
            foreach (var measure in experiment.Measures)
            {
                AppendRecord(output,
                [
                    experimentIndex.ToString(CultureInfo.InvariantCulture), kind, experiment.Question, experiment.Setup,
                    experiment.SoftwareVersion, experiment.DataVersion, steps, sources, measure.Name, measure.Value,
                    measure.Unit ?? string.Empty
                ]);
            }
        }

        return output.ToString();
    }

    private static void AppendRecord(StringBuilder output, IReadOnlyList<string> fields)
    {
        for (var index = 0; index < fields.Count; index++)
        {
            if (index > 0) output.Append(',');
            AppendCell(output, fields[index]);
        }
        output.Append("\r\n");
    }

    private static void AppendCell(StringBuilder output, string value)
    {
        var safeValue = NeutralizeFormulaLikeText(value);
        output.Append('"').Append(safeValue.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
    }

    private static string NeutralizeFormulaLikeText(string value)
    {
        if (IsInvariantNumber(value)) return value;

        var firstNonWhitespace = 0;
        while (firstNonWhitespace < value.Length && char.IsWhiteSpace(value[firstNonWhitespace]))
            firstNonWhitespace++;

        if (firstNonWhitespace < value.Length && value[firstNonWhitespace] is '=' or '+' or '-' or '@')
            return "'" + value;

        return value;
    }

    private static bool IsInvariantNumber(string value) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
}
