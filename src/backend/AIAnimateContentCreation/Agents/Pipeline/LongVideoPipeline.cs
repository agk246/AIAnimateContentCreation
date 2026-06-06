using System.Diagnostics;
using AIAnimateContentCreation.Agents.Pipeline.Internal;
using AIAnimateContentCreation.Agents.Pipeline.Stages;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline;

/// <summary>
/// Long-form pipeline (Explainers / YouTube) with full research and non-critical post checks.
/// </summary>
public sealed class LongVideoPipeline(
    IntentAnalyzerService intentAnalyzer,
    IPipelineResearchStage researchStage,
    IScenePlannerStage scenePlanner,
    INarrationWriterStage narrationWriter,
    IVisualDirectorStage visualDirector,
    IPipelineFinalizationStage finalizationStage,
    IPipelinePostQualityStage postQualityStage,
    ILogger<LongVideoPipeline> logger)
{
    public async Task<PipelineContext> RunAsync(
        ContentRequest request,
        ResearchResult? prebuiltResearch = null,
        SceneContinuityContext? continuity = null)
    {
        var ctx = new PipelineContext
        {
            Request = request,
            Research = prebuiltResearch ?? ResearchResult.Empty,
            Continuity = continuity ?? SceneContinuityContext.Empty,
        };

        var sw = Stopwatch.StartNew();
        logger.LogInformation("[LongPipeline] starting | topic={Topic} | tone={Tone} | duration={Secs}s",
            request.Topic, request.ContentTone, request.TargetDurationSecs);

        try
        {
            await Run("Intent", async () => ctx.Intent = await intentAnalyzer.AnalyzeAsync(ctx));
            await Run("Research", async () => await researchStage.RunAsync(ctx));
            await Run("Plan", async () => ctx.Plan = await scenePlanner.PlanAsync(ctx));
            await Run("Narration", async () => ctx.NarratedScenes = await narrationWriter.WriteAsync(ctx));
            await Run("Visual", async () => ctx.DirectedScenes = await visualDirector.DirectAsync(ctx));

            PipelineStageRunner.RunSync("SceneAccuracy", () => finalizationStage.RunSceneAccuracy(ctx), logger, critical: false);
            PipelineStageRunner.RunSync("Assemble", () => finalizationStage.RunAssemble(ctx), logger);

            // Non-critical stages: failures are logged by stage runner and pipeline continues.
            PipelineStageRunner.RunSync("Validate", () => postQualityStage.RunValidation(ctx), logger, critical: false);
            await PipelineStageRunner.RunAsync("Quality", async () => await postQualityStage.RunQualityAsync(ctx), logger, critical: false);

            logger.LogInformation(
                "[LongPipeline] done in {Ms}ms | {Scenes} scenes | quality={Score}/100",
                sw.ElapsedMilliseconds,
                ctx.FinalContent?.SceneBreakdown.Count,
                ctx.Quality?.OverallScore);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "[LongPipeline] critical stage failed after {Ms}ms | topic={Topic}",
                sw.ElapsedMilliseconds, request.Topic);
            throw new InvalidOperationException(
                $"Long video pipeline failed for topic '{request.Topic}': {ex.Message}", ex);
        }

        return ctx;
    }

    private Task Run(string name, Func<Task> stage) =>
        PipelineStageRunner.RunAsync(name, stage, logger, critical: true);
}
