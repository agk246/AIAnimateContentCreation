using System.Diagnostics;
using AIAnimateContentCreation.Agents.Pipeline.Internal;
using AIAnimateContentCreation.Agents.Pipeline.Stages;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline;

/// <summary>
/// Short-form pipeline (Reels / Shorts — ≤ 120s).
///
/// Stages: Intent → Plan → Narration → Visual → Assemble
///
/// Research is skipped — short videos don't need deep research context.
/// If a pre-built research context is supplied (e.g. from news deep-research),
/// it is used directly without fetching.
/// Validate and Quality stages are skipped for speed.
/// </summary>
public sealed class ShortVideoPipeline(
    IntentAnalyzerService intentAnalyzer,
    IScenePlannerStage scenePlanner,
    INarrationWriterStage narrationWriter,
    IVisualDirectorStage visualDirector,
    IPipelineFinalizationStage finalizationStage,
    ILogger<ShortVideoPipeline> logger)
{
    public async Task<PipelineContext> RunAsync(
        ContentRequest request,
        ResearchResult? prebuiltResearch = null,
        SceneContinuityContext? continuity = null)
    {
        var ctx = new PipelineContext
        {
            Request    = request,
            Research   = prebuiltResearch ?? ResearchResult.Empty,
            Continuity = continuity       ?? SceneContinuityContext.Empty,
        };

        var sw = Stopwatch.StartNew();
        logger.LogInformation("[ShortPipeline] starting | topic={Topic} | tone={Tone}",
            request.Topic, request.ContentTone);

        try
        {
            await Run("Intent",    async () => ctx.Intent = await intentAnalyzer.AnalyzeAsync(ctx));

            // Research: use pre-built context if available, otherwise skip for speed
            if (!string.IsNullOrWhiteSpace(ctx.Research.Context))
                logger.LogInformation("[ShortPipeline:Research] skipped — pre-built context provided ({Chars} chars)", ctx.Research.Context.Length);
            else
                logger.LogInformation("[ShortPipeline:Research] skipped — short video does not require research");

            await Run("Plan",      async () => ctx.Plan           = await scenePlanner.PlanAsync(ctx));
            await Run("Narration", async () => ctx.NarratedScenes = await narrationWriter.WriteAsync(ctx));
            await Run("Visual",    async () => ctx.DirectedScenes = await visualDirector.DirectAsync(ctx));
            PipelineStageRunner.RunSync("SceneAccuracy", () => finalizationStage.RunSceneAccuracy(ctx), logger, critical: false);
            PipelineStageRunner.RunSync("Assemble", () => finalizationStage.RunAssemble(ctx), logger);

            logger.LogInformation(
                "[ShortPipeline] done in {Ms}ms | {Scenes} scenes",
                sw.ElapsedMilliseconds, ctx.FinalContent?.SceneBreakdown.Count);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "[ShortPipeline] critical stage failed after {Ms}ms | topic={Topic}",
                sw.ElapsedMilliseconds, request.Topic);
            throw new InvalidOperationException(
                $"Short video pipeline failed for topic '{request.Topic}': {ex.Message}", ex);
        }

        return ctx;
    }

    private Task Run(string name, Func<Task> stage) =>
        PipelineStageRunner.RunAsync(name, stage, logger, critical: true);
}
