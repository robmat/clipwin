using ClipWin.Models;
using ClipWin.Services;

namespace ClipWin.Tests;

public class SearchServiceTests
{
    private readonly SearchService _search = new();

    private static HistoryItem Text(string text) => new() { Text = text, ContentHash = text };

    [Fact]
    public void EmptyQuery_ReturnsAllItemsInInputOrderWithZeroScore()
    {
        var items = new[] { Text("beta"), Text("alpha"), Text("gamma") };

        var results = _search.Search(items, "", SearchMode.Fuzzy);

        Assert.Equal(items, results.Select(r => r.Item));
        Assert.All(results, r => Assert.Equal(0, r.Score));
        Assert.All(results, r => Assert.Empty(r.Ranges));
    }

    [Fact]
    public void Exact_IsCaseInsensitive_KeepsInputOrder_AndReportsAllRanges()
    {
        var first = Text("Hello World");
        var second = Text("nothing here");
        var third = Text("say hello again HELLO");

        var results = _search.Search([first, second, third], "hello", SearchMode.Exact);

        Assert.Equal([first, third], results.Select(r => r.Item));
        Assert.Equal([(0, 5)], results[0].Ranges);
        Assert.Equal([(4, 5), (16, 5)], results[1].Ranges);
    }

    [Fact]
    public void Exact_MatchOnlyInFullText_ReturnsItemWithEmptyRanges()
    {
        // Title flattens newlines to spaces, so this only matches in the raw Text.
        var item = Text("foo\nbar");

        var results = _search.Search([item], "foo\nbar", SearchMode.Exact);

        Assert.Single(results);
        Assert.Empty(results[0].Ranges);
    }

    [Fact]
    public void Regex_FindsMatchesInTitle_CaseInsensitive()
    {
        var digits = Text("order 42 and 7");
        var letters = Text("ABC");

        var results = _search.Search([digits, letters], @"\d+", SearchMode.Regex);
        Assert.Equal([digits], results.Select(r => r.Item));
        Assert.Equal([(6, 2), (13, 1)], results[0].Ranges);

        var caseInsensitive = _search.Search([letters], "[a-z]{3}", SearchMode.Regex);
        Assert.Single(caseInsensitive);
        Assert.Equal([(0, 3)], caseInsensitive[0].Ranges);
    }

    [Fact]
    public void Regex_InvalidPattern_ReturnsNoResults()
    {
        var results = _search.Search([Text("anything (")], "(", SearchMode.Regex);

        Assert.Empty(results);
    }

    [Fact]
    public void Fuzzy_MatchesSubsequence_WithRangesOnMatchedCharacters()
    {
        var item = Text("Hello World");

        var results = _search.Search([item], "hw", SearchMode.Fuzzy);

        Assert.Single(results);
        Assert.Equal([(0, 1), (6, 1)], results[0].Ranges);
        Assert.True(results[0].Score > 0);
    }

    [Fact]
    public void Fuzzy_ExcludesNonSubsequences()
    {
        var results = _search.Search([Text("abc")], "cba", SearchMode.Fuzzy);

        Assert.Empty(results);
    }

    [Fact]
    public void Fuzzy_MergesContiguousMatchesIntoRuns()
    {
        var results = _search.Search([Text("Hello")], "hel", SearchMode.Fuzzy);

        Assert.Equal([(0, 3)], results[0].Ranges);
    }

    [Fact]
    public void Fuzzy_RanksConsecutiveMatchesAboveScattered_AndSortsByScore()
    {
        var scattered = Text("c_l_i_p_board");
        var consecutive = Text("clipboard");

        var results = _search.Search([scattered, consecutive], "clip", SearchMode.Fuzzy);

        Assert.Equal([consecutive, scattered], results.Select(r => r.Item));
        Assert.True(results[0].Score > results[1].Score);
        Assert.Equal([(0, 4)], results[0].Ranges);
    }

    [Fact]
    public void Fuzzy_PrefersWordStarts()
    {
        var wordStart = Text("x_foo_bar");
        var midWord = Text("xfoobar");

        var results = _search.Search([midWord, wordStart], "fb", SearchMode.Fuzzy);

        Assert.Equal(wordStart, results[0].Item);
    }

    [Fact]
    public void Fuzzy_IsStableForEqualScores()
    {
        var a = Text("ab");
        var b = Text("ab");

        var results = _search.Search([a, b], "ab", SearchMode.Fuzzy);

        Assert.Same(a, results[0].Item);
        Assert.Same(b, results[1].Item);
    }

    [Fact]
    public void Mixed_ReturnsExactHitsOnly_WhenAnyExist()
    {
        var exact = Text("hello world");
        var fuzzyOnly = Text("h_e_l_l_o");

        var results = _search.Search([fuzzyOnly, exact], "hello", SearchMode.Mixed);

        Assert.Equal([exact], results.Select(r => r.Item));
    }

    [Fact]
    public void Mixed_FallsBackToRegex_ThenFuzzy()
    {
        var regexHit = Text("abc123");
        var fuzzyOnly = Text("a-b-c");

        // No literal "a.c" anywhere, so exact misses; regex "a.c" hits "abc123".
        var viaRegex = _search.Search([fuzzyOnly, regexHit], "a.c", SearchMode.Mixed);
        Assert.Equal([regexHit], viaRegex.Select(r => r.Item));

        // "a-c" is neither an exact substring nor a regex match of "a-b-c", so mixed falls through to fuzzy.
        var viaFuzzy = _search.Search([fuzzyOnly], "a-c", SearchMode.Mixed);
        Assert.Single(viaFuzzy);
        Assert.Equal([(0, 2), (4, 1)], viaFuzzy[0].Ranges);
    }

    [Fact]
    public void Ranges_IndexIntoTitle_NotText()
    {
        // Leading whitespace is trimmed in Title, so ranges must be relative to the trimmed string.
        var item = Text("   needle in haystack");

        var results = _search.Search([item], "needle", SearchMode.Exact);

        Assert.Equal([(0, 6)], results[0].Ranges);
        Assert.Equal("needle", item.Title.Substring(results[0].Ranges[0].Start, results[0].Ranges[0].Length));
    }
}
