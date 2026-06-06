using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Executes the research stage with skip rules and context logging.
/// </summary>
public sealed class PipelineResearchStage(IResearchAgent researchAgent) : IPipelineResearchStage
{
    public async Task RunAsync(PipelineContext ctx)
    {
        if (!string.IsNullOrWhiteSpace(ctx.Research.Context))
        {
            ctx.Log("Research", $"skipped - pre-built context provided ({ctx.Research.Context.Length} chars)");
            return;
        }

        if (!ctx.Request.UseResearch)
        {
            ctx.Log("Research", "skipped - UseResearch=false");
            return;
        }

        ctx.Research = await researchAgent.ResearchAsync(ctx.Request.Topic);
        ctx.Log("Research", $"fetched {ctx.Research.FactCount} facts from {ctx.Research.Sources.Count} sources");
    }
}
