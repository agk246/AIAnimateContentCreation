using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Contracts;

/// <summary>
/// Agent contract for running the end-to-end video planning pipeline.
/// </summary>
public interface IPipelineAgent
{
    Task<PipelineContext> RunAsync(
        ContentRequest request,
        ResearchResult? prebuiltResearch = null,
        SceneContinuityContext? continuity = null);
}
