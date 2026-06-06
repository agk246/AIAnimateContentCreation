using AIAnimateContentCreation.Agents.Pipeline.Internal;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Performs shared finalization work: semantic scene checks and content assembly.
/// </summary>
public sealed class PipelineFinalizationStage(SceneAccuracyCheckService sceneAccuracyChecker) : IPipelineFinalizationStage
{
    public void RunSceneAccuracy(PipelineContext ctx)
    {
        ctx.SceneAccuracyChecks = sceneAccuracyChecker.Validate(ctx);
        var failed = ctx.SceneAccuracyChecks.Count(c => !c.IsAccurate);
        ctx.Log("SceneAccuracy", failed == 0
            ? "all scenes semantically aligned"
            : $"{failed} scene(s) need accuracy fixes");
    }

    public void RunAssemble(PipelineContext ctx)
    {
        ctx.FinalContent = PipelineAssembler.Assemble(ctx);
        ctx.Log("Assemble", $"assembled {ctx.FinalContent.SceneBreakdown.Count} scenes");
    }
}
