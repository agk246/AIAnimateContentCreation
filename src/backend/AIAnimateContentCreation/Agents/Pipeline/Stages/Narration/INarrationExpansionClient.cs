using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;

/// <summary>
/// Runs a second-pass long-form expansion when initial narration is underwritten.
/// </summary>
public interface INarrationExpansionClient
{
    Task<List<NarratedScene>> ExpandLongFormAsync(
        PipelineContext ctx,
        List<NarratedScene> scenes,
        string apiKey,
        string model,
        int maxTokens,
        string apiUrl);
}
