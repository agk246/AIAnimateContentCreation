using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Contracts;

/// <summary>
/// Request DTO for pipeline execution.
/// </summary>
public sealed record PipelineRunRequest(
    ContentRequest Request,
    ResearchResult? PrebuiltResearch = null,
    SceneContinuityContext? Continuity = null);
