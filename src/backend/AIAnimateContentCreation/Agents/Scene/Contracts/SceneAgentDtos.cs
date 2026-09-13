using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Scene.Contracts;

/// <summary>
/// Request contract for extracting key points from approved content.
/// </summary>
public sealed record SceneExtractKeyPointsRequest(string Topic, string Content);

/// <summary>
/// Response contract for extracted scene key points.
/// </summary>
public sealed record SceneExtractKeyPointsResponse(List<string> KeyPoints);

/// <summary>
/// Request contract for generating a scene outline from selected key points.
/// </summary>
public sealed record SceneGenerateOutlineRequest(
    string Topic,
    string Content,
    List<string> SelectedKeyPoints,
    string Template = "",
    int SceneCount = 0,
    int TargetDurationSecs = 0,
    string VideoMode = "short",
    string VideoRatio = "");

/// <summary>
/// Response contract for generated scene outline items.
/// </summary>
public sealed record SceneGenerateOutlineResponse(List<SceneOutlineItem> Outline);

/// <summary>
/// Request contract for refining a single scene narration/visual pair.
/// </summary>
public sealed record SceneRefineSceneRequest(
    string Topic,
    string Role,
    string CurrentNarration,
    string UserMessage);

/// <summary>
/// Response contract for a refined scene payload.
/// </summary>
public sealed record SceneRefineSceneResponse(string Narration, string VisualDescription);
