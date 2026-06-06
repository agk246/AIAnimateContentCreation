using System.Text.RegularExpressions;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Research;

/// <summary>
/// Dedicated component for deterministic news normalization and ranking.
/// Keeps scoring logic separate from network-fetching/orchestration concerns.
/// </summary>
public sealed class ResearchNewsProcessor : IResearchNewsProcessor
{
    private static readonly Regex WordSplitRx = new(@"\W+", RegexOptions.Compiled);

    private static readonly HashSet<string> TrendingStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","and","or","but","in","on","at","to","for","of","with",
        "by","from","is","are","was","were","be","been","has","have","had",
        "will","would","could","should","may","can","not","no","new","how",
        "why","what","when","where","who","its","it","this","that","as","up",
        "out","more","than","about","after","before","into","over","all","just",
        "says","said","use","using","used","gets","get","now","via","vs","ai",
    };

    /// <summary>
    /// Scores each article for trendiness based on cross-source keyword frequency,
    /// HackerNews engagement, and recency.
    /// </summary>
    public List<NewsItem> ScoreTrending(List<NewsItem> items)
    {
        if (items.Count == 0) return items;

        var titleWords = items.Select(item =>
        {
            var words = WordSplitRx.Split(item.Title.ToLowerInvariant())
                .Where(w => w.Length >= 4 && !TrendingStopWords.Contains(w))
                .ToHashSet();
            return (item, words);
        }).ToList();

        var keywordFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, words) in titleWords)
            foreach (var w in words)
                keywordFreq[w] = keywordFreq.GetValueOrDefault(w) + 1;

        foreach (var (item, words) in titleWords)
        {
            var crossScore = words
                .Where(w => keywordFreq.GetValueOrDefault(w) >= 2)
                .Sum(w => (keywordFreq[w] - 1) * 200);

            var hnScore = item.Source == "HackerNews" ? item.Points : 0;
            item.TrendingScore = crossScore + hnScore + RecencyBonus(item.Date);
        }

        var scores = items.Select(i => i.TrendingScore).OrderDescending().ToList();
        var topCutoff = scores[Math.Max(0, (int)(scores.Count * 0.2) - 1)];
        var threshold = Math.Max(400, topCutoff);
        foreach (var item in items)
            item.IsTrending = item.TrendingScore >= threshold;

        return [.. items.OrderByDescending(i => i.TrendingScore)];
    }

    /// <summary>
    /// Removes near-duplicates across feeds by canonical URL and normalized title.
    /// </summary>
    public List<NewsItem> DeduplicateNewsItems(List<NewsItem> items)
    {
        if (items.Count <= 1) return items;

        static string CanonicalUrl(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return raw.Trim().ToLowerInvariant();
            var host = uri.Host.Replace("www.", "", StringComparison.OrdinalIgnoreCase).ToLowerInvariant();
            var path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
            return $"{host}{path}";
        }

        static string NormalizeTitle(string? title)
        {
            if (string.IsNullOrWhiteSpace(title)) return string.Empty;
            var t = title.ToLowerInvariant();
            t = Regex.Replace(t, @"\s+", " ").Trim();
            t = Regex.Replace(t, @"\s+[-|:]\s+[a-z0-9 .&]+$", "", RegexOptions.IgnoreCase).Trim();
            return t;
        }

        var byUrl = items
            .GroupBy(i => CanonicalUrl(i.Url), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                if (string.IsNullOrWhiteSpace(g.Key)) return g.First();
                return g.OrderByDescending(x => x.Points)
                        .ThenByDescending(x => x.Title.Length)
                        .First();
            })
            .ToList();

        return byUrl
            .GroupBy(i => NormalizeTitle(i.Title), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.Points)
                          .ThenByDescending(x => x.Description.Length)
                          .First())
            .ToList();
    }

    /// <summary>
    /// Keeps only items published on today's or yesterday's UTC date.
    /// </summary>
    public List<NewsItem> FilterToTodayAndYesterday(List<NewsItem> items)
    {
        var today = DateTime.UtcNow.Date;
        var yesterday = today.AddDays(-1);

        return items
            .Where(i =>
            {
                if (!DateTime.TryParse(i.Date, out var dt)) return false;
                var d = dt.ToUniversalTime().Date;
                return d == today || d == yesterday;
            })
            .ToList();
    }

    private static int RecencyBonus(string dateStr)
    {
        if (!DateTime.TryParse(dateStr, out var dt)) return 0;
        return (DateTime.UtcNow - dt.ToUniversalTime()).TotalHours switch
        {
            < 6 => 500,
            < 24 => 300,
            < 48 => 150,
            < 72 => 50,
            _ => 0,
        };
    }
}
