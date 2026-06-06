using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Handles research-stage orchestration rules for pipeline execution.
/// </summary>
public interface IPipelineResearchStage
{
    Task RunAsync(PipelineContext ctx);
}
