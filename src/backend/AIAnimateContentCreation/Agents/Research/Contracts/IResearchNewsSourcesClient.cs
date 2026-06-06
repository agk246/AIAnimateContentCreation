using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Research.Contracts;

/// <summary>
/// Fetches raw live-news items from external providers for a topic.
/// </summary>
public interface IResearchNewsSourcesClient
{
    Task<List<NewsItem>> FetchGoogleNewsItemsAsync(string topic, CancellationToken ct);
    Task<List<NewsItem>> FetchHackerNewsItemsAsync(string topic, CancellationToken ct);
    Task<List<NewsItem>> FetchAiBlogItemsAsync(string topic, CancellationToken ct);
}
