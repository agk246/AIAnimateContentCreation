using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Services.Pipeline;

/// <summary>
/// Routes incoming requests to the correct pipeline based on video mode:
///   short / Reels / Shorts  →  ShortVideoPipeline  (5 stages, ~15-25s)
///   full_explainer / YouTube →  LongVideoPipeline   (8 stages, ~30-50s)
/// </summary>
public sealed class VideoPipelineOrchestrator(
    ShortVideoPipeline shortPipeline,
    LongVideoPipeline longPipeline,
    ILogger<VideoPipelineOrchestrator> logger)
{
    public Task<PipelineContext> RunAsync(
        ContentRequest request,
        ResearchResult? prebuiltResearch = null,
        SceneContinuityContext? continuity = null)
    {
        var isLong = string.Equals(request.VideoMode, "full_explainer", StringComparison.OrdinalIgnoreCase);

        logger.LogInformation(
            "[Orchestrator] routing topic={Topic} → {Pipeline}",
            request.Topic, isLong ? "LongVideoPipeline" : "ShortVideoPipeline");

        return isLong
            ? longPipeline.RunAsync(request, prebuiltResearch, continuity)
            : shortPipeline.RunAsync(request, prebuiltResearch, continuity);
    }
}
