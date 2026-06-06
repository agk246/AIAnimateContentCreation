using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Handles finalization responsibilities after narration/visual stages.
/// </summary>
public interface IPipelineFinalizationStage
{
    void RunSceneAccuracy(PipelineContext ctx);
    void RunAssemble(PipelineContext ctx);
}
