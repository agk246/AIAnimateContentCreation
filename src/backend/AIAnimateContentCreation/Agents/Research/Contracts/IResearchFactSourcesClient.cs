namespace AIAnimateContentCreation.Agents.Research.Contracts;

/// <summary>
/// Fetches fact-oriented research artifacts from external sources.
/// </summary>
public interface IResearchFactSourcesClient
{
    Task<List<ResearchFactItem>> FetchGoogleNewsFactsAsync(string topic, CancellationToken ct);
    Task<List<ResearchFactItem>> FetchHackerNewsFactsAsync(string topic, CancellationToken ct);
    Task<List<ResearchFactItem>> FetchDuckDuckGoFactsAsync(string topic, CancellationToken ct);
    Task<List<ResearchFactItem>> FetchWikipediaFactsAsync(string topic, CancellationToken ct);
    Task<List<ResearchFactItem>> FetchAiBlogFactsAsync(string topic, CancellationToken ct);
}
