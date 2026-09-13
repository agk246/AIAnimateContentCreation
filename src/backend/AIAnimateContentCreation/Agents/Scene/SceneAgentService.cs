using AIAnimateContentCreation.Agents.Scene.Contracts;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Scene;

/// <summary>
/// Scene agent wrapper over <see cref="SceneAiService"/>.
/// </summary>
public sealed class SceneAgentService(SceneAiService sceneAiService) : ISceneAgent
{
    /// <summary>
    /// Extracts key scene points from approved educational content.
    /// </summary>
    public async Task<SceneExtractKeyPointsResponse> ExtractKeyPointsAsync(SceneExtractKeyPointsRequest request)
    {
        var points = await sceneAiService.ExtractKeyPointsAsync(request.Topic, request.Content);
        return new SceneExtractKeyPointsResponse(points);
    }

    /// <summary>
    /// Generates a structured scene outline from approved content and key points.
    /// </summary>
    public async Task<SceneGenerateOutlineResponse> GenerateOutlineAsync(SceneGenerateOutlineRequest request)
    {
        var outline = await sceneAiService.GenerateOutlineAsync(
            request.Topic,
            request.Content,
            request.SelectedKeyPoints,
            request.Template,
            request.SceneCount,
            request.TargetDurationSecs,
            request.VideoMode,
            request.VideoRatio);
        return new SceneGenerateOutlineResponse(outline);
    }

    /// <summary>
    /// Refines narration and visual description for a single scene.
    /// </summary>
    public async Task<SceneRefineSceneResponse> RefineSceneAsync(SceneRefineSceneRequest request)
    {
        var (narration, visual) = await sceneAiService.RefineSceneAsync(
            request.Topic,
            request.Role,
            request.CurrentNarration,
            request.UserMessage);
        return new SceneRefineSceneResponse(narration, visual);
    }
}
