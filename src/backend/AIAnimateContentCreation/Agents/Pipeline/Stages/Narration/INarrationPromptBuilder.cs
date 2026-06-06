using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;

/// <summary>
/// Builds narration prompts from pipeline context and scene plan.
/// </summary>
public interface INarrationPromptBuilder
{
    string BuildSystemPrompt(string tone, string language, string videoMode);
    string BuildUserMessage(PipelineContext ctx, string videoMode);
    string VideoModeLabel(int durationSecs);
}
