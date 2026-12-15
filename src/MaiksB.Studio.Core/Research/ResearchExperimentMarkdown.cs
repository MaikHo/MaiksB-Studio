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
        AppendList(output, "Reproduction steps", "Step", experiment.ReproductionSteps);
        AppendList(output, "Source references", "Source", experiment.SourceReferences);
        output.Append("## Measures\n\n");
        for (var index = 0; index < experiment.Measures.Count; index++)
        {
            var measure = experiment.Measures[index];
            output.Append("### Measure ").Append(index + 1).Append("\n\n");
            AppendField(output, "Name", measure.Name);
            AppendField(output, "Value", measure.Value);
            if (measure.Unit is not null) AppendField(output, "Unit", measure.Unit);
        }
        return output.ToString();
    }

    private static void AppendField(StringBuilder output, string title, string value)
    {
        output.Append("## ").Append(title).Append("\n\n");
        output.Append(Code(value)).Append("\n\n");
    }

    private static void AppendList(StringBuilder output, string title, string itemHeading,
        IReadOnlyList<string> values)
    {
        output.Append("## ").Append(title).Append("\n\n");
        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (HasLineBreak(value))
            {
                output.Append("### ").Append(itemHeading).Append(' ').Append(index + 1).Append("\n\n");
                output.Append(Code(value)).Append("\n\n");
            }
            else
            {
                output.Append("- ").Append(Code(value)).Append('\n');
            }
        }
        output.Append('\n');
    }

    private static string Code(string value)
    {
        var normalized = value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        if (normalized.Contains('\n'))
        {
            var longestTildeRun = 0;
            var currentTildeRun = 0;
            foreach (var character in normalized)
            {
                currentTildeRun = character == '~' ? currentTildeRun + 1 : 0;
                longestTildeRun = Math.Max(longestTildeRun, currentTildeRun);
            }

            var fence = new string('~', Math.Max(3, longestTildeRun + 1));
            var trailingLineFeed = normalized.EndsWith('\n') ? string.Empty : "\n";
            return $"{fence}\n{normalized}{trailingLineFeed}{fence}";
        }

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

    private static bool HasLineBreak(string value) => value.Contains('\n') || value.Contains('\r');
}
