using System.Text;
using System.Text.Json;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;

/// <summary>
/// Builds narration prompts by loading external prompt templates and injecting runtime values.
/// </summary>
public sealed class NarrationPromptBuilder(NarrationPromptTemplateLoader templateLoader) : INarrationPromptBuilder
{
    public string VideoModeLabel(int durationSecs) =>
        durationSecs <= 90 ? "short-form" : durationSecs >= 300 ? "long-form" : "standard explainer";

    public string BuildSystemPrompt(string tone, string language, string videoMode)
    {
        var template = IsNewsTone(tone)
            ? templateLoader.Load("NEWS_SYSTEM_PROMPT.md")
            : templateLoader.Load("EDUCATION_SYSTEM_PROMPT.md");

        return template
            .Replace("{{VIDEO_MODE}}", videoMode, StringComparison.Ordinal)
            .Replace("{{LANGUAGE_INSTRUCTION}}", LanguageInstruction(language), StringComparison.Ordinal);
    }

    public string BuildUserMessage(PipelineContext ctx, string videoMode)
    {
        var intent = ctx.Intent!;
        var plan = ctx.Plan!;
        var template = templateLoader.Load("USER_PROMPT_TEMPLATE.md");
        var targetSceneCount = plan.Scenes.Count;
        var totalTargetWords = plan.Scenes.Sum(s => s.TargetWordCount);
        var maxTotalWords = (int)Math.Ceiling(totalTargetWords * 1.12);

        var continuityBlock = BuildContinuityBlock(ctx.Continuity);
        var researchLimit = intent.TargetDurationSecs >= 300 ? 4000 : 3000;
        var researchSnippet = string.IsNullOrWhiteSpace(ctx.Research.Context)
            ? string.Empty
            : $"\nRESEARCH CONTEXT (use to enrich narration - do not quote directly):\n{ctx.Research.Context[..Math.Min(researchLimit, ctx.Research.Context.Length)]}\n";

        var scenePlan = plan.Scenes.Select((s, index) =>
        {
            var previous = index > 0 ? plan.Scenes[index - 1] : null;
            var next = index < plan.Scenes.Count - 1 ? plan.Scenes[index + 1] : null;
            return new
            {
                scene_number = s.SceneNumber,
                role = s.Role,
                core_idea = s.CoreIdea,
                target_word_count = s.TargetWordCount,
                pacing = s.PacingHint,
                previous_scene_role = previous?.Role ?? "None",
                previous_scene_memory = previous is null
                    ? "Open strong and establish the topic stakes."
                    : $"The previous scene established: {previous.CoreIdea}",
                next_scene_role = next?.Role ?? "End",
                handoff_goal = next is null
                    ? "Land the final takeaway cleanly."
                    : $"End this scene in a way that naturally leads into: {next.CoreIdea}"
            };
        });

        return template
            .Replace("{{CONTINUITY_BLOCK}}", continuityBlock, StringComparison.Ordinal)
            .Replace("{{RESEARCH_SNIPPET}}", researchSnippet, StringComparison.Ordinal)
            .Replace("{{TOPIC}}", intent.Topic, StringComparison.Ordinal)
            .Replace("{{TONE}}", intent.NormalizedTone, StringComparison.Ordinal)
            .Replace("{{VIDEO_MODE}}", videoMode, StringComparison.Ordinal)
            .Replace("{{TARGET_DURATION_SECS}}", intent.TargetDurationSecs.ToString(), StringComparison.Ordinal)
            .Replace("{{TARGET_SCENE_COUNT}}", targetSceneCount.ToString(), StringComparison.Ordinal)
            .Replace("{{TOTAL_TARGET_WORDS}}", totalTargetWords.ToString(), StringComparison.Ordinal)
            .Replace("{{MAX_TOTAL_WORDS}}", maxTotalWords.ToString(), StringComparison.Ordinal)
            .Replace("{{SCENE_PLAN_JSON}}", JsonSerializer.Serialize(scenePlan), StringComparison.Ordinal);
    }

    private static bool IsNewsTone(string tone) => tone.Equals("news", StringComparison.OrdinalIgnoreCase);

    private static string LanguageInstruction(string language) => language.ToLowerInvariant() switch
    {
        "telugu" => "LANGUAGE: Write narration in Telugu.",
        "mixed-english-telugu" => "LANGUAGE: Write narration in Telugu + English mixed style.",
        "hindi" => "LANGUAGE: Write narration in Hindi.",
        "tamil" => "LANGUAGE: Write narration in Tamil.",
        _ => string.Empty
    };

    private static string BuildContinuityBlock(SceneContinuityContext ctx)
    {
        if (ctx.IsEmpty) return string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine("CONTINUITY:");
        if (!string.IsNullOrWhiteSpace(ctx.PreviousSceneSummary))
            sb.AppendLine($"Previous ending: \"{ctx.PreviousSceneSummary}\"");
        if (ctx.UsedMetaphors.Count > 0)
            sb.AppendLine($"Used metaphors: {string.Join(", ", ctx.UsedMetaphors.Take(5))}");
        if (ctx.UsedOpenings.Count > 0)
            sb.AppendLine($"Overused openers: {string.Join(", ", ctx.UsedOpenings.Take(10))}");
        sb.AppendLine();
        return sb.ToString();
    }
}
