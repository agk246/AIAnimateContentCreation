using System.Net;
using System.Text.RegularExpressions;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Data;
using AIAnimateContentCreation.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace AIAnimateContentCreation.Agents.Research;

/// <summary>
/// Thin research orchestrator:
/// - delegates external fact fetching to fact source clients,
/// - delegates live-news processing to news processor,
/// - keeps controller-facing contract stable.
/// </summary>
public class ResearchAgentService(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    ILogger<ResearchAgentService> logger,
    NewsDbContext db,
    IResearchNewsProcessor newsProcessor,
    IResearchNewsSourcesClient newsSourcesClient,
    IResearchFactSourcesClient factSourcesClient) : IResearchAgent
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);
    private static readonly Regex TutorialSuffixRx = new(
        @"\b(tutorial|guide|explained?|for beginners?|basics?|introduction|how to|course)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HtmlTagRx = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WikiFootnoteRx = new(@"\[\d+\]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRx = new(@"\s{2,}", RegexOptions.Compiled);
    private static readonly Regex ProceduralRx = new(
        @"\b(first[,:]?|then[,:]?|next[,:]?|finally[,:]?|step \d|phase \d|\d\.\s)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public async Task<ResearchResult> ResearchAsync(string topic, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(topic))
            return ResearchResult.Empty;

        var normalizedTopic = topic.Trim();
        var normalized = normalizedTopic.ToLowerInvariant();
        var cacheKey = $"research:{normalized}";
        if (cache.TryGetValue(cacheKey, out ResearchResult? cached) && cached != null)
            return cached;

        try
        {
            var subTopic = GetSubTopic(normalizedTopic);
            var wikiTasks = subTopic.Equals(normalizedTopic, StringComparison.OrdinalIgnoreCase)
                ? [factSourcesClient.FetchWikipediaFactsAsync(normalizedTopic, ct)]
                : (Task<List<ResearchFactItem>>[])
                [factSourcesClient.FetchWikipediaFactsAsync(normalizedTopic, ct), factSourcesClient.FetchWikipediaFactsAsync(subTopic, ct)];

            var ddgTask = factSourcesClient.FetchDuckDuckGoFactsAsync(normalizedTopic, ct);
            var newsTask = factSourcesClient.FetchGoogleNewsFactsAsync(normalizedTopic, ct);
            var hnTask = factSourcesClient.FetchHackerNewsFactsAsync(normalizedTopic, ct);
            var blogTask = factSourcesClient.FetchAiBlogFactsAsync(normalizedTopic, ct);

            await Task.WhenAll([ddgTask, newsTask, hnTask, blogTask, .. wikiTasks]);

            var allFacts = ddgTask.Result
                .Concat(newsTask.Result)
                .Concat(hnTask.Result)
                .Concat(blogTask.Result)
                .Concat(wikiTasks.SelectMany(t => t.Result))
                .ToList();

            var facts = MergeAndDeduplicate(allFacts);
            if (facts.Count == 0) return ResearchResult.Empty;

            var sources = new List<string>();
            if (newsTask.Result.Count > 0) sources.Add("Google News");
            if (hnTask.Result.Count > 0) sources.Add("HackerNews");
            if (ddgTask.Result.Count > 0) sources.Add("DuckDuckGo");
            if (wikiTasks.Any(t => t.Result.Count > 0)) sources.Add("Wikipedia");
            if (blogTask.Result.Count > 0) sources.Add("AI Blogs");

            var urls = facts
                .Where(f => f.Type == ResearchSourceType.News && !string.IsNullOrWhiteSpace(f.Url))
                .Select(f => new ResearchUrl(
                    Title: f.Text.Length > 80 ? f.Text[..77] + "..." : f.Text,
                    Url: f.Url,
                    Source: f.Label))
                .DistinctBy(u => u.Url)
                .Take(15)
                .ToList();

            var result = new ResearchResult(BuildContextString(normalizedTopic, facts), facts.Count, sources, urls);
            cache.Set(cacheKey, result, CacheTtl);
            return result;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[Research] Failed for {Topic}", topic);
            return ResearchResult.Empty;
        }
    }

    public async Task<UrlFetchResult?> FetchUrlContentAsync(string url, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");

            var html = await client.GetStringAsync(url, ct);

            var titleMatch = Regex.Match(html, @"<title[^>]*>([^<]+)</title>", RegexOptions.IgnoreCase);
            var title = titleMatch.Success ? WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim()) : url;

            var descMatch = Regex.Match(html,
                @"<meta[^>]+(?:name=[""']description[""']|property=[""']og:description[""'])[^>]+content=[""']([^""']{10,})[""']",
                RegexOptions.IgnoreCase);
            if (!descMatch.Success)
                descMatch = Regex.Match(html,
                    @"<meta[^>]+content=[""']([^""']{10,})[""'][^>]+(?:name|property)=[""'](?:description|og:description)[""']",
                    RegexOptions.IgnoreCase);
            var description = descMatch.Success ? WebUtility.HtmlDecode(descMatch.Groups[1].Value.Trim()) : string.Empty;

            var source = new Uri(url).Host.Replace("www.", "");

            html = Regex.Replace(html,
                @"<(?:script|style|nav|header|footer|aside)[^>]*>[\s\S]*?</(?:script|style|nav|header|footer|aside)>",
                " ", RegexOptions.IgnoreCase);

            var articleMatch = Regex.Match(html,
                @"<(?:article|main)[^>]*>([\s\S]+?)</(?:article|main)>", RegexOptions.IgnoreCase);
            var bodyHtml = articleMatch.Success ? articleMatch.Groups[1].Value : html;

            var text = HtmlTagRx.Replace(bodyHtml, " ");
            text = WikiFootnoteRx.Replace(text, "");
            text = WhitespaceRx.Replace(text, " ");
            text = WebUtility.HtmlDecode(text).Trim();

            var content = text.Length > 3000 ? text[..3000] + "..." : text;
            return new UrlFetchResult(title, description, content, source, url);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[UrlFetch] Failed to fetch {Url}", url);
            return null;
        }
    }

    public async Task<bool> FetchOgImageAsync(string articleUrl, string outputPath, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");

            var html = await client.GetStringAsync(articleUrl, ct);

            var match = Regex.Match(html,
                @"<meta[^>]+property=[""']og:image[""'][^>]+content=[""']([^""']+)[""']",
                RegexOptions.IgnoreCase);
            if (!match.Success)
                match = Regex.Match(html,
                    @"<meta[^>]+content=[""']([^""']+)[""'][^>]+property=[""']og:image[""']",
                    RegexOptions.IgnoreCase);
            if (!match.Success) return false;

            var imageUrl = WebUtility.HtmlDecode(match.Groups[1].Value.Trim());
            if (string.IsNullOrWhiteSpace(imageUrl)) return false;

            var bytes = await client.GetByteArrayAsync(imageUrl, ct);
            if (bytes.Length < 2048) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            await File.WriteAllBytesAsync(outputPath, bytes, ct);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[OgImage] Failed for {Url}", articleUrl);
            return false;
        }
    }

    public async Task<List<NewsItem>> FetchNewsItemsAsync(string topic, CancellationToken ct = default)
    {
        var googleTask = newsSourcesClient.FetchGoogleNewsItemsAsync(topic, ct);
        var hnTask = newsSourcesClient.FetchHackerNewsItemsAsync(topic, ct);
        var blogTask = newsSourcesClient.FetchAiBlogItemsAsync(topic, ct);
        await Task.WhenAll(googleTask, hnTask, blogTask);

        var merged = googleTask.Result.Concat(hnTask.Result).Concat(blogTask.Result).ToList();
        var deduped = newsProcessor.DeduplicateNewsItems(merged);
        var recent = newsProcessor.FilterToTodayAndYesterday(deduped);
        var items = newsProcessor.ScoreTrending(recent);

        await PersistFetchedNewsAsync(items, ct);
        return items;
    }

    List<NewsItem> IResearchAgent.DeduplicateNewsItems(List<NewsItem> items) => newsProcessor.DeduplicateNewsItems(items);
    List<NewsItem> IResearchAgent.FilterToTodayAndYesterday(List<NewsItem> items) => newsProcessor.FilterToTodayAndYesterday(items);
    List<NewsItem> IResearchAgent.ScoreTrending(List<NewsItem> items) => newsProcessor.ScoreTrending(items);

    private async Task PersistFetchedNewsAsync(List<NewsItem> items, CancellationToken ct)
    {
        try
        {
            var feedCategories = await db.RssFeeds
                .Where(f => f.IsActive)
                .Select(f => new { f.Name, f.Category })
                .ToDictionaryAsync(f => f.Name, f => f.Category, StringComparer.OrdinalIgnoreCase, ct);

            db.FetchedNews.RemoveRange(db.FetchedNews);
            var now = DateTime.UtcNow;

            foreach (var item in items)
            {
                feedCategories.TryGetValue(item.Source, out var category);
                db.FetchedNews.Add(new FetchedNewsItem
                {
                    Id = item.Id,
                    Title = item.Title,
                    Description = item.Description,
                    Source = item.Source,
                    SourceIcon = item.SourceIcon,
                    Date = item.Date,
                    Url = item.Url,
                    Points = item.Points,
                    Category = category ?? string.Empty,
                    FetchedAt = now,
                });
            }

            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[News] Failed to persist fetched news to DB");
        }
    }

    private static string GetSubTopic(string topic)
    {
        var stripped = TutorialSuffixRx.Replace(topic, "").Trim();
        if (stripped.Length > 3 && !stripped.Equals(topic, StringComparison.OrdinalIgnoreCase))
            return stripped;

        var words = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 2)
        {
            var shorter = string.Join(" ", words.Take(words.Length - 1));
            if (!shorter.Equals(topic, StringComparison.OrdinalIgnoreCase))
                return shorter;
        }

        return topic;
    }

    private static List<ResearchFactItem> MergeAndDeduplicate(IEnumerable<ResearchFactItem> sources)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<ResearchFactItem>();
        foreach (var fact in sources)
        {
            var key = fact.Text[..Math.Min(60, fact.Text.Length)];
            if (seen.Add(key)) merged.Add(fact);
        }

        return merged;
    }

    private static string BuildContextString(string topic, List<ResearchFactItem> facts)
    {
        const int maxChars = 3000;

        var timeline = facts
            .Where(f => f.Type == ResearchSourceType.News)
            .Take(8)
            .Select(f => string.IsNullOrWhiteSpace(f.Url) ? $"[{f.Label}] {f.Text}" : $"[{f.Label}] {f.Text} ({f.Url})")
            .ToList();

        var concepts = facts.Where(f => f.Type == ResearchSourceType.Definition).Take(3).Select(f => f.Text).ToList();
        var statistics = facts.Where(f => f.Type == ResearchSourceType.Statistic).Take(4).Select(f => f.Text).ToList();
        var examples = facts.Where(f => f.Label == "Related" && f.Type == ResearchSourceType.Fact).Take(4).Select(f => f.Text).ToList();
        var factItems = facts.Where(f => f.Type == ResearchSourceType.Fact && f.Label != "Related").Take(5).Select(f => f.Text).ToList();
        var importantSteps = facts.Where(f => ProceduralRx.IsMatch(f.Text)).Take(5).Select(f => f.Text).ToList();

        var structured = new
        {
            topic,
            concepts,
            facts = factItems,
            statistics,
            examples,
            timeline,
            important_steps = importantSteps,
        };

        var json = System.Text.Json.JsonSerializer.Serialize(structured);
        var result = "RESEARCH (structured JSON — weave naturally into narration, never list verbatim):\n" + json;
        return result.Length > maxChars ? result[..maxChars] + "\n[truncated]" : result;
    }
}

