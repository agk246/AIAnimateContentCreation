using AIAnimateContentCreation.Agents.Pipeline.Contracts;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline;

/// <summary>
/// Agent facade over pipeline orchestration. Keeps controllers dependent on agent contracts.
/// </summary>
public sealed class PipelineAgentService(VideoPipelineOrchestrator orchestrator) : IPipelineAgent
{
    /// <summary>
    /// Runs the appropriate short/long pipeline and returns the complete pipeline context.
    /// </summary>
    public Task<PipelineContext> RunAsync(
        ContentRequest request,
        ResearchResult? prebuiltResearch = null,
        SceneContinuityContext? continuity = null) =>
        orchestrator.RunAsync(request, prebuiltResearch, continuity);
}
