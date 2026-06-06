using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Data;
using Microsoft.EntityFrameworkCore;

namespace AIAnimateContentCreation.Agents.Research;

/// <summary>
/// External source adapters for fact-centric research aggregation.
/// </summary>
public sealed class ResearchFactSourcesClient(
    IHttpClientFactory httpClientFactory,
    NewsDbContext db,
    ILogger<ResearchFactSourcesClient> logger) : IResearchFactSourcesClient
{
    private static readonly Regex HtmlTagRx = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WikiFootnoteRx = new(@"\[\d+\]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRx = new(@"\s{2,}", RegexOptions.Compiled);
    private static readonly Regex DigitRx = new(@"\d", RegexOptions.Compiled);
    private static readonly Regex SentenceSplitRx = new(@"(?<=[.!?])\s+", RegexOptions.Compiled);

    private static readonly (string Name, string Icon, string Url)[] AiBlogFeeds =
    [
        ("OpenAI Blog", "🤖", "https://openai.com/blog/rss.xml"),
        ("Google DeepMind", "🧠", "https://deepmind.google/blog/rss/"),
        ("Google AI Blog", "🔵", "https://blog.google/technology/ai/rss/"),
        ("Anthropic News", "🔬", "https://www.anthropic.com/rss.xml"),
        ("Hugging Face", "🤗", "https://huggingface.co/blog/feed.xml"),
        ("MIT AI News", "🎓", "https://news.mit.edu/topic/artificial-intelligence2/feed"),
    ];

    public async Task<List<ResearchFactItem>> FetchGoogleNewsFactsAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFactItem>();
        try
        {
            var url = $"https://news.google.com/rss/search?q={Uri.EscapeDataString(topic)}&hl=en-US&gl=US&ceid=US:en";
            var client = httpClientFactory.CreateClient("Research");
            var xml = await client.GetStringAsync(url, ct);
            var doc = XDocument.Parse(xml);

            foreach (var item in doc.Descendants("item").Take(6))
            {
                var title = item.Element("title")?.Value ?? "";
                var description = item.Element("description")?.Value ?? "";
                var pubDate = item.Element("pubDate")?.Value ?? "";
                var link = item.Element("link")?.Value ?? "";

                var text = Clean(!string.IsNullOrWhiteSpace(description) ? description : title);
                if (text.Length > 30)
                    facts.Add(new ResearchFactItem("Google News", $"[{FormatDate(pubDate)}] {text}", ResearchSourceType.News, link));
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] Google News RSS failed"); }
        return facts;
    }

    public async Task<List<ResearchFactItem>> FetchHackerNewsFactsAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFactItem>();
        try
        {
            var url = $"https://hn.algolia.com/api/v1/search?query={Uri.EscapeDataString(topic)}&tags=story&hitsPerPage=5&minPoints=10";
            var client = httpClientFactory.CreateClient("Research");
            var json = await client.GetStringAsync(url, ct);
            var doc = JsonNode.Parse(json);
            var hits = doc?["hits"]?.AsArray();
            if (hits == null) return facts;

            foreach (var hit in hits.Take(5))
            {
                var title = hit?["title"]?.GetValue<string>();
                var points = hit?["points"]?.GetValue<int>() ?? 0;
                var date = hit?["created_at"]?.GetValue<string>();
                var hnUrl = hit?["url"]?.GetValue<string>() ?? "";
                if (string.IsNullOrWhiteSpace(title) || title.Length <= 20) continue;
                var dateLabel = DateTime.TryParse(date, out var dt) ? dt.ToString("MMM d") : "Recent";
                facts.Add(new ResearchFactItem("HackerNews", $"[{dateLabel}, {points} pts] {Clean(title)}", ResearchSourceType.News, hnUrl));
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] HackerNews facts failed"); }
        return facts;
    }

    public async Task<List<ResearchFactItem>> FetchDuckDuckGoFactsAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFactItem>();
        try
        {
            var url = $"https://api.duckduckgo.com/?q={Uri.EscapeDataString(topic)}&format=json&no_html=1&skip_disambig=1";
            var client = httpClientFactory.CreateClient("Research");
            var json = await client.GetStringAsync(url, ct);
            var doc = JsonNode.Parse(json);
            if (doc == null) return facts;

            var abstractText = doc["AbstractText"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(abstractText))
                facts.Add(new ResearchFactItem("Overview", Clean(abstractText), Classify(abstractText)));

            var related = doc["RelatedTopics"]?.AsArray();
            if (related != null)
                foreach (var item in related.Take(5))
                {
                    var text = item?["Text"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(text) && text.Length > 30)
                        facts.Add(new ResearchFactItem("Related", Clean(text), Classify(text)));
                }

            var infobox = doc["Infobox"]?["content"]?.AsArray();
            if (infobox != null)
                foreach (var entry in infobox.Take(5))
                {
                    var label = entry?["label"]?.GetValue<string>();
                    var value = entry?["value"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(value))
                        facts.Add(new ResearchFactItem(label, Clean(value), Classify(value)));
                }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] DuckDuckGo facts failed"); }
        return facts;
    }

    public async Task<List<ResearchFactItem>> FetchWikipediaFactsAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFactItem>();
        if (string.IsNullOrWhiteSpace(topic)) return facts;
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            var url = $"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(topic.Trim())}";
            var response = await client.GetAsync(url, ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Redirect)
            {
                var found = await SearchWikipediaTitleAsync(client, topic, ct);
                if (found != null)
                {
                    url = $"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(found)}";
                    response = await client.GetAsync(url, ct);
                }
            }
            if (!response.IsSuccessStatusCode) return facts;

            var json = await response.Content.ReadAsStringAsync(ct);
            var doc = JsonNode.Parse(json);
            if (doc == null) return facts;

            var description = doc["description"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(description))
                facts.Add(new ResearchFactItem("Definition", Clean(description), ResearchSourceType.Definition));

            var extract = doc["extract"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(extract))
                foreach (var sentence in SplitSentences(extract).Take(8))
                    if (sentence.Length > 40)
                        facts.Add(new ResearchFactItem("Wikipedia", Clean(sentence), Classify(sentence)));
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] Wikipedia facts failed for {Topic}", topic); }
        return facts;
    }

    public async Task<List<ResearchFactItem>> FetchAiBlogFactsAsync(string topic, CancellationToken ct)
    {
        var dbFeeds = await db.RssFeeds
            .Where(f => f.IsActive)
            .Select(f => new { f.Name, f.Icon, f.Url })
            .ToListAsync(ct);

        var feeds = dbFeeds.Count > 0
            ? dbFeeds.Select(f => (f.Name, f.Icon, f.Url))
            : AiBlogFeeds.Select(f => (f.Name, f.Icon, f.Url));

        var tasks = feeds.Select(feed => FetchBlogRssFactsAsync(feed.Name, feed.Url, topic, ct));
        var results = await Task.WhenAll(tasks);
        return [.. results.SelectMany(r => r)];
    }

    private async Task<List<ResearchFactItem>> FetchBlogRssFactsAsync(string name, string feedUrl, string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFactItem>();
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            var xml = await client.GetStringAsync(feedUrl, ct);
            var doc = XDocument.Parse(xml);
            var ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;
            var entries = doc.Descendants("item").Concat(doc.Descendants(ns + "entry")).Take(15);
            foreach (var entry in entries)
            {
                var title = entry.Element("title")?.Value ?? entry.Element(ns + "title")?.Value ?? "";
                var summary = entry.Element("description")?.Value ?? entry.Element(ns + "summary")?.Value ?? entry.Element(ns + "content")?.Value ?? "";
                var pubDate = entry.Element("pubDate")?.Value ?? entry.Element(ns + "updated")?.Value ?? entry.Element(ns + "published")?.Value ?? "";
                var link = entry.Element("link")?.Value ?? entry.Element(ns + "link")?.Attribute("href")?.Value ?? "";

                var text = Clean(!string.IsNullOrWhiteSpace(summary) ? summary : title);
                if (text.Length < 30) continue;
                var topicWords = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var isRelevant = topicWords.Any(w =>
                    title.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                    text.Contains(w, StringComparison.OrdinalIgnoreCase));
                if (!isRelevant && !IsAiGenericTopic(topic)) continue;

                facts.Add(new ResearchFactItem(name, $"[{FormatDate(pubDate)}] {text}", ResearchSourceType.News, link));
                if (facts.Count >= 4) break;
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] Blog facts failed: {Feed}", name); }
        return facts;
    }

    private static bool IsAiGenericTopic(string topic)
    {
        ReadOnlySpan<string> aiTerms = ["ai", "artificial intelligence", "machine learning", "deep learning", "llm", "gpt"];
        var lower = topic.ToLowerInvariant();
        foreach (var term in aiTerms)
            if (lower.Contains(term)) return true;
        return false;
    }

    private static async Task<string?> SearchWikipediaTitleAsync(HttpClient client, string topic, CancellationToken ct)
    {
        try
        {
            var url = $"https://en.wikipedia.org/w/api.php?action=query&list=search&srsearch={Uri.EscapeDataString(topic)}&srlimit=1&format=json";
            var json = await client.GetStringAsync(url, ct);
            return JsonNode.Parse(json)?["query"]?["search"]?[0]?["title"]?.GetValue<string>();
        }
        catch { return null; }
    }

    private static string FormatDate(string rssDate)
    {
        if (DateTime.TryParse(rssDate, out var dt))
            return dt.ToString("MMM d");
        return "Recent";
    }

    private static ResearchSourceType Classify(string text)
        => DigitRx.IsMatch(text) ? ResearchSourceType.Statistic : ResearchSourceType.Fact;

    private static string Clean(string text)
    {
        text = HtmlTagRx.Replace(text, " ");
        text = WikiFootnoteRx.Replace(text, "");
        text = WhitespaceRx.Replace(text, " ");
        text = WebUtility.HtmlDecode(text).Trim();
        return text.Length > 300 ? text[..297] + "..." : text;
    }

    private static List<string> SplitSentences(string text)
        => [.. SentenceSplitRx.Split(text).Where(s => s.Length > 20).Select(s => s.Trim())];
}
