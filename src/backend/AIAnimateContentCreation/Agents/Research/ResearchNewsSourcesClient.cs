using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Net;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Data;
using AIAnimateContentCreation.Models;
using Microsoft.EntityFrameworkCore;

namespace AIAnimateContentCreation.Agents.Research;

/// <summary>
/// External news-source adapters for live news cards (Google, HackerNews, AI blogs).
/// </summary>
public sealed class ResearchNewsSourcesClient(
    IHttpClientFactory httpClientFactory,
    NewsDbContext db,
    ILogger<ResearchNewsSourcesClient> logger) : IResearchNewsSourcesClient
{
    private static readonly Regex HtmlTagRx = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WikiFootnoteRx = new(@"\[\d+\]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRx = new(@"\s{2,}", RegexOptions.Compiled);

    private static readonly (string Name, string Icon, string Url)[] AiBlogFeeds =
    [
        ("OpenAI Blog", "🤖", "https://openai.com/blog/rss.xml"),
        ("Google DeepMind", "🧠", "https://deepmind.google/blog/rss/"),
        ("Google AI Blog", "🔵", "https://blog.google/technology/ai/rss/"),
        ("Anthropic News", "🔬", "https://www.anthropic.com/rss.xml"),
        ("Hugging Face", "🤗", "https://huggingface.co/blog/feed.xml"),
        ("MIT AI News", "🎓", "https://news.mit.edu/topic/artificial-intelligence2/feed"),
        ("TechCrunch AI", "🚀", "https://techcrunch.com/category/artificial-intelligence/feed/"),
        ("The Verge AI", "▲", "https://www.theverge.com/rss/ai-artificial-intelligence/index.xml"),
        ("Ars Technica AI", "🔭", "https://arstechnica.com/ai/feed"),
    ];

    public async Task<List<NewsItem>> FetchGoogleNewsItemsAsync(string topic, CancellationToken ct)
    {
        var items = new List<NewsItem>();
        try
        {
            var url = $"https://news.google.com/rss/search?q={Uri.EscapeDataString(topic)}&hl=en-US&gl=US&ceid=US:en";
            var client = httpClientFactory.CreateClient("Research");
            var xml = await client.GetStringAsync(url, ct);
            var doc = XDocument.Parse(xml);

            foreach (var item in doc.Descendants("item").Take(10))
            {
                var title = Clean(item.Element("title")?.Value ?? "");
                var desc = Clean(item.Element("description")?.Value ?? "");
                var link = item.Element("link")?.Value ?? "";
                var pubDate = item.Element("pubDate")?.Value ?? "";
                var date = DateTime.TryParse(pubDate, out var dt) ? dt.ToString("MMM d, yyyy") : "Recent";

                if (string.IsNullOrWhiteSpace(title)) continue;
                items.Add(new NewsItem
                {
                    Id = UniqueId(link.Length > 0 ? link : title),
                    Title = title,
                    Description = desc,
                    Source = "Google News",
                    SourceIcon = "📰",
                    Date = date,
                    Url = link,
                });
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[News] Google News items fetch failed"); }
        return items;
    }

    public async Task<List<NewsItem>> FetchHackerNewsItemsAsync(string topic, CancellationToken ct)
    {
        var items = new List<NewsItem>();
        try
        {
            var url = $"https://hn.algolia.com/api/v1/search?query={Uri.EscapeDataString(topic)}&tags=story&hitsPerPage=10";
            var client = httpClientFactory.CreateClient("Research");
            var json = await client.GetStringAsync(url, ct);
            var doc = System.Text.Json.Nodes.JsonNode.Parse(json);
            var hits = doc?["hits"]?.AsArray();
            if (hits == null) return items;

            foreach (var h in hits.Take(10))
            {
                var title = h?["title"]?.GetValue<string>() ?? "";
                var link = h?["url"]?.GetValue<string>() ?? "";
                var points = h?["points"]?.GetValue<int>() ?? 0;
                var createdAt = h?["created_at"]?.GetValue<string>() ?? "";
                var date = DateTime.TryParse(createdAt, out var dt) ? dt.ToString("MMM d, yyyy") : "Recent";

                if (string.IsNullOrWhiteSpace(title)) continue;
                items.Add(new NewsItem
                {
                    Id = UniqueId((!string.IsNullOrWhiteSpace(link) ? link : title) + points),
                    Title = Clean(title),
                    Description = Clean(title),
                    Source = "HackerNews",
                    SourceIcon = "🟧",
                    Date = date,
                    Url = link,
                    Points = points,
                });
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[News] HackerNews items fetch failed"); }
        return items;
    }

    public async Task<List<NewsItem>> FetchAiBlogItemsAsync(string topic, CancellationToken ct)
    {
        var dbFeeds = await db.RssFeeds
            .Where(f => f.IsActive)
            .Select(f => new { f.Name, f.Icon, f.Url })
            .ToListAsync(ct);

        var feeds = dbFeeds.Count > 0
            ? dbFeeds.Select(f => (f.Name, f.Icon, f.Url))
            : AiBlogFeeds.Select(f => (f.Name, f.Icon, f.Url));

        var tasks = feeds.Select(feed => FetchBlogRssItemsAsync(feed.Name, feed.Icon, feed.Url, topic, ct));
        var results = await Task.WhenAll(tasks);
        return [.. results.SelectMany(r => r)];
    }

    private async Task<List<NewsItem>> FetchBlogRssItemsAsync(string name, string icon, string feedUrl, string topic, CancellationToken ct)
    {
        var items = new List<NewsItem>();
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            var xml = await client.GetStringAsync(feedUrl, ct);
            var doc = XDocument.Parse(xml);
            var ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            var entries = doc.Descendants("item").Concat(doc.Descendants(ns + "entry")).Take(20);
            foreach (var entry in entries)
            {
                var title = Clean(entry.Element("title")?.Value ?? entry.Element(ns + "title")?.Value ?? "");
                var summary = Clean(entry.Element("description")?.Value ?? entry.Element(ns + "summary")?.Value ?? entry.Element(ns + "content")?.Value ?? "");
                var link = entry.Element("link")?.Value ?? entry.Element(ns + "link")?.Attribute("href")?.Value ?? "";
                var pubDate = entry.Element("pubDate")?.Value ?? entry.Element(ns + "updated")?.Value ?? entry.Element(ns + "published")?.Value ?? "";
                var id = entry.Element("guid")?.Value ?? entry.Element(ns + "id")?.Value ?? Guid.NewGuid().ToString("N")[..8];
                if (string.IsNullOrWhiteSpace(title) || title.Length < 10) continue;

                var topicWords = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var isRelevant = topicWords.Any(w =>
                    title.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                    summary.Contains(w, StringComparison.OrdinalIgnoreCase));
                if (!isRelevant && !IsAiGenericTopic(topic)) continue;

                var date = DateTime.TryParse(pubDate, out var dt) ? dt.ToString("MMM d, yyyy") : "Recent";
                items.Add(new NewsItem
                {
                    Id = UniqueId(link.Length > 0 ? link : id),
                    Title = title,
                    Description = string.IsNullOrWhiteSpace(summary) ? title : summary,
                    Source = name,
                    SourceIcon = icon,
                    Date = date,
                    Url = link,
                    Points = 600
                });
                if (items.Count >= 5) break;
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[News] Blog RSS items failed: {Feed}", name); }
        return items;
    }

    private static bool IsAiGenericTopic(string topic)
    {
        ReadOnlySpan<string> aiTerms = ["ai", "artificial intelligence", "machine learning", "deep learning", "llm", "gpt"];
        var lower = topic.ToLowerInvariant();
        foreach (var term in aiTerms)
            if (lower.Contains(term)) return true;
        return false;
    }

    private static string Clean(string text)
    {
        text = HtmlTagRx.Replace(text, " ");
        text = WikiFootnoteRx.Replace(text, "");
        text = WhitespaceRx.Replace(text, " ");
        text = WebUtility.HtmlDecode(text).Trim();
        return text.Length > 300 ? text[..297] + "..." : text;
    }

    private static string UniqueId(string source) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..16];
}
