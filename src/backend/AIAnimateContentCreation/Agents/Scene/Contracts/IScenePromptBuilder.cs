namespace AIAnimateContentCreation.Agents.Scene.Contracts;

/// <summary>
/// Builds prompt payloads for Scene agent LLM calls.
/// </summary>
public interface IScenePromptBuilder
{
    /// <summary>
    /// Builds prompts for key-point extraction from approved content.
    /// </summary>
    (string SystemPrompt, string UserPrompt, int MaxTokens) BuildExtractKeyPointsPrompt(string topic, string content);

    /// <summary>
    /// Builds prompts for scene outline generation from approved content and key points.
    /// </summary>
    (string SystemPrompt, string UserPrompt, int MaxTokens) BuildGenerateOutlinePrompt(
        string topic,
        string content,
        IReadOnlyList<string> selectedKeyPoints,
        string template,
        int sceneCount,
        int targetDurationSecs,
        string videoMode,
        string videoRatio);

    /// <summary>
    /// Builds prompts for single-scene narration refinement.
    /// </summary>
    (string SystemPrompt, string UserPrompt, int MaxTokens) BuildRefineScenePrompt(
        string topic,
        string role,
        string currentNarration,
        string userMessage);
}
