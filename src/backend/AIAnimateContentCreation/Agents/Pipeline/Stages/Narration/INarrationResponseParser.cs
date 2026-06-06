using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;

/// <summary>
/// Parses and validates narration-model responses.
/// </summary>
public interface INarrationResponseParser
{
    List<NarratedScene> ParseNarratedScenes(string json, ScenePlan plan);
    bool NeedsLongFormExpansion(PipelineContext ctx, List<NarratedScene> scenes);
    int WordCount(string? text);
}
