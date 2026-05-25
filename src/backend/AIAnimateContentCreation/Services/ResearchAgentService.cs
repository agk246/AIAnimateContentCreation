using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AIAnimateContentCreation.Data;
using AIAnimateContentCreation.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Multi-source research agent — 100% free, zero API keys.
///
/// Sources:
///   1. Google News RSS      — real-time news headlines (no key, completely free)
///   2. HackerNews Algolia   — tech/AI trending discussions (no key, completely free)
///   3. DuckDuckGo Instant   — structured facts, infobox, related topics
///   4. Wikipedia REST API   — encyclopedic definition + key sentences
///
/// All run in parallel. Results are deduplicated, classified, and assembled
/// into a structured research context that OpenAI uses to ground the narration.
/// </summary>
public class ResearchAgentService(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    ILogger<ResearchAgentService> logger,
    NewsDbContext db)
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30); // news ages fast

    // ── RSS news feeds — all free, no API key required ───────────────────────
    private static readonly (string Name, string Icon, string Url)[] AiBlogFeeds =
    [
        // AI Research Labs
        ("OpenAI Blog",        "🤖", "https://openai.com/blog/rss.xml"),
        ("Google DeepMind",    "🧠", "https://deepmind.google/blog/rss/"),
        ("Google AI Blog",     "🔵", "https://blog.google/technology/ai/rss/"),
        ("Anthropic News",     "🔬", "https://www.anthropic.com/rss.xml"),
        ("Hugging Face",       "🤗", "https://huggingface.co/blog/feed.xml"),
        ("MIT AI News",        "🎓", "https://news.mit.edu/topic/artificial-intelligence2/feed"),
        ("Meta AI Blog",       "🦙", "https://ai.meta.com/blog/rss/"),
        ("NVIDIA AI Blog",     "🟢", "https://blogs.nvidia.com/blog/category/generative-ai/feed/"),
        ("BAIR Blog",          "🐻", "https://bair.berkeley.edu/blog/feed.xml"),
        ("Stanford HAI",       "🎓", "https://hai.stanford.edu/news/rss.xml"),
        ("Allen AI (AI2)",     "🔭", "https://blog.allenai.org/feed"),

        // AI News & Analysis
        ("Unite.AI",           "🌐", "https://unite.ai/feed"),
        ("AI Trends",          "📊", "https://aitrends.com/feed"),
        ("DailyAI",            "📡", "https://dailyai.com/feed"),
        ("Wired AI",           "⚡", "https://www.wired.com/feed/tag/artificial-intelligence/rss"),
        ("VentureBeat AI",     "💡", "https://venturebeat.com/category/ai/feed/"),
        ("MIT Tech Review AI", "🔬", "https://www.technologyreview.com/topic/artificial-intelligence/feed/"),
        ("IEEE Spectrum AI",   "📡", "https://spectrum.ieee.org/topic/artificial-intelligence/feed/"),
        ("The Gradient",       "📈", "https://thegradient.pub/rss/"),
        ("Synced Review",      "🔄", "https://syncedreview.com/feed/"),
        ("The Register AI",    "📋", "https://www.theregister.com/software/ai_ml/headlines.atom"),
        ("Import AI",          "📩", "https://jack-clark.net/feed/"),

        // AI Tools & Platforms
        ("LangChain Blog",     "🦜", "https://blog.langchain.dev/rss/"),
        ("LlamaIndex Blog",    "🦙", "https://blog.llamaindex.ai/rss/"),
        ("Weights & Biases",   "⚖️", "https://wandb.ai/blog/rss.xml"),
        ("Simon Willison",     "🔧", "https://simonwillison.net/atom/everything/"),

        // Tech (AI-adjacent only)
        ("TechCrunch AI",      "🚀", "https://techcrunch.com/category/artificial-intelligence/feed/"),
        ("The Verge AI",       "▲",  "https://www.theverge.com/rss/ai-artificial-intelligence/index.xml"),
        ("Ars Technica AI",    "🔭", "https://arstechnica.com/ai/feed"),

        // Company & Platform Blogs
        ("Microsoft AI Blog",  "💡", "https://blogs.microsoft.com/ai/feed/"),
        ("Azure Blog",         "☁️", "https://azure.microsoft.com/en-us/blog/feed/"),
        ("AWS Blog",           "🌩️", "https://aws.amazon.com/blogs/aws/feed/"),
        ("GitHub Blog",        "🐙", "https://github.blog/feed/"),
        ("NVIDIA Developer",   "🟢", "https://developer.nvidia.com/blog/feed/"),
    ];

    // ── Pre-compiled regex ────────────────────────────────────────────────────
    private static readonly Regex WordSplitRx = new(@"\W+", RegexOptions.Compiled);

    private static readonly Regex TutorialSuffixRx = new(
        @"\b(tutorial|guide|explained?|for beginners?|basics?|introduction|how to|course)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HtmlTagRx       = new("<[^>]+>",        RegexOptions.Compiled);
    private static readonly Regex WikiFootnoteRx  = new(@"\[\d+\]",       RegexOptions.Compiled);
    private static readonly Regex WhitespaceRx    = new(@"\s{2,}",        RegexOptions.Compiled);
    private static readonly Regex DigitRx         = new(@"\d",            RegexOptions.Compiled);
    private static readonly Regex SentenceSplitRx = new(@"(?<=[.!?])\s+", RegexOptions.Compiled);
    private static readonly Regex ProceduralRx    = new(
        @"\b(first[,:]?|then[,:]?|next[,:]?|finally[,:]?|step \d|phase \d|\d\.\s)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ── Public API ────────────────────────────────────────────────────────────

    public async Task<ResearchResult> ResearchAsync(string topic, CancellationToken ct = default)
    {
        var cacheKey = $"research:{topic.ToLowerInvariant().Trim()}";
        if (cache.TryGetValue(cacheKey, out ResearchResult? cached) && cached != null)
        {
            logger.LogInformation("[Research] Cache hit — {Count} facts for {Topic}", cached.FactCount, topic);
            return cached;
        }

        try
        {
            logger.LogInformation("[Research] Starting 5-source pipeline for {Topic}", topic);

            var subTopic  = GetSubTopic(topic);
            var wikiTasks = subTopic.Equals(topic, StringComparison.OrdinalIgnoreCase)
                ? [FetchWikipediaAsync(topic, ct)]
                : (Task<List<ResearchFact>>[])[FetchWikipediaAsync(topic, ct), FetchWikipediaAsync(subTopic, ct)];

            // All sources run in parallel
            var ddgTask   = FetchDuckDuckGoAsync(topic, ct);
            var newsTask  = FetchGoogleNewsRssAsync(topic, ct);
            var hnTask    = FetchHackerNewsAsync(topic, ct);
            var blogTask  = FetchAiBlogsAsync(topic, ct);

            await Task.WhenAll([ddgTask, newsTask, hnTask, blogTask, .. wikiTasks]);

            var allFacts = ddgTask.Result
                .Concat(newsTask.Result)
                .Concat(hnTask.Result)
                .Concat(blogTask.Result)
                .Concat(wikiTasks.SelectMany(t => t.Result))
                .ToList();

            var facts = MergeAndDeduplicate(allFacts);

            if (facts.Count == 0)
            {
                logger.LogWarning("[Research] No facts found for {Topic}", topic);
                return ResearchResult.Empty;
            }

            var sources = new List<string>();
            if (newsTask.Result.Count > 0)               sources.Add("Google News");
            if (hnTask.Result.Count > 0)                 sources.Add("HackerNews");
            if (ddgTask.Result.Count > 0)                sources.Add("DuckDuckGo");
            if (wikiTasks.Any(t => t.Result.Count > 0)) sources.Add("Wikipedia");
            if (blogTask.Result.Count > 0)               sources.Add("AI Blogs");

            // Collect article URLs from all news-type facts that have a URL
            var urls = facts
                .Where(f => f.Type == SourceType.News && !string.IsNullOrWhiteSpace(f.Url))
                .Select(f => new ResearchUrl(
                    Title:  f.Text.Length > 80 ? f.Text[..77] + "..." : f.Text,
                    Url:    f.Url,
                    Source: f.Label))
                .DistinctBy(u => u.Url)
                .Take(15)
                .ToList();

            var context = BuildContextString(topic, facts);
            logger.LogInformation("[Research] {Count} facts, {UrlCount} URLs from: {Sources}",
                facts.Count, urls.Count, string.Join(", ", sources));

            var result = new ResearchResult(context, facts.Count, sources, urls);
            cache.Set(cacheKey, result, CacheTtl);
            return result;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[Research] Failed for {Topic} — continuing without context", topic);
            return ResearchResult.Empty;
        }
    }

    // ── Public: fetch and scrape a single URL → research context ─────────────

    public async Task<UrlFetchResult?> FetchUrlContentAsync(string url, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");

            var html = await client.GetStringAsync(url, ct);

            // Title
            var titleMatch = Regex.Match(html, @"<title[^>]*>([^<]+)</title>", RegexOptions.IgnoreCase);
            var title = titleMatch.Success
                ? WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim())
                : url;

            // Meta / OG description
            var descMatch = Regex.Match(html,
                @"<meta[^>]+(?:name=[""']description[""']|property=[""']og:description[""'])[^>]+content=[""']([^""']{10,})[""']",
                RegexOptions.IgnoreCase);
            if (!descMatch.Success)
                descMatch = Regex.Match(html,
                    @"<meta[^>]+content=[""']([^""']{10,})[""'][^>]+(?:name|property)=[""'](?:description|og:description)[""']",
                    RegexOptions.IgnoreCase);
            var description = descMatch.Success
                ? WebUtility.HtmlDecode(descMatch.Groups[1].Value.Trim()) : "";

            var source = new Uri(url).Host.Replace("www.", "");

            // Strip scripts / styles / nav / footer before extracting text
            html = Regex.Replace(html,
                @"<(?:script|style|nav|header|footer|aside)[^>]*>[\s\S]*?</(?:script|style|nav|header|footer|aside)>",
                " ", RegexOptions.IgnoreCase);

            // Prefer <article> / <main> body; fall back to whole page
            var articleMatch = Regex.Match(html,
                @"<(?:article|main)[^>]*>([\s\S]+?)</(?:article|main)>", RegexOptions.IgnoreCase);
            var bodyHtml = articleMatch.Success ? articleMatch.Groups[1].Value : html;

            var text = HtmlTagRx     .Replace(bodyHtml, " ");
            text     = WikiFootnoteRx.Replace(text,     "");
            text     = WhitespaceRx  .Replace(text,     " ");
            text     = WebUtility.HtmlDecode(text).Trim();

            var content = text.Length > 3000 ? text[..3000] + "..." : text;

            logger.LogInformation("[UrlFetch] {Source}: {Title}", source, title[..Math.Min(60, title.Length)]);
            return new UrlFetchResult(title, description, content, source, url);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[UrlFetch] Failed to fetch {Url}", url);
            return null;
        }
    }

    /// <summary>
    /// Fetches the og:image from a news article URL and saves it to outputPath.
    /// Returns true on success, false if no og:image found or download failed.
    /// </summary>
    public async Task<bool> FetchOgImageAsync(string articleUrl, string outputPath, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");

            var html = await client.GetStringAsync(articleUrl, ct);

            // Try both attribute orderings that sites use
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

            logger.LogInformation("[OgImage] {Url} → {Path}", articleUrl, Path.GetFileName(outputPath));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[OgImage] Failed to fetch OG image from {Url}", articleUrl);
            return false;
        }
    }

    // ── Public: fetch structured news items ──────────────────────────────────

    public async Task<List<NewsItem>> FetchNewsItemsAsync(string topic, CancellationToken ct = default)
    {
        var googleTask = FetchGoogleNewsItemsAsync(topic, ct);
        var hnTask     = FetchHackerNewsItemsAsync(topic, ct);
        var blogTask   = FetchAiBlogItemsAsync(topic, ct);
        await Task.WhenAll(googleTask, hnTask, blogTask);

        var merged = googleTask.Result
            .Concat(hnTask.Result)
            .Concat(blogTask.Result)
            .ToList();

        var deduped = DeduplicateNewsItems(merged);
        var recent = FilterToTodayAndYesterday(deduped);
        var items = ScoreTrending(recent);

        // Persist to FetchedNews cache — clear old batch and insert fresh
        await PersistFetchedNewsAsync(items, ct);

        return items;
    }

    // ── Trending scorer ───────────────────────────────────────────────────────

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
    /// Scores each article for trendiness using three signals:
    ///   1. Cross-source frequency — keywords appearing in many articles = trending topic.
    ///   2. HackerNews upvotes — real community engagement signal.
    ///   3. Recency — fresher articles score higher.
    /// Sets TrendingScore on every item and marks the top 20% as IsTrending = true.
    /// Returns articles sorted by TrendingScore descending.
    /// </summary>
    public static List<NewsItem> ScoreTrending(List<NewsItem> items)
    {
        if (items.Count == 0) return items;

        // Extract meaningful keywords from each title
        var titleWords = items.Select(item =>
        {
            var words = WordSplitRx.Split(item.Title.ToLowerInvariant())
                .Where(w => w.Length >= 4 && !TrendingStopWords.Contains(w))
                .ToHashSet();
            return (item, words);
        }).ToList();

        // Count how many distinct articles each keyword appears in
        var keywordFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, words) in titleWords)
            foreach (var w in words)
                keywordFreq[w] = keywordFreq.GetValueOrDefault(w) + 1;

        foreach (var (item, words) in titleWords)
        {
            // Cross-source: each extra article mentioning the same keyword adds 200 pts
            var crossScore = words
                .Where(w => keywordFreq.GetValueOrDefault(w) >= 2)
                .Sum(w => (keywordFreq[w] - 1) * 200);

            // HackerNews upvotes are real engagement
            var hnScore = item.Source == "HackerNews" ? item.Points : 0;

            item.TrendingScore = crossScore + hnScore + RecencyBonus(item.Date);
        }

        // Mark top 20% (min score 400) as trending
        var scores = items.Select(i => i.TrendingScore).OrderDescending().ToList();
        var topCutoff = scores[Math.Max(0, (int)(scores.Count * 0.2) - 1)];
        var threshold = Math.Max(400, topCutoff);
        foreach (var item in items)
            item.IsTrending = item.TrendingScore >= threshold;

        return [.. items.OrderByDescending(i => i.TrendingScore)];
    }

    private static int RecencyBonus(string dateStr)
    {
        if (!DateTime.TryParse(dateStr, out var dt)) return 0;
        return (DateTime.UtcNow - dt.ToUniversalTime()).TotalHours switch
        {
            < 6   => 500,
            < 24  => 300,
            < 48  => 150,
            < 72  => 50,
            _     => 0,
        };
    }

    /// <summary>
    /// Removes near-duplicates across feeds by canonical URL and normalized title.
    /// Keeps the strongest representative item (higher points first).
    /// </summary>
    public static List<NewsItem> DeduplicateNewsItems(List<NewsItem> items)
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
            // Remove trailing source suffixes like " - Reuters" / "| TechCrunch"
            t = Regex.Replace(t, @"\s+[-|:]\s+[a-z0-9 .&]+$", "", RegexOptions.IgnoreCase).Trim();
            return t;
        }

        // 1) URL-level dedup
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

        // 2) Title-level dedup for cross-source reposts with different URLs
        var byTitle = byUrl
            .GroupBy(i => NormalizeTitle(i.Title), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.Points)
                          .ThenByDescending(x => x.Description.Length)
                          .First())
            .ToList();

        return byTitle;
    }

    /// <summary>
    /// Keeps only items published on today's or yesterday's UTC date.
    /// </summary>
    public static List<NewsItem> FilterToTodayAndYesterday(List<NewsItem> items)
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

    private async Task PersistFetchedNewsAsync(List<NewsItem> items, CancellationToken ct)
    {
        try
        {
            // Load feed categories for tag enrichment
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
                    Id          = item.Id,
                    Title       = item.Title,
                    Description = item.Description,
                    Source      = item.Source,
                    SourceIcon  = item.SourceIcon,
                    Date        = item.Date,
                    Url         = item.Url,
                    Points      = item.Points,
                    Category    = category ?? string.Empty,
                    FetchedAt   = now,
                });
            }

            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[News] Failed to persist fetched news to DB");
        }
    }

    private async Task<List<NewsItem>> FetchGoogleNewsItemsAsync(string topic, CancellationToken ct)
    {
        var items = new List<NewsItem>();
        try
        {
            var url    = $"https://news.google.com/rss/search?q={Uri.EscapeDataString(topic)}&hl=en-US&gl=US&ceid=US:en";
            var client = httpClientFactory.CreateClient("Research");
            var xml    = await client.GetStringAsync(url, ct);
            var doc    = XDocument.Parse(xml);

            foreach (var item in doc.Descendants("item").Take(10))
            {
                var title   = Clean(item.Element("title")?.Value ?? "");
                var desc    = Clean(item.Element("description")?.Value ?? "");
                var link    = item.Element("link")?.Value ?? "";
                var pubDate = item.Element("pubDate")?.Value ?? "";
                var date    = DateTime.TryParse(pubDate, out var dt) ? dt.ToString("MMM d, yyyy") : "Recent";

                if (!string.IsNullOrWhiteSpace(title))
                    items.Add(new NewsItem
                    {
                        Id          = UniqueId(link.Length > 0 ? link : title),
                        Title       = title,
                        Description = desc,
                        Source      = "Google News",
                        SourceIcon  = "📰",
                        Date        = date,
                        Url         = link,
                    });
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[News] Google News items fetch failed"); }
        return items;
    }

    private async Task<List<NewsItem>> FetchHackerNewsItemsAsync(string topic, CancellationToken ct)
    {
        var items = new List<NewsItem>();
        try
        {
            var url    = $"https://hn.algolia.com/api/v1/search?query={Uri.EscapeDataString(topic)}&tags=story&hitsPerPage=10&minPoints=5";
            var client = httpClientFactory.CreateClient("Research");
            var json   = await client.GetStringAsync(url, ct);
            var doc    = JsonNode.Parse(json);
            var hits   = doc?["hits"]?.AsArray();
            if (hits == null) return items;

            foreach (var hit in hits.Take(10))
            {
                var title  = Clean(hit?["title"]?.GetValue<string>() ?? "");
                var points = hit?["points"]?.GetValue<int>() ?? 0;
                var date   = hit?["created_at"]?.GetValue<string>() ?? "";
                var url2   = hit?["url"]?.GetValue<string>() ?? "";
                var id     = hit?["objectID"]?.GetValue<string>() ?? "";
                var dateLabel = DateTime.TryParse(date, out var dt) ? dt.ToString("MMM d, yyyy") : "Recent";

                if (!string.IsNullOrWhiteSpace(title) && title.Length > 15)
                    items.Add(new NewsItem
                    {
                        Id          = UniqueId(url2.Length > 0 ? url2 : id),
                        Title       = title,
                        Description = $"{points} upvotes on HackerNews",
                        Source      = "HackerNews",
                        SourceIcon  = "🦊",
                        Date        = dateLabel,
                        Url         = url2,
                        Points      = points,
                    });
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[News] HackerNews items fetch failed"); }
        return items;
    }

    // ── AI Blog feeds (research facts) ───────────────────────────────────────

    /// <summary>
    /// Fetches all 4 AI blog RSS feeds in parallel, filters entries that mention
    /// the topic, and returns them as <see cref="ResearchFact"/> news items.
    /// </summary>
    private async Task<List<ResearchFact>> FetchAiBlogsAsync(string topic, CancellationToken ct)
    {
        var tasks = AiBlogFeeds.Select(feed => FetchBlogRssFactsAsync(feed.Name, feed.Url, topic, ct));
        var results = await Task.WhenAll(tasks);
        return [.. results.SelectMany(r => r)];
    }

    private async Task<List<ResearchFact>> FetchBlogRssFactsAsync(
        string name, string feedUrl, string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFact>();
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            var xml    = await client.GetStringAsync(feedUrl, ct);
            var doc    = XDocument.Parse(xml);

            // Support both RSS <item> and Atom <entry>
            var rootNs = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;
            var atomEntries = rootNs == XNamespace.None
                ? doc.Descendants("entry")
                : doc.Descendants(rootNs + "entry");

            var entries = doc.Descendants("item")
                .Concat(atomEntries)
                .Take(20);

            foreach (var entry in entries)
            {
                var ns2     = entry.Document?.Root?.GetDefaultNamespace() ?? XNamespace.None;
                var title   = entry.Element("title")?.Value
                           ?? entry.Element(ns2 + "title")?.Value ?? "";
                var summary = entry.Element("description")?.Value
                           ?? entry.Element(ns2 + "summary")?.Value
                           ?? entry.Element(ns2 + "content")?.Value ?? "";
                var pubDate = entry.Element("pubDate")?.Value
                           ?? entry.Element(ns2 + "updated")?.Value
                           ?? entry.Element(ns2 + "published")?.Value ?? "";
                var link    = entry.Element("link")?.Value
                           ?? entry.Element(ns2 + "link")?.Attribute("href")?.Value ?? "";

                var text = Clean(!string.IsNullOrWhiteSpace(summary) ? summary : title);
                if (text.Length < 30) continue;

                // Only include entries relevant to the topic (broad match — all entries if topic is generic AI)
                var topicWords = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var isRelevant = topicWords.Any(w =>
                    title.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                    text.Contains(w, StringComparison.OrdinalIgnoreCase));

                if (!isRelevant && !IsAiGenericTopic(topic)) continue;

                facts.Add(new ResearchFact(name, $"[{FormatDate(pubDate)}] {text}", SourceType.News, link));
                if (facts.Count >= 4) break; // cap per feed
            }

            logger.LogDebug("[Research] {Feed}: {Count} items", name, facts.Count);
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] Blog RSS failed: {Feed}", name); }
        return facts;
    }

    /// <summary>
    /// Returns true when the topic is broadly about AI/ML — in that case we
    /// include all blog entries rather than filtering by keyword match.
    /// </summary>
    private static bool IsAiGenericTopic(string topic)
    {
        ReadOnlySpan<string> aiTerms = ["ai", "artificial intelligence", "machine learning",
            "deep learning", "llm", "gpt", "gemini", "claude", "openai", "deepmind",
            "anthropic", "microsoft ai", "neural"];
        var lower = topic.ToLowerInvariant();
        foreach (var term in aiTerms)
            if (lower.Contains(term)) return true;
        return false;
    }

    // ── AI Blog feeds (NewsItem list for the UI picker) ───────────────────────

    private async Task<List<NewsItem>> FetchAiBlogItemsAsync(string topic, CancellationToken ct)
    {
        // Use DB feeds when available, fall back to hardcoded defaults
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

    private async Task<List<NewsItem>> FetchBlogRssItemsAsync(
        string name, string icon, string feedUrl, string topic, CancellationToken ct)
    {
        var items = new List<NewsItem>();
        try
        {
            var client = httpClientFactory.CreateClient("Research");
            var xml    = await client.GetStringAsync(feedUrl, ct);
            var doc    = XDocument.Parse(xml);
            var ns     = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            var entries = doc.Descendants("item")
                .Concat(doc.Descendants(ns + "entry"))
                .Take(20);

            foreach (var entry in entries)
            {
                var title   = Clean(entry.Element("title")?.Value
                           ?? entry.Element(ns + "title")?.Value ?? "");
                var summary = Clean(entry.Element("description")?.Value
                           ?? entry.Element(ns + "summary")?.Value
                           ?? entry.Element(ns + "content")?.Value ?? "");
                var link    = entry.Element("link")?.Value
                           ?? entry.Element(ns + "link")?.Attribute("href")?.Value ?? "";
                var pubDate = entry.Element("pubDate")?.Value
                           ?? entry.Element(ns + "updated")?.Value
                           ?? entry.Element(ns + "published")?.Value ?? "";
                var id      = entry.Element("guid")?.Value
                           ?? entry.Element(ns + "id")?.Value
                           ?? Guid.NewGuid().ToString("N")[..8];

                if (string.IsNullOrWhiteSpace(title) || title.Length < 10) continue;

                var topicWords = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var isRelevant = topicWords.Any(w =>
                    title.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                    summary.Contains(w, StringComparison.OrdinalIgnoreCase));

                if (!isRelevant && !IsAiGenericTopic(topic)) continue;

                var date = DateTime.TryParse(pubDate, out var dt) ? dt.ToString("MMM d, yyyy") : "Recent";
                items.Add(new NewsItem
                {
                    Id          = UniqueId(link.Length > 0 ? link : id),
                    Title       = title,
                    Description = string.IsNullOrWhiteSpace(summary) ? title : summary,
                    Source      = name,
                    SourceIcon  = icon,
                    Date        = date,
                    Url         = link,
                    Points      = 600, // rank AI blog posts above generic news
                });
                if (items.Count >= 5) break;
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[News] Blog RSS items failed: {Feed}", name); }
        return items;
    }

    // ── Source 1: Google News RSS (real-time, free, no key) ───────────────────

    private async Task<List<ResearchFact>> FetchGoogleNewsRssAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFact>();
        try
        {
            var query  = Uri.EscapeDataString(topic);
            var url    = $"https://news.google.com/rss/search?q={query}&hl=en-US&gl=US&ceid=US:en";
            var client = httpClientFactory.CreateClient("Research");

            var xml = await client.GetStringAsync(url, ct);
            var doc = XDocument.Parse(xml);
            var ns  = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            var items = doc.Descendants("item").Take(6);
            foreach (var item in items)
            {
                var title       = item.Element("title")?.Value ?? "";
                var description = item.Element("description")?.Value ?? "";
                var pubDate     = item.Element("pubDate")?.Value ?? "";
                var link        = item.Element("link")?.Value ?? "";

                var text = Clean(!string.IsNullOrWhiteSpace(description) ? description : title);
                if (text.Length > 30)
                    facts.Add(new ResearchFact("Google News", $"[{FormatDate(pubDate)}] {text}", SourceType.News, link));
            }

            logger.LogDebug("[Research] Google News: {Count} headlines", facts.Count);
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] Google News RSS failed"); }
        return facts;
    }

    private static string FormatDate(string rssDate)
    {
        if (DateTime.TryParse(rssDate, out var dt))
            return dt.ToString("MMM d");
        return "Recent";
    }

    // ── Source 2: HackerNews Algolia API (real-time, free, no key) ───────────

    private async Task<List<ResearchFact>> FetchHackerNewsAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFact>();
        try
        {
            var query  = Uri.EscapeDataString(topic);
            var url    = $"https://hn.algolia.com/api/v1/search?query={query}&tags=story&hitsPerPage=5&minPoints=10";
            var client = httpClientFactory.CreateClient("Research");

            var json = await client.GetStringAsync(url, ct);
            var doc  = JsonNode.Parse(json);
            var hits = doc?["hits"]?.AsArray();
            if (hits == null) return facts;

            foreach (var hit in hits.Take(5))
            {
                var title  = hit?["title"]?.GetValue<string>();
                var points = hit?["points"]?.GetValue<int>() ?? 0;
                var date   = hit?["created_at"]?.GetValue<string>();
                var hnUrl  = hit?["url"]?.GetValue<string>() ?? "";

                if (!string.IsNullOrWhiteSpace(title) && title.Length > 20)
                {
                    var dateLabel = DateTime.TryParse(date, out var dt) ? dt.ToString("MMM d") : "Recent";
                    facts.Add(new ResearchFact("HackerNews",
                        $"[{dateLabel}, {points} pts] {Clean(title)}", SourceType.News, hnUrl));
                }
            }

            logger.LogDebug("[Research] HackerNews: {Count} stories", facts.Count);
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] HackerNews failed"); }
        return facts;
    }

    // ── Source 3: DuckDuckGo Instant Answer API (free, no key) ───────────────

    private async Task<List<ResearchFact>> FetchDuckDuckGoAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFact>();
        try
        {
            var url    = $"https://api.duckduckgo.com/?q={Uri.EscapeDataString(topic)}&format=json&no_html=1&skip_disambig=1";
            var client = httpClientFactory.CreateClient("Research");
            var json   = await client.GetStringAsync(url, ct);
            var doc    = JsonNode.Parse(json);
            if (doc == null) return facts;

            var abstractText = doc["AbstractText"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(abstractText))
                facts.Add(new ResearchFact("Overview", Clean(abstractText), Classify(abstractText)));

            var related = doc["RelatedTopics"]?.AsArray();
            if (related != null)
                foreach (var item in related.Take(5))
                {
                    var text = item?["Text"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(text) && text.Length > 30)
                        facts.Add(new ResearchFact("Related", Clean(text), Classify(text)));
                }

            var infobox = doc["Infobox"]?["content"]?.AsArray();
            if (infobox != null)
                foreach (var entry in infobox.Take(5))
                {
                    var label = entry?["label"]?.GetValue<string>();
                    var value = entry?["value"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(value))
                        facts.Add(new ResearchFact(label, Clean(value), Classify(value)));
                }
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] DuckDuckGo failed"); }
        return facts;
    }

    // ── Source 4: Wikipedia REST API (free, no key) ───────────────────────────

    private async Task<List<ResearchFact>> FetchWikipediaAsync(string topic, CancellationToken ct)
    {
        var facts = new List<ResearchFact>();
        if (string.IsNullOrWhiteSpace(topic)) return facts;

        try
        {
            var client   = httpClientFactory.CreateClient("Research");
            var url      = $"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(topic.Trim())}";
            var response = await client.GetAsync(url, ct);

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Redirect)
            {
                var found = await SearchWikipediaTitleAsync(client, topic, ct);
                if (found != null)
                {
                    url      = $"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(found)}";
                    response = await client.GetAsync(url, ct);
                }
            }

            if (!response.IsSuccessStatusCode) return facts;

            var json = await response.Content.ReadAsStringAsync(ct);
            var doc  = JsonNode.Parse(json);
            if (doc == null) return facts;

            var description = doc["description"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(description))
                facts.Add(new ResearchFact("Definition", Clean(description), SourceType.Definition));

            var extract = doc["extract"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(extract))
                foreach (var sentence in SplitSentences(extract).Take(8))
                    if (sentence.Length > 40)
                        facts.Add(new ResearchFact("Wikipedia", Clean(sentence), Classify(sentence)));
        }
        catch (Exception ex) { logger.LogDebug(ex, "[Research] Wikipedia failed for {Topic}", topic); }
        return facts;
    }

    private static async Task<string?> SearchWikipediaTitleAsync(HttpClient client, string topic, CancellationToken ct)
    {
        try
        {
            var url  = $"https://en.wikipedia.org/w/api.php?action=query&list=search&srsearch={Uri.EscapeDataString(topic)}&srlimit=1&format=json";
            var json = await client.GetStringAsync(url, ct);
            return JsonNode.Parse(json)?["query"]?["search"]?[0]?["title"]?.GetValue<string>();
        }
        catch { return null; }
    }

    // ── Context builder ───────────────────────────────────────────────────────

    private static string BuildContextString(string topic, List<ResearchFact> facts)
    {
        const int MaxChars = 3000;

        var blogSources = new HashSet<string>(AiBlogFeeds.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);

        // timeline: all news & blog items (most token-dense source of recency signals)
        var timeline = facts
            .Where(f => f.Type == SourceType.News)
            .Take(8)
            .Select(f => string.IsNullOrWhiteSpace(f.Url)
                ? $"[{f.Label}] {f.Text}"
                : $"[{f.Label}] {f.Text} ({f.Url})")
            .ToList();

        // concepts: encyclopedic definitions
        var concepts = facts
            .Where(f => f.Type == SourceType.Definition)
            .Take(3)
            .Select(f => f.Text)
            .ToList();

        // statistics: any fact containing a number
        var statistics = facts
            .Where(f => f.Type == SourceType.Statistic)
            .Take(4)
            .Select(f => string.IsNullOrWhiteSpace(f.Label) || f.Label == "Wikipedia"
                ? f.Text
                : $"{f.Label}: {f.Text}")
            .ToList();

        // examples: DuckDuckGo related topics — real-world usage snippets
        var examples = facts
            .Where(f => f.Label == "Related" && f.Type == SourceType.Fact)
            .Take(4)
            .Select(f => f.Text)
            .ToList();

        // facts: general knowledge items that don't fit the other buckets
        var factItems = facts
            .Where(f => f.Type == SourceType.Fact && f.Label != "Related")
            .Take(5)
            .Select(f => f.Text)
            .ToList();

        // important_steps: sentences with explicit procedural language
        var importantSteps = facts
            .Where(f => ProceduralRx.IsMatch(f.Text))
            .Take(5)
            .Select(f => f.Text)
            .ToList();

        var structured = new
        {
            topic,
            concepts,
            facts          = factItems,
            statistics,
            examples,
            timeline,
            important_steps = importantSteps,
        };

        var json = System.Text.Json.JsonSerializer.Serialize(
            structured,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = false });

        const string Header = "RESEARCH (structured JSON — weave naturally into narration, never list verbatim):\n";
        var result = Header + json;
        return result.Length > MaxChars ? result[..MaxChars] + "\n[truncated]" : result;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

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

    private static List<ResearchFact> MergeAndDeduplicate(IEnumerable<ResearchFact> sources)
    {
        var seen   = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<ResearchFact>();
        foreach (var fact in sources)
        {
            var key = fact.Text[..Math.Min(60, fact.Text.Length)];
            if (seen.Add(key)) merged.Add(fact);
        }
        return merged;
    }

    private static SourceType Classify(string text)
        => DigitRx.IsMatch(text) ? SourceType.Statistic : SourceType.Fact;

    private static string Clean(string text)
    {
        text = HtmlTagRx     .Replace(text, " ");
        text = WikiFootnoteRx.Replace(text, "");
        text = WhitespaceRx  .Replace(text, " ");
        text = WebUtility.HtmlDecode(text).Trim();
        return text.Length > 300 ? text[..297] + "..." : text;
    }

    private static List<string> SplitSentences(string text)
        => [.. SentenceSplitRx
                .Split(text)
                .Where(s => s.Length > 20)
                .Select(s => s.Trim())];

    // SHA-256 of the URL/title → 16 hex chars. Stable and unique per article.
    private static string UniqueId(string source) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..16];

    // ── Internal models ───────────────────────────────────────────────────────

    private enum SourceType { Definition, Fact, Statistic, News }
    private record ResearchFact(string Label, string Text, SourceType Type, string Url = "");
}
