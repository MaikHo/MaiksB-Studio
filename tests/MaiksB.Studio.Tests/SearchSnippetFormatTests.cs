using MaiksB.Studio.Persistence;
using System.Text;

namespace MaiksB.Studio.Tests;

public sealed class SearchSnippetFormatTests
{
    [Fact]
    [Trait("Suite", "Unit")]
    public void ShortMarkedTextAndLiteralBracketsStayReadable()
    {
        var value = $"[literal] {SearchSnippet.MatchStart}target{SearchSnippet.MatchEnd}";
        Assert.Equal("[literal] [target]", SearchSnippet.Format(value, markersTrusted: true));
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public void CenteredWindowRespectsSupplementaryScalarsAtBothEdges()
    {
        // Match opens at 402, so the intended window start at 322 would be
        // inside the first emoji. Another emoji crosses the right-hand budget.
        var value = new string('x', 321) + "😀" + new string('y', 79) +
            SearchSnippet.MatchStart + "target" + SearchSnippet.MatchEnd +
            new string('z', 230) + "😀" + new string('q', 20);
        var displayed = SearchSnippet.Format(value, markersTrusted: true);
        Assert.StartsWith("…", displayed);
        Assert.EndsWith("z…", displayed);
        Assert.Contains("[target]", displayed);
        Assert.Equal(319, displayed.Length);
        var utf8 = new UTF8Encoding(false, true);
        Assert.Equal(displayed, utf8.GetString(utf8.GetBytes(displayed)));
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public void OversizedOrUnavailableMarkedSpanFallsBackToBoundedPrefix()
    {
        var oversized = new string('x', 400) + SearchSnippet.MatchStart +
            new string('a', 319) + SearchSnippet.MatchEnd;
        var missingEnd = new string('x', 400) + SearchSnippet.MatchStart + "target";
        foreach (var marked in new[] { oversized, missingEnd })
            Assert.Equal(new string('x', 320), SearchSnippet.Format(marked, markersTrusted: true));
    }
}
