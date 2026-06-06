using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Maps narrated scenes into render-ready visual directives.
/// </summary>
public interface IVisualDirectorStage
{
    Task<List<DirectedScene>> DirectAsync(PipelineContext ctx);
}
