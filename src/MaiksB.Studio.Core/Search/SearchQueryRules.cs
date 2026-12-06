namespace MaiksB.Studio.Core.Search;

/// <summary>Defines the shared bounded literal-query contract independently of its FTS representation.</summary>
public static class SearchQueryRules
{
    /// <summary>Maximum query length in UTF-16 characters.</summary>
    public const int MaximumQueryLength = 128;
    /// <summary>Minimum accepted literal term count.</summary>
    public const int MinimumTermCount = 1;
    /// <summary>Maximum accepted literal term count.</summary>
    public const int MaximumTermCount = 8;
    /// <summary>Minimum accepted result limit.</summary>
    public const int MinimumResultLimit = 1;
    /// <summary>Maximum accepted result limit.</summary>
    public const int MaximumResultLimit = 50;

    /// <summary>Validates and returns the whitespace-separated literal terms without changing their text.</summary>
    /// <param name="query">A nonempty sequence of letters and digits separated by whitespace.</param>
    /// <returns>The original terms in their original order.</returns>
    /// <exception cref="ArgumentException">The query is empty, too long, contains disallowed characters, or has too many terms.</exception>
    public static IReadOnlyList<string> ValidateQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > MaximumQueryLength ||
            query.Any(character => !(char.IsLetterOrDigit(character) || char.IsWhiteSpace(character))))
            throw new ArgumentException("Suche: 1–128 Buchstaben/Ziffern, durch Leerzeichen getrennt.", nameof(query));

        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length is < MinimumTermCount or > MaximumTermCount)
            throw new ArgumentException("Maximal acht Suchbegriffe.", nameof(query));
        return terms;
    }

    /// <summary>Validates the established bounded result count.</summary>
    /// <param name="limit">Requested maximum hit count.</param>
    /// <exception cref="ArgumentOutOfRangeException">The count is outside 1 through 50.</exception>
    public static void ValidateLimit(int limit)
    {
        if (limit is < MinimumResultLimit or > MaximumResultLimit)
            throw new ArgumentOutOfRangeException(nameof(limit));
    }
}
