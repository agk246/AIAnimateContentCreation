using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Research.Contracts;

/// <summary>
/// Contract for the Research agent.
/// This agent gathers external context (news, web pages, reference media)
/// and returns structured data that downstream content/video agents can use.
/// </summary>
public interface IResearchAgent
{
    /// <summary>
    /// Runs a multi-source research workflow for a topic and returns
    /// normalized context, source list, and fact count.
    /// </summary>
    Task<ResearchResult> ResearchAsync(string topic, CancellationToken ct = default);

    /// <summary>
    /// Fetches and extracts readable content from a single URL.
    /// Returns null when the page cannot be fetched or parsed safely.
    /// </summary>
    Task<UrlFetchResult?> FetchUrlContentAsync(string url, CancellationToken ct = default);

    /// <summary>
    /// Downloads a page's Open Graph image to a local path.
    /// Useful for news-first visuals when a source URL is available.
    /// </summary>
    Task<bool> FetchOgImageAsync(string articleUrl, string outputPath, CancellationToken ct = default);

    /// <summary>
    /// Fetches live news items for UI/library flows, then normalizes,
    /// deduplicates, and scores results for trend relevance.
    /// </summary>
    Task<List<NewsItem>> FetchNewsItemsAsync(string topic, CancellationToken ct = default);

    /// <summary>
    /// Removes duplicate news items using URL/title/source heuristics.
    /// </summary>
    List<NewsItem> DeduplicateNewsItems(List<NewsItem> items);

    /// <summary>
    /// Keeps only recent news items (today/yesterday logic).
    /// </summary>
    List<NewsItem> FilterToTodayAndYesterday(List<NewsItem> items);

    /// <summary>
    /// Assigns trend scores and returns items ordered by relevance.
    /// </summary>
    List<NewsItem> ScoreTrending(List<NewsItem> items);
}
