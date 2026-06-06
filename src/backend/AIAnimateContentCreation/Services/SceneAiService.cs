using AIAnimateContentCreation.Agents.Scene.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Handles scene-outline AI operations: key point extraction, outline generation, and scene refinement.
/// </summary>
public class SceneAiService(
    IConfiguration config,
    ISceneModelClient sceneModelClient,
    IScenePromptBuilder promptBuilder,
    ISceneResponseParser responseParser)
{
    /// <summary>
    /// Extracts concise key points from approved content.
    /// </summary>
    public async Task<List<string>> ExtractKeyPointsAsync(string topic, string content)
    {
        var (systemPrompt, userPrompt, maxTokens) = promptBuilder.BuildExtractKeyPointsPrompt(topic, content);
        var raw = await CompleteAsync(systemPrompt, userPrompt, maxTokens);
        return responseParser.ParseKeyPoints(raw);
    }

    /// <summary>
    /// Produces a scene-level outline from selected key points and approved content.
    /// </summary>
    public async Task<List<SceneOutlineItem>> GenerateOutlineAsync(
        string topic,
        string content,
        List<string> selectedKeyPoints,
        string template = "")
    {
        var (systemPrompt, userPrompt, maxTokens) =
            promptBuilder.BuildGenerateOutlinePrompt(topic, content, selectedKeyPoints, template);
        var raw = await CompleteAsync(systemPrompt, userPrompt, maxTokens);
        return responseParser.ParseOutline(raw);
    }

    /// <summary>
    /// Refines a single scene narration and visual direction from user feedback.
    /// </summary>
    public async Task<(string Narration, string VisualDescription)> RefineSceneAsync(
        string topic, string role, string currentNarration, string userMessage)
    {
        var (systemPrompt, userPrompt, maxTokens) =
            promptBuilder.BuildRefineScenePrompt(topic, role, currentNarration, userMessage);
        var raw = await CompleteAsync(systemPrompt, userPrompt, maxTokens);
        return responseParser.ParseRefinedScene(raw, currentNarration);
    }

    /// <summary>
    /// Executes a single Scene agent model call using shared transport.
    /// </summary>
    private async Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens = 500)
    {
        var model = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt },
            new { role = "user", content = userPrompt }
        };

        return await sceneModelClient.CompleteChatAsync(model, maxTokens, messages);
    }
}
