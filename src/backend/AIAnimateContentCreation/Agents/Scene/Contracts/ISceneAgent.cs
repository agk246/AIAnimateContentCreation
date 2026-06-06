namespace AIAnimateContentCreation.Agents.Scene.Contracts;

/// <summary>
/// Agent contract for scene extraction, planning, and refinement.
/// </summary>
public interface ISceneAgent
{
    Task<SceneExtractKeyPointsResponse> ExtractKeyPointsAsync(SceneExtractKeyPointsRequest request);

    Task<SceneGenerateOutlineResponse> GenerateOutlineAsync(SceneGenerateOutlineRequest request);

    Task<SceneRefineSceneResponse> RefineSceneAsync(SceneRefineSceneRequest request);
}
