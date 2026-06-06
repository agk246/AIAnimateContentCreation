using AIAnimateContentCreation.Agents.StockQuery.Contracts;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.StockQuery;

/// <summary>
/// Agent wrapper around stock-query strategy logic.
/// Keeps controllers/orchestrators decoupled from concrete query builders.
/// </summary>
public sealed class StockQueryAgentService : IStockQueryAgent
{
    public string Build(string? topic, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt) =>
        SceneVideoQueryBuilder.Build(topic, visualIntent, stockSearchQuery, narration, aiImagePrompt);

    public string BuildImagePrompt(string? topic, string? aiImagePrompt, string? stockSearchQuery, string? narration) =>
        SceneVideoQueryBuilder.BuildImagePrompt(topic, aiImagePrompt, stockSearchQuery, narration);

    public SceneQueryVariants BuildVariants(string? topic, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt) =>
        SceneVideoQueryBuilder.BuildVariants(topic, visualIntent, stockSearchQuery, narration, aiImagePrompt);

    public QueryQualityScore ScoreQueryQuality(string? query) =>
        SceneVideoQueryBuilder.ScoreQueryQuality(query);

    public string GetSceneCategory(string? source) =>
        SceneVideoQueryBuilder.GetSceneCategory(source);

    public string ExtractFallbackQuery(string prompt) =>
        SceneVideoQueryBuilder.ExtractFallbackQuery(prompt);
}

