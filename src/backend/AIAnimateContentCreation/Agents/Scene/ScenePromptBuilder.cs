using AIAnimateContentCreation.Agents.Scene.Contracts;

namespace AIAnimateContentCreation.Agents.Scene;

/// <summary>
/// Default prompt builder for Scene agent generation and refinement calls.
/// </summary>
public sealed class ScenePromptBuilder(ScenePromptTemplateLoader templateLoader) : IScenePromptBuilder
{
    /// <inheritdoc />
    public (string SystemPrompt, string UserPrompt, int MaxTokens) BuildExtractKeyPointsPrompt(string topic, string content)
    {
        var systemPrompt = templateLoader.Load("EXTRACT_KEY_POINTS_SYSTEM.md");
        var userPrompt = templateLoader.Load("EXTRACT_KEY_POINTS_USER.md")
            .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
            .Replace("{{CONTENT}}", content, StringComparison.Ordinal);
        return (systemPrompt, userPrompt, 600);
    }

    /// <inheritdoc />
    public (string SystemPrompt, string UserPrompt, int MaxTokens) BuildGenerateOutlinePrompt(
        string topic,
        string content,
        IReadOnlyList<string> selectedKeyPoints,
        string template,
        int sceneCount,
        int targetDurationSecs,
        string videoMode,
        string videoRatio)
    {
        var effectiveDuration = targetDurationSecs > 0
            ? targetDurationSecs
            : string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase) ? 480 : 60;
        var effectiveSceneCount = sceneCount > 0
            ? sceneCount
            : EstimateSceneCount(effectiveDuration, videoMode, selectedKeyPoints.Count);
        var wordsPerScene = Math.Max(12, (int)Math.Round(effectiveDuration / Math.Max(1.0, effectiveSceneCount) / 60.0 * 130));
        var templateHint = template.ToLowerInvariant() switch
        {
            "tutorial" => "Hook -> Problem -> Concept x N (one per key point) -> Examples -> CTA",
            "news" => "Hook -> Context -> Deep Dive -> Impact -> What's Next -> CTA",
            "explainer" => "Hook -> Analogy -> Mechanics -> Mistakes -> Takeaways -> CTA",
            "story" => "Hook -> Real Story -> Conflict -> Resolution -> Takeaways -> CTA",
            _ => "Hook -> [roles that best serve the topic] -> CTA"
        };

        var keyPointsBlock = selectedKeyPoints.Count > 0
            ? "KEY POINTS THAT MUST BE COVERED:\n" +
              string.Join("\n", selectedKeyPoints.Select((p, i) => $"  {i + 1}. {p}"))
            : string.Empty;

        var systemPrompt = templateLoader.Load("GENERATE_OUTLINE_SYSTEM.md");
        var userPrompt = templateLoader.Load("GENERATE_OUTLINE_USER.md")
            .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
            .Replace("{{TEMPLATE_HINT}}", templateHint, StringComparison.Ordinal)
            .Replace("{{SCENE_COUNT}}", effectiveSceneCount.ToString(), StringComparison.Ordinal)
            .Replace("{{TARGET_DURATION_SECS}}", effectiveDuration.ToString(), StringComparison.Ordinal)
            .Replace("{{WORDS_PER_SCENE}}", wordsPerScene.ToString(), StringComparison.Ordinal)
            .Replace("{{VIDEO_MODE}}", string.IsNullOrWhiteSpace(videoMode) ? "short" : videoMode, StringComparison.Ordinal)
            .Replace("{{VIDEO_RATIO}}", string.IsNullOrWhiteSpace(videoRatio) ? "9:16" : videoRatio, StringComparison.Ordinal)
            .Replace("{{KEY_POINTS_BLOCK}}", keyPointsBlock.Length > 0 ? keyPointsBlock + "\n\n" : string.Empty, StringComparison.Ordinal)
            .Replace("{{CONTENT}}", content, StringComparison.Ordinal);

        return (systemPrompt, userPrompt, Math.Clamp(500 + effectiveSceneCount * 90, 1000, 2600));
    }

    private static int EstimateSceneCount(int durationSecs, string videoMode, int selectedKeyPointCount)
    {
        if (string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase))
            return Math.Clamp(durationSecs / 24, 14, 28);

        var durationCount = durationSecs <= 60
            ? 6
            : durationSecs <= 90
                ? 8
                : Math.Clamp(durationSecs / 20, 8, 16);

        return Math.Clamp(Math.Max(durationCount, Math.Min(selectedKeyPointCount + 2, durationCount)), 3, durationCount);
    }

    /// <inheritdoc />
    public (string SystemPrompt, string UserPrompt, int MaxTokens) BuildRefineScenePrompt(
        string topic,
        string role,
        string currentNarration,
        string userMessage)
    {
        var systemPrompt = templateLoader.Load("REFINE_SCENE_SYSTEM.md");
        var userPrompt = templateLoader.Load("REFINE_SCENE_USER.md")
            .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
            .Replace("{{ROLE}}", role, StringComparison.Ordinal)
            .Replace("{{CURRENT_NARRATION}}", currentNarration, StringComparison.Ordinal)
            .Replace("{{USER_MESSAGE}}", userMessage, StringComparison.Ordinal);

        return (systemPrompt, userPrompt, 500);
    }
}
