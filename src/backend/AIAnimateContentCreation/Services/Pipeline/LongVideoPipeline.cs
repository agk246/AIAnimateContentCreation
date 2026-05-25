using System.Diagnostics;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Services.Pipeline;

/// <summary>
/// Long-form pipeline (Explainers / YouTube — ≥ 3 min).
///
/// Stages: Intent → Research → Plan → Narration → Visual → Assemble → Validate → Quality
///
/// Research runs in full. Narration expansion pass fires automatically when scenes
/// are under-written (handled inside NarrationWriterService).
/// Validate and Quality are non-critical — failures log a warning and do not abort.
/// </summary>
public sealed class LongVideoPipeline(
    IntentAnalyzerService intentAnalyzer,
    ResearchAgentService researchAgent,
    ScenePlannerService scenePlanner,
    NarrationWriterService narrationWriter,
    VisualDirectorService visualDirector,
    SceneAccuracyCheckService sceneAccuracyChecker,
    SceneValidationService sceneValidator,
    QualityAnalyzerService qualityAnalyzer,
    ILogger<LongVideoPipeline> logger)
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
        logger.LogInformation("[LongPipeline] starting | topic={Topic} | tone={Tone} | duration={Secs}s",
            request.Topic, request.ContentTone, request.TargetDurationSecs);

        try
        {
            await Run("Intent",    async () => ctx.Intent          = await intentAnalyzer.AnalyzeAsync(ctx));
            await Run("Research",  async () => await RunResearchAsync(ctx));
            await Run("Plan",      async () => ctx.Plan            = await scenePlanner.PlanAsync(ctx));
            await Run("Narration", async () => ctx.NarratedScenes  = await narrationWriter.WriteAsync(ctx));
            await Run("Visual",    async () => ctx.DirectedScenes  = await visualDirector.DirectAsync(ctx));
            PipelineStageRunner.RunSync("SceneAccuracy", () =>
            {
                ctx.SceneAccuracyChecks = sceneAccuracyChecker.Validate(ctx);
                var failed = ctx.SceneAccuracyChecks.Count(c => !c.IsAccurate);
                ctx.Log("SceneAccuracy", failed == 0
                    ? "all scenes semantically aligned"
                    : $"{failed} scene(s) need accuracy fixes");
            }, logger, critical: false);

            PipelineStageRunner.RunSync("Assemble", () =>
            {
                ctx.FinalContent = PipelineAssembler.Assemble(ctx);
                ctx.Log("Assemble", $"assembled {ctx.FinalContent.SceneBreakdown.Count} scenes");
            }, logger);

            // Non-critical stages — failures log a warning but do not abort
            PipelineStageRunner.RunSync("Validate", () =>
            {
                if (ctx.FinalContent is null) return;
                ctx.ValidationWarnings = sceneValidator.Validate(ctx.FinalContent);
                ctx.Log("Validate", ctx.ValidationWarnings.Count == 0
                    ? "all scenes passed"
                    : $"{ctx.ValidationWarnings.Count} warning(s)");
            }, logger, critical: false);

            await PipelineStageRunner.RunAsync("Quality",
                async () => ctx.Quality = await qualityAnalyzer.AnalyzeAsync(ctx),
                logger, critical: false);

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

    // ── Research stage ────────────────────────────────────────────────────────

    private async Task RunResearchAsync(PipelineContext ctx)
    {
        if (!string.IsNullOrWhiteSpace(ctx.Research.Context))
        {
            ctx.Log("Research", $"skipped — pre-built context provided ({ctx.Research.Context.Length} chars)");
            return;
        }

        if (!ctx.Request.UseResearch)
        {
            ctx.Log("Research", "skipped — UseResearch=false");
            return;
        }

        ctx.Research = await researchAgent.ResearchAsync(ctx.Request.Topic);
        ctx.Log("Research", $"fetched {ctx.Research.FactCount} facts from {ctx.Research.Sources.Count} sources");
    }

    private Task Run(string name, Func<Task> stage) =>
        PipelineStageRunner.RunAsync(name, stage, logger, critical: true);
}
