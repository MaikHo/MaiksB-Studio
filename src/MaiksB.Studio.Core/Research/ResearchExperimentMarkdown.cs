using System.Text;

namespace MaiksB.Studio.Core.Research;

/// <summary>Renders a research experiment as deterministic Markdown text without writing a file.</summary>
public static class ResearchExperimentMarkdown
{
    /// <summary>Returns the same Markdown for the same experiment values, independent of time or generated identifiers.</summary>
    public static string Render(ResearchExperiment experiment)
    {
        ArgumentNullException.ThrowIfNull(experiment);
        var output = new StringBuilder();
        output.Append("# Research experiment\n");
        output.Append("- Type: ").Append(Code(experiment.Kind.ToString())).Append('\n');
        output.Append('\n');
        AppendField(output, "Question", experiment.Question);
        AppendField(output, "Setup", experiment.Setup);
        AppendField(output, "Software version or state", experiment.SoftwareVersion);
        AppendField(output, "Data version or state", experiment.DataVersion);
        AppendList(output, "Reproduction steps", experiment.ReproductionSteps);
        AppendList(output, "Source references", experiment.SourceReferences);
        output.Append("## Measures\n");
        foreach (var measure in experiment.Measures)
        {
            output.Append("- ").Append(Code(measure.Name)).Append(": ").Append(Code(measure.Value));
            if (measure.Unit is not null) output.Append(" ").Append(Code(measure.Unit));
            output.Append('\n');
        }
        return output.ToString();
    }

    private static void AppendField(StringBuilder output, string title, string value)
    {
        output.Append("## ").Append(title).Append("\n\n");
        output.Append(Code(value)).Append("\n\n");
    }

    private static void AppendList(StringBuilder output, string title, IReadOnlyList<string> values)
    {
        output.Append("## ").Append(title).Append("\n\n");
        foreach (var value in values) output.Append("- ").Append(Code(value)).Append('\n');
        output.Append('\n');
    }

    private static string Code(string value)
    {
        var normalized = value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n').Replace('\n', ' ');
        var longestRun = 0;
        var currentRun = 0;
        foreach (var character in normalized)
        {
            currentRun = character == '`' ? currentRun + 1 : 0;
            longestRun = Math.Max(longestRun, currentRun);
        }

        var delimiter = new string('`', longestRun + 1);
        var padding = normalized.Length > 0 && (normalized[0] == '`' || normalized[^1] == '`' ||
            normalized[0] == ' ' || normalized[^1] == ' ');
        return padding ? $"{delimiter} {normalized} {delimiter}" : $"{delimiter}{normalized}{delimiter}";
    }
}
