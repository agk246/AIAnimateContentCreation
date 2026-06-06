using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Handles post-assembly checks that should not fail the pipeline.
/// </summary>
public interface IPipelinePostQualityStage
{
    void RunValidation(PipelineContext ctx);
    Task RunQualityAsync(PipelineContext ctx);
}
