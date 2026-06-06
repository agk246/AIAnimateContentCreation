using AIAnimateContentCreation.Data;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Agents.RagResearch.Contracts;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AIAnimateContentCreation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class NewsController(
    IResearchAgent researchAgent,
    IRagResearchAgent ragResearchAgent,
    NewsDbContext db,
    VisionAiService visionAiService,
    NewsFactExtractionService factExtractor,
    NewsFactValidationService factValidator) : ControllerBase
{
    [HttpPost("rag/url")]
    public async Task<IActionResult> RunUrlRag([FromBody] RagUrlRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Topic) || string.IsNullOrWhiteSpace(request.Url))
            return BadRequest(new { error = "topic and url are required." });
        var result = await ragResearchAgent.RunUrlRagAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("rag/topic")]
    public async Task<IActionResult> RunTopicRag([FromBody] RagTopicRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Topic))
            return BadRequest(new { error = "topic is required." });
        var result = await ragResearchAgent.RunTopicRagAsync(request, ct);
        return Ok(result);
    }

    // ── Categorize + extract facts (structured context only) ──────────────────

    /// <summary>
    /// POST /api/news/categorize
    /// Categorizes each news item into a NewsCategory string.
    /// </summary>
    [HttpPost("categorize")]
    public IActionResult Categorize([FromBody] List<NewsItem> articles)
    {
        var categorized = articles.Select(a => new CategorizedNewsItem
        {
            Id = a.Id,
            Title = a.Title,
            Category = factExtractor.Categorize(a)
        }).ToList();

        return Ok(new { items = categorized });
    }

    /// <summary>
    /// POST /api/news/extract-facts
    /// Converts raw news items into structured NewsFact objects.
    /// Important: send this structured output to content generation, not full articles.
    /// </summary>
    [HttpPost("extract-facts")]
    public IActionResult ExtractFacts([FromBody] List<NewsItem> articles)
    {
        var facts = articles.Select(factExtractor.ExtractFact).ToList();
        return Ok(new { facts });
    }

    /// <summary>
    /// POST /api/news/validate-facts
    /// Validates and scores extracted facts before they are passed to content generation.
    /// </summary>
    [HttpPost("validate-facts")]
    public IActionResult ValidateFacts([FromBody] List<NewsFact> facts)
    {
        var validated = factValidator.Validate(facts);
        return Ok(new { facts = validated });
    }

    // ── Deep research on a single topic ──────────────────────────────────────

    /// <summary>
    /// POST /api/news/deep-research
    /// Runs an in-depth research pass on the given topic using the Research agent.
    /// The agent searches multiple sources, collects facts, and returns a context summary
    /// plus a list of source URLs. Use this when you need rich background info, not just headlines.
    /// Body: { topic: string }
    /// Returns: { context, facts_found, sources, urls }
    /// </summary>
    [HttpPost("deep-research")]
    public async Task<IActionResult> DeepResearch([FromBody] DeepResearchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Topic))
            return BadRequest(new { error = "Topic is required." });

        var result = await researchAgent.ResearchAsync(request.Topic, ct);

        return Ok(new
        {
            context    = result.Context,
            facts_found = result.FactCount,
            sources    = result.Sources,
            urls       = result.Urls,
        });
    }

    // ── Analyze an uploaded image with GPT-4o Vision ─────────────────────────

    /// <summary>
    /// POST /api/news/analyze-image  (multipart/form-data, field name: "file")
    /// Accepts a JPEG, PNG, GIF, or WebP image (max 20 MB) and sends it to VisionAiService
    /// (GPT-4o Vision) for analysis. Returns a description of what's in the image.
    /// Used by the Research screen to let users upload a reference image for AI context.
    /// </summary>
    [HttpPost("analyze-image")]
    [RequestSizeLimit(20 * 1024 * 1024)] // 20 MB
    public async Task<IActionResult> AnalyzeImage(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "No image file provided." });

        var allowed = new[] { "image/jpeg", "image/png", "image/gif", "image/webp" };
        var mime    = file.ContentType.ToLowerInvariant();
        if (!allowed.Contains(mime))
            return BadRequest(new { error = "Unsupported image type. Use JPEG, PNG, GIF, or WebP." });

        // Read the file into a byte array so VisionAiService can send it to the AI API
        using var ms    = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        var result = await visionAiService.AnalyzeImageAsync(bytes, mime);
        return Ok(result);
    }

    // ── Fetch and scrape a single URL → research context ─────────────────────

    /// <summary>
    /// POST /api/news/fetch-url
    /// Downloads and parses the HTML content of a given URL, then extracts readable text.
    /// Returns a structured research context object so the AI can use the page as a source.
    /// Returns 400 if the page blocks scrapers or requires login.
    /// Body: { url: string }
    /// </summary>
    [HttpPost("fetch-url")]
    public async Task<IActionResult> FetchUrl(
        [FromBody] FetchUrlRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Url))
            return BadRequest(new { error = "URL is required." });

        var result = await researchAgent.FetchUrlContentAsync(request.Url, ct);
        if (result == null)
            return BadRequest(new { error = "Could not fetch or parse the URL. It may require login or block scrapers." });

        return Ok(result);
    }

    // ── Fetch live news ───────────────────────────────────────────────────────

    /// <summary>
    /// GET /api/news/latest?topic=...
    /// Fetches LIVE news articles from the internet for the given topic via the Research agent.
    /// Default topic is "artificial intelligence" if omitted.
    /// Returns FetchNewsResponse: { articles, topic, fetchedAt }
    /// NOTE: this hits the internet in real time — it is not reading from the database.
    /// </summary>
    [HttpGet("latest")]
    public async Task<IActionResult> GetLatest(
        [FromQuery] string topic = "artificial intelligence",
        CancellationToken ct = default)
    {
        var articles = await researchAgent.FetchNewsItemsAsync(topic, ct);
        return Ok(new FetchNewsResponse
        {
            Articles  = articles,
            Topic     = topic,
            FetchedAt = DateTime.UtcNow.ToString("MMM d, yyyy HH:mm UTC"),
        });
    }

    // ── Save articles to library ──────────────────────────────────────────────

    /// <summary>
    /// POST /api/news/save
    /// Saves a list of NewsItem objects into the SavedNews (library) table.
    /// Duplicates are skipped by URL — safe to call multiple times with the same articles.
    /// Body: NewsItem[]
    /// Returns: { saved: number, message: string }
    /// </summary>
    [HttpPost("save")]
    public async Task<IActionResult> Save([FromBody] List<NewsItem> articles)
    {
        int saved = 0;
        foreach (var a in articles)
        {
            // Skip if URL already exists (unique index)
            if (await db.SavedNews.AnyAsync(n => n.Url == a.Url)) continue;

            db.SavedNews.Add(new SavedNewsItem
            {
                Title       = a.Title,
                Description = a.Description,
                Source      = a.Source,
                SourceIcon  = a.SourceIcon,
                Date        = a.Date,
                Url         = a.Url,
                Points      = a.Points,
                SavedAt     = DateTime.UtcNow,
            });
            saved++;
        }
        await db.SaveChangesAsync();
        return Ok(new { saved, message = $"{saved} article(s) added to library." });
    }

    // ── List saved library ────────────────────────────────────────────────────

    /// <summary>
    /// GET /api/news/library?search=...
    /// Returns all articles in the SavedNews library, ordered newest first.
    /// If the optional `search` query param is provided, filters by title or tags (case-insensitive on SQLite).
    /// Returns: { articles: NewsItem[], total: number }
    /// </summary>
    [HttpGet("library")]
    public async Task<IActionResult> GetLibrary([FromQuery] string? search = null)
    {
        var query = db.SavedNews.AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(n =>
                n.Title.Contains(search) || n.Tags.Contains(search));

        var items = await query
            .OrderByDescending(n => n.SavedAt)
            .Select(n => new NewsItem
            {
                Id          = n.Id.ToString(),
                Title       = n.Title,
                Description = n.Description,
                Source      = n.Source,
                SourceIcon  = n.SourceIcon,
                Date        = n.Date,
                Url         = n.Url,
                Points      = n.Points,
            })
            .ToListAsync();

        return Ok(new { articles = items, total = items.Count });
    }

    // ── Delete one saved article ──────────────────────────────────────────────

    /// <summary>
    /// DELETE /api/news/library/{id}
    /// Removes a single article from the SavedNews library by its integer primary key.
    /// Returns 404 if the article does not exist.
    /// Returns: { deleted: true }
    /// </summary>
    [HttpDelete("library/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var item = await db.SavedNews.FindAsync(id);
        if (item == null) return NotFound();
        db.SavedNews.Remove(item);
        await db.SaveChangesAsync();
        return Ok(new { deleted = true });
    }

    // ── Clear entire library ──────────────────────────────────────────────────

    /// <summary>
    /// DELETE /api/news/library
    /// Removes ALL articles from the SavedNews library.
    /// This is a destructive operation — all saved articles will be permanently deleted.
    /// Returns: { deleted: count }
    /// </summary>
    [HttpDelete("library")]
    public async Task<IActionResult> ClearAll()
    {
        var count = await db.SavedNews.CountAsync();
        db.SavedNews.RemoveRange(db.SavedNews);
        await db.SaveChangesAsync();
        return Ok(new { deleted = count });
    }

    // ── Persisted fetched-news cache ──────────────────────────────────────────

    /// <summary>
    /// GET /api/news/fetched
    /// Returns the last-fetched news batch stored in the FetchedNews table.
    /// This is a CACHED result — it persists across page refreshes so the UI
    /// can restore the previous fetch without hitting the internet again.
    /// Articles are ordered by Points (relevance score) descending.
    /// Returns FetchNewsResponse: { articles, topic, fetchedAt }
    /// </summary>
    [HttpGet("fetched")]
    public async Task<IActionResult> GetFetched()
    {
        var raw = await db.FetchedNews
            .Select(n => new NewsItem
            {
                Id          = n.Id,
                Title       = n.Title,
                Description = n.Description,
                Source      = n.Source,
                SourceIcon  = n.SourceIcon,
                Date        = n.Date,
                Url         = n.Url,
                Points      = n.Points,
            })
            .ToListAsync();

        var deduped = researchAgent.DeduplicateNewsItems(raw);
        var recent = researchAgent.FilterToTodayAndYesterday(deduped);
        var items = researchAgent.ScoreTrending(recent);

        // Use the most recent FetchedAt timestamp from the table, or empty string if nothing is cached
        var fetchedAt = db.FetchedNews.Any()
            ? db.FetchedNews.Max(n => n.FetchedAt).ToString("MMM d, yyyy HH:mm UTC")
            : string.Empty;

        return Ok(new FetchNewsResponse
        {
            Articles  = items,
            Topic     = string.Empty,
            FetchedAt = fetchedAt,
        });
    }

    /// <summary>
    /// DELETE /api/news/fetched
    /// Clears all rows from the FetchedNews table (the temporary fetch cache).
    /// After this, GetFetched() will return an empty list until the next live fetch.
    /// Returns: { deleted: count }
    /// </summary>
    [HttpDelete("fetched")]
    public async Task<IActionResult> ClearFetched()
    {
        var count = await db.FetchedNews.CountAsync();
        db.FetchedNews.RemoveRange(db.FetchedNews);
        await db.SaveChangesAsync();
        return Ok(new { deleted = count });
    }

    // ── RSS feed registry ─────────────────────────────────────────────────────

    /// <summary>
    /// GET /api/news/feeds
    /// Returns all RSS feed sources registered in the RssFeeds table.
    /// Sorted by Category then Name so the UI can group them logically.
    /// Returns: { feeds: RssFeed[] }
    /// </summary>
    [HttpGet("feeds")]
    public async Task<IActionResult> GetFeeds()
    {
        var feeds = await db.RssFeeds
            .OrderBy(f => f.Category).ThenBy(f => f.Name)
            .ToListAsync();
        return Ok(new { feeds });
    }

    /// <summary>
    /// POST /api/news/feeds
    /// Registers a new RSS feed source in the database.
    /// Name and Url are required. Icon defaults to "📰" if not provided. Category defaults to "General Tech".
    /// Returns 409 Conflict if the same URL is already registered.
    /// New feeds start as active (IsActive = true).
    /// Body: { name, url, icon?, category? }
    /// Returns the created RssFeed object.
    /// </summary>
    [HttpPost("feeds")]
    public async Task<IActionResult> AddFeed([FromBody] AddFeedRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Url) || string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "Name and Url are required." });

        if (await db.RssFeeds.AnyAsync(f => f.Url == req.Url))
            return Conflict(new { error = "A feed with this URL already exists." });

        var feed = new RssFeed
        {
            Name      = req.Name.Trim(),
            Icon      = string.IsNullOrWhiteSpace(req.Icon) ? "📰" : req.Icon.Trim(),
            Url       = req.Url.Trim(),
            Category  = req.Category?.Trim() ?? "General Tech",
            IsActive  = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.RssFeeds.Add(feed);
        await db.SaveChangesAsync();
        return Ok(feed);
    }

    /// <summary>
    /// PATCH /api/news/feeds/{id}/toggle
    /// Flips the IsActive flag of the RSS feed with the given ID.
    /// If the feed was active it becomes inactive, and vice versa.
    /// Returns 404 if no feed with that ID exists.
    /// Returns: { id, is_active }
    /// </summary>
    [HttpPatch("feeds/{id:int}/toggle")]
    public async Task<IActionResult> ToggleFeed(int id)
    {
        var feed = await db.RssFeeds.FindAsync(id);
        if (feed == null) return NotFound();
        feed.IsActive = !feed.IsActive;
        await db.SaveChangesAsync();
        return Ok(new { id = feed.Id, is_active = feed.IsActive });
    }

    /// <summary>
    /// DELETE /api/news/feeds/{id}
    /// Permanently removes the RSS feed source with the given ID from the database.
    /// Returns 404 if no feed with that ID exists.
    /// Returns: { deleted: true }
    /// </summary>
    [HttpDelete("feeds/{id:int}")]
    public async Task<IActionResult> DeleteFeed(int id)
    {
        var feed = await db.RssFeeds.FindAsync(id);
        if (feed == null) return NotFound();
        db.RssFeeds.Remove(feed);
        await db.SaveChangesAsync();
        return Ok(new { deleted = true });
    }
}
