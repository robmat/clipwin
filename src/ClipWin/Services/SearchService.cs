using System.Text.RegularExpressions;
using ClipWin.Models;

namespace ClipWin.Services;

/// <summary>
/// Filters and ranks history items. Pure logic: no WPF types. Ranges always index into item.Title.
/// </summary>
public sealed class SearchService : ISearchService
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    // Fuzzy scoring constants.
    private const double MatchPoints = 1.0;
    private const double WordStartBonus = 8.0;
    private const double ConsecutiveBonus = 10.0; // above WordStartBonus so a contiguous run beats per-word hits
    private const double GapPenalty = 1.0;   // per skipped title character between two matched characters
    private const double EarlyBonusScale = 10.0; // added as Scale / (1 + index) for each matched character
    // Above this length the O(query * title) alignment is skipped in favour of a greedy leftmost match.
    private const int MaxAlignedTitleLength = 2000;

    public IReadOnlyList<SearchResult> Search(IEnumerable<HistoryItem> items, string query, SearchMode mode)
    {
        var list = items.ToList();

        if (string.IsNullOrWhiteSpace(query))
        {
            return list.Select(i => new SearchResult(i, Array.Empty<(int Start, int Length)>(), 0)).ToList();
        }

        return mode switch
        {
            SearchMode.Exact => SearchExact(list, query),
            SearchMode.Regex => SearchRegex(list, query),
            SearchMode.Fuzzy => SearchFuzzy(list, query),
            SearchMode.Mixed => SearchMixed(list, query),
            _ => SearchExact(list, query),
        };
    }

    private static IReadOnlyList<SearchResult> SearchMixed(List<HistoryItem> items, string query)
    {
        var exact = SearchExact(items, query);
        if (exact.Count > 0) return exact;

        var regex = SearchRegex(items, query);
        if (regex.Count > 0) return regex;

        return SearchFuzzy(items, query);
    }

    // ---- Exact ----

    private static IReadOnlyList<SearchResult> SearchExact(List<HistoryItem> items, string query)
    {
        var results = new List<SearchResult>();
        foreach (var item in items)
        {
            var title = item.Title;
            var ranges = new List<(int Start, int Length)>();

            int index = 0;
            while (index <= title.Length - query.Length)
            {
                int found = title.IndexOf(query, index, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                ranges.Add((found, query.Length));
                index = found + query.Length; // non-overlapping occurrences
            }

            // Full text may match where the single-line title does not (newlines, leading spaces).
            bool textHit = ranges.Count > 0
                || (item.Text is { Length: > 0 } text && text.Contains(query, StringComparison.OrdinalIgnoreCase));

            if (textHit)
            {
                results.Add(new SearchResult(item, MergeContiguous(ranges), 1.0));
            }
        }
        return results;
    }

    // ---- Regex ----

    private static IReadOnlyList<SearchResult> SearchRegex(List<HistoryItem> items, string query)
    {
        Regex regex;
        try
        {
            regex = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        }
        catch (ArgumentException)
        {
            return Array.Empty<SearchResult>();
        }

        var results = new List<SearchResult>();
        try
        {
            foreach (var item in items)
            {
                var title = item.Title;
                var ranges = new List<(int Start, int Length)>();
                foreach (Match match in regex.Matches(title))
                {
                    if (match.Length > 0) ranges.Add((match.Index, match.Length));
                }

                bool hit = regex.IsMatch(title)
                    || (item.Text is { Length: > 0 } text && regex.IsMatch(text));

                if (hit) results.Add(new SearchResult(item, MergeContiguous(ranges), 1.0));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Pathological pattern: keep what was found so far instead of stalling the popup.
        }
        return results;
    }

    // ---- Fuzzy ----

    private static IReadOnlyList<SearchResult> SearchFuzzy(List<HistoryItem> items, string query)
    {
        var results = new List<SearchResult>();
        foreach (var item in items)
        {
            if (!TryFuzzyMatch(item.Title, query, out var positions, out double score)) continue;
            results.Add(new SearchResult(item, PositionsToRanges(positions), score));
        }

        // OrderByDescending is stable: equal scores keep input order.
        return results.OrderByDescending(r => r.Score).ToList();
    }

    /// <summary>
    /// Finds the best-scoring in-order (subsequence) alignment of query in title, case-insensitively.
    /// Uses a dynamic programme over (query index, title index) for titles up to MaxAlignedTitleLength,
    /// and a greedy leftmost alignment for longer ones.
    /// </summary>
    internal static bool TryFuzzyMatch(string title, string query, out int[] positions, out double score)
    {
        positions = Array.Empty<int>();
        score = 0;

        int m = query.Length;
        int n = title.Length;
        if (m == 0 || m > n) return false;

        var lowerTitle = title.ToLowerInvariant();
        var lowerQuery = query.ToLowerInvariant();

        if (n > MaxAlignedTitleLength)
        {
            return TryGreedy(title, lowerTitle, lowerQuery, out positions, out score);
        }

        // prev[j]: best score for query[0..i-1] with query[i-1] matched at title index j (-inf if impossible).
        var prev = new double[n];
        var cur = new double[n];
        var back = new int[m, n];

        for (int j = 0; j < n; j++)
        {
            prev[j] = lowerTitle[j] == lowerQuery[0] ? CharScore(title, j) : double.NegativeInfinity;
            back[0, j] = -1;
        }

        for (int i = 1; i < m; i++)
        {
            // gapBest = max over k < j of prev[k] - GapPenalty * (j - k - 1), with its argmax k.
            double gapBest = double.NegativeInfinity;
            int gapArg = -1;

            for (int j = 0; j < n; j++)
            {
                cur[j] = double.NegativeInfinity;
                back[i, j] = -1;

                if (j > 0 && lowerTitle[j] == lowerQuery[i])
                {
                    double consecutive = prev[j - 1] + ConsecutiveBonus;   // valid only if prev[j-1] finite
                    double best;
                    int arg;
                    if (j - 1 >= 0 && consecutive > double.NegativeInfinity && consecutive >= gapBest)
                    {
                        best = consecutive;
                        arg = j - 1;
                    }
                    else
                    {
                        best = gapBest;
                        arg = gapArg;
                    }

                    if (arg >= 0 && best > double.NegativeInfinity)
                    {
                        cur[j] = best + CharScore(title, j);
                        back[i, j] = arg;
                    }
                }

                // Extend the gap window to include k = j for the next position.
                double carried = gapBest - GapPenalty;
                if (prev[j] > double.NegativeInfinity && prev[j] >= carried)
                {
                    gapBest = prev[j];
                    gapArg = j;
                }
                else
                {
                    gapBest = carried;
                }
            }

            (prev, cur) = (cur, prev);
        }

        double bestEnd = double.NegativeInfinity;
        int endIndex = -1;
        for (int j = 0; j < n; j++)
        {
            if (prev[j] > bestEnd)
            {
                bestEnd = prev[j];
                endIndex = j;
            }
        }
        if (endIndex < 0 || bestEnd == double.NegativeInfinity) return false;

        positions = new int[m];
        positions[m - 1] = endIndex;
        for (int i = m - 1; i > 0; i--)
        {
            positions[i - 1] = back[i, positions[i]];
        }
        score = bestEnd;
        return true;
    }

    private static bool TryGreedy(string title, string lowerTitle, string lowerQuery, out int[] positions, out double score)
    {
        positions = new int[lowerQuery.Length];
        int t = 0;
        for (int q = 0; q < lowerQuery.Length; q++)
        {
            while (t < lowerTitle.Length && lowerTitle[t] != lowerQuery[q]) t++;
            if (t >= lowerTitle.Length)
            {
                score = 0;
                return false;
            }
            positions[q] = t++;
        }

        score = 0;
        for (int q = 0; q < positions.Length; q++)
        {
            score += CharScore(title, positions[q]);
            if (q == 0) continue;
            int gap = positions[q] - positions[q - 1] - 1;
            score += gap == 0 ? ConsecutiveBonus : -GapPenalty * gap;
        }
        return true;
    }

    /// <summary>Points for matching title[j]: base, word-start bonus, and an earlier-position bonus.</summary>
    private static double CharScore(string title, int j)
    {
        double s = MatchPoints + EarlyBonusScale / (1 + j);
        if (IsWordStart(title, j)) s += WordStartBonus;
        return s;
    }

    private static bool IsWordStart(string title, int j)
    {
        if (j == 0) return true;
        char prev = title[j - 1];
        char cur = title[j];
        if (!char.IsLetterOrDigit(prev)) return true;                      // after separator or space
        return char.IsUpper(cur) && char.IsLower(prev);                    // camelCase boundary
    }

    // ---- range helpers ----

    private static List<(int Start, int Length)> PositionsToRanges(int[] positions)
    {
        var ranges = new List<(int Start, int Length)>();
        foreach (var p in positions)
        {
            ranges.Add((p, 1));
        }
        return MergeContiguous(ranges);
    }

    /// <summary>Sorts ranges by start and merges touching or overlapping ones.</summary>
    private static List<(int Start, int Length)> MergeContiguous(List<(int Start, int Length)> ranges)
    {
        var merged = new List<(int Start, int Length)>();
        foreach (var r in ranges.OrderBy(r => r.Start))
        {
            if (merged.Count > 0)
            {
                var last = merged[^1];
                int lastEnd = last.Start + last.Length;
                if (r.Start <= lastEnd)
                {
                    int end = Math.Max(lastEnd, r.Start + r.Length);
                    merged[^1] = (last.Start, end - last.Start);
                    continue;
                }
            }
            merged.Add(r);
        }
        return merged;
    }
}
