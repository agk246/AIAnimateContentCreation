using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Builds a deterministic scene plan from analyzed pipeline intent.
/// </summary>
public interface IScenePlannerStage
{
    Task<ScenePlan> PlanAsync(PipelineContext ctx);
}
