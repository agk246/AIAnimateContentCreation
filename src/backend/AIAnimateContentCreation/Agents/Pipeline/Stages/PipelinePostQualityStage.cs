using AIAnimateContentCreation.Models.Pipeline;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Runs non-critical post-assembly validation and quality scoring.
/// </summary>
public sealed class PipelinePostQualityStage(
    SceneValidationService sceneValidator,
    QualityAnalyzerService qualityAnalyzer) : IPipelinePostQualityStage
{
    public void RunValidation(PipelineContext ctx)
    {
        if (ctx.FinalContent is null)
        {
            return;
        }

        ctx.ValidationWarnings = sceneValidator.Validate(ctx.FinalContent);
        ctx.Log("Validate", ctx.ValidationWarnings.Count == 0
            ? "all scenes passed"
            : $"{ctx.ValidationWarnings.Count} warning(s)");
    }

    public async Task RunQualityAsync(PipelineContext ctx)
    {
        ctx.Quality = await qualityAnalyzer.AnalyzeAsync(ctx);
    }
}
