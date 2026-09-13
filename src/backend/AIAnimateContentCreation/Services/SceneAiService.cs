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
        string template = "",
        int sceneCount = 0,
        int targetDurationSecs = 0,
        string videoMode = "short",
        string videoRatio = "")
    {
        var effectiveDuration = targetDurationSecs > 0
            ? targetDurationSecs
            : string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase) ? 480 : 60;
        var effectiveSceneCount = sceneCount > 0
            ? sceneCount
            : EstimateSceneCount(effectiveDuration, videoMode);
        var (systemPrompt, userPrompt, maxTokens) =
            promptBuilder.BuildGenerateOutlinePrompt(
                topic, content, selectedKeyPoints, template,
                sceneCount, targetDurationSecs, videoMode, videoRatio);
        var raw = await CompleteAsync(systemPrompt, userPrompt, maxTokens);
        return NormalizeOutline(responseParser.ParseOutline(raw), effectiveSceneCount, selectedKeyPoints);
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

    private static int EstimateSceneCount(int durationSecs, string videoMode)
    {
        if (string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase))
            return Math.Clamp(durationSecs / 24, 14, 28);

        if (durationSecs <= 60) return 6;
        if (durationSecs <= 90) return 8;
        if (durationSecs <= 180) return 12;
        if (durationSecs <= 240) return 16;
        return 20;
    }

    private static List<SceneOutlineItem> NormalizeOutline(
        List<SceneOutlineItem> outline,
        int sceneCount,
        IReadOnlyList<string> selectedKeyPoints)
    {
        if (sceneCount <= 0)
            return Renumber(outline);

        var scenes = outline.Count == 0
            ? BuildFallbackOutline(sceneCount, selectedKeyPoints)
            : Renumber(outline);

        while (scenes.Count > sceneCount && scenes.Count > 2)
        {
            var removeAt = Math.Clamp(scenes.Count / 2, 1, scenes.Count - 2);
            scenes.RemoveAt(removeAt);
        }

        while (scenes.Count < sceneCount)
        {
            var insertAt = Math.Max(1, scenes.Count - 1);
            var keyPoint = selectedKeyPoints.Count > 0
                ? selectedKeyPoints[Math.Min(scenes.Count - 1, selectedKeyPoints.Count - 1)]
                : "Advance the story with one clear idea";
            scenes.Insert(insertAt, new SceneOutlineItem(insertAt + 1, "Concept", keyPoint));
        }

        return EnsureBookends(Renumber(scenes));
    }

    private static List<SceneOutlineItem> BuildFallbackOutline(int sceneCount, IReadOnlyList<string> selectedKeyPoints)
    {
        var scenes = new List<SceneOutlineItem>
        {
            new(1, "Hook", "Open with the main viewer problem and stakes.")
        };

        for (var i = 2; i < sceneCount; i++)
        {
            var keyPoint = selectedKeyPoints.Count > 0
                ? selectedKeyPoints[Math.Min(i - 2, selectedKeyPoints.Count - 1)]
                : "Explain one important part of the topic.";
            scenes.Add(new SceneOutlineItem(i, "Concept", keyPoint));
        }

        if (sceneCount > 1)
            scenes.Add(new SceneOutlineItem(sceneCount, "CTA", "Close with the practical takeaway and next step."));

        return scenes;
    }

    private static List<SceneOutlineItem> Renumber(IEnumerable<SceneOutlineItem> scenes) =>
        scenes.Select((s, i) => s with { SceneNumber = i + 1 }).ToList();

    private static List<SceneOutlineItem> EnsureBookends(List<SceneOutlineItem> scenes)
    {
        if (scenes.Count == 0) return scenes;
        scenes[0] = scenes[0] with { Role = "Hook" };
        if (scenes.Count > 1)
            scenes[^1] = scenes[^1] with { Role = "CTA" };
        return scenes;
    }
}
