using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.StockQuery.Contracts;

/// <summary>
/// Builds and evaluates stock-search queries from scene context.
/// </summary>
public interface IStockQueryAgent
{
    string Build(string? topic, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt);
    string BuildImagePrompt(string? topic, string? aiImagePrompt, string? stockSearchQuery, string? narration);
    SceneQueryVariants BuildVariants(string? topic, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt);
    QueryQualityScore ScoreQueryQuality(string? query);
    string GetSceneCategory(string? source);
    string ExtractFallbackQuery(string prompt);
}

