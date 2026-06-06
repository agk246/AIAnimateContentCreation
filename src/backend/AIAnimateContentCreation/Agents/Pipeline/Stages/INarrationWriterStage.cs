using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Generates narrated scenes from the planned scene structure.
/// </summary>
public interface INarrationWriterStage
{
    Task<List<NarratedScene>> WriteAsync(PipelineContext ctx);
}
