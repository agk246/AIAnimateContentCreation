using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.VisualStoryboard.Contracts;

/// <summary>
/// Request payload for creating a visual storyboard from generated content scenes.
/// </summary>
public sealed record VisualStoryboardRequest(
    ContentResponse Content,
    string Topic,
    string Tone,
    string ResearchContext = "",
    List<string>? ResearchSources = null);

/// <summary>
/// One storyboard scene defining what to show and how to animate it.
/// </summary>
public sealed record VisualStoryboardScene(
    int SceneNumber,
    string Narration,
    string VisualType,
    string VisualIntent,
    string ScreenText,
    string AiImagePrompt,
    string StockSearchQuery,
    string Motion,
    string Transition);

/// <summary>
/// Full storyboard response for a generated script.
/// </summary>
public sealed record VisualStoryboardResponse(
    string Topic,
    string Tone,
    List<VisualStoryboardScene> Scenes);
