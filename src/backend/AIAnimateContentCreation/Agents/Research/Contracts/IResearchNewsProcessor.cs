using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Research.Contracts;

/// <summary>
/// Encapsulates deterministic news post-processing logic
/// (deduplication, recency filtering, and trend scoring).
/// </summary>
public interface IResearchNewsProcessor
{
    List<NewsItem> DeduplicateNewsItems(List<NewsItem> items);
    List<NewsItem> FilterToTodayAndYesterday(List<NewsItem> items);
    List<NewsItem> ScoreTrending(List<NewsItem> items);
}
