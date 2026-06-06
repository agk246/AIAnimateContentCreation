namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Visual;

/// <summary>
/// Generates stock search queries and AI image prompts for directed scenes.
/// </summary>
public interface IVisualPromptStrategy
{
    string BuildStockQuery(string role, string visualDesc, string topic, string coreIdea);
    string BuildNewsStockQuery(string role, string visualDesc, string topic, string coreIdea, string narration);
    string BuildAiPrompt(string role, string visualDesc, string topic, string coreIdea, string imageModel, int sceneNumber, string[] keyEntities);
    string BuildNewsAiPrompt(string role, string visualDesc, string topic, string coreIdea, string narration, int sceneNumber, string[] keyEntities);
    string EnrichStockQuery(string query, string[] entities, string narration);
}
