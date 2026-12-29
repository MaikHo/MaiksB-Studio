namespace MaiksB.Studio.Persistence;

/// <summary>Bounds inert FTS excerpt text without changing hit identity or ranking.</summary>
internal static class SearchSnippet
{
    internal const char MatchStart = '\uFDD0';
    internal const char MatchEnd = '\uFDD1';
    private const int MaximumLength = 320;
    private const char Ellipsis = '…';

    /// <summary>
    /// Keeps the usual prefix when it includes a complete marked match; otherwise selects a
    /// bounded window around the first complete match that fits. Marker positions are accepted
    /// only after the caller has ruled out literal occurrences in the indexed text.
    /// </summary>
    internal static string Format(string snippet, bool markersTrusted)
    {
        if (!markersTrusted) return ClipPrefix(snippet);
        var matchStart = snippet.IndexOf(MatchStart);
        var matchEnd = matchStart < 0 ? -1 : snippet.IndexOf(MatchEnd, matchStart + 1);
        var display = snippet.Replace(MatchStart, '[').Replace(MatchEnd, ']');
        if (display.Length <= MaximumLength) return display;

        // Reserve room for two possible omission marks, even when only one is required.
        const int contentBudget = MaximumLength - 2;
        if (matchStart < 0 || matchEnd <= matchStart || matchEnd < MaximumLength ||
            matchEnd - matchStart + 1 > contentBudget)
            return ClipPrefix(display);

        var matchLength = matchEnd - matchStart + 1;
        var start = Math.Max(0, matchStart - Math.Min(80, contentBudget - matchLength));
        // Advancing from inside a surrogate pair preserves validity and does not lose the match
        // (its opening marker is one standalone UTF-16 code unit).
        if (start > 0 && char.IsHighSurrogate(display[start - 1]) && char.IsLowSurrogate(display[start]))
            start++;
        var end = start + ScalarSafeLength(display.AsSpan(start), contentBudget);
        var prefix = start > 0 ? Ellipsis.ToString() : string.Empty;
        var suffix = end < display.Length ? Ellipsis.ToString() : string.Empty;
        return string.Concat(prefix, display.AsSpan(start, end - start), suffix);
    }

    private static string ClipPrefix(string value) =>
        value[..ScalarSafeLength(value.AsSpan(), MaximumLength)];

    private static int ScalarSafeLength(ReadOnlySpan<char> value, int limit)
    {
        if (value.Length <= limit) return value.Length;
        return char.IsHighSurrogate(value[limit - 1]) && char.IsLowSurrogate(value[limit]) ? limit - 1 : limit;
    }
}
