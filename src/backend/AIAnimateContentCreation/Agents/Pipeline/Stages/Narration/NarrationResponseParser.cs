using System.Text.Json.Nodes;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;

/// <summary>
/// Default narration response parser and expansion gate rules.
/// </summary>
public sealed class NarrationResponseParser : INarrationResponseParser
{
    public List<NarratedScene> ParseNarratedScenes(string json, ScenePlan plan)
    {
        try
        {
            var root = JsonNode.Parse(json);
            var arr = root?["scenes"]?.AsArray()
                      ?? throw new InvalidOperationException("Missing 'scenes' array in narration response.");

            var parsed = arr.Select(node =>
            {
                var num = node?["scene_number"]?.GetValue<int>() ?? 0;
                var role = node?["role"]?.GetValue<string>() ?? string.Empty;
                var narr = node?["narration"]?.GetValue<string>() ?? string.Empty;
                var viz = node?["visual_description"]?.GetValue<string>() ?? string.Empty;
                var imagePrompt = node?["image_prompt"]?.GetValue<string>() ?? string.Empty;
                var displayText = node?["scene_display_text"]?.GetValue<string>() ?? string.Empty;

                var planned = plan.Scenes.FirstOrDefault(s => s.SceneNumber == num);

                return new NarratedScene(
                    SceneNumber: num,
                    Role: string.IsNullOrWhiteSpace(role) ? planned?.Role ?? "Concept" : role,
                    CoreIdea: planned?.CoreIdea ?? string.Empty,
                    Narration: narr,
                    VisualDescription: viz,
                    PacingHint: planned?.PacingHint ?? "medium",
                    ImagePrompt: imagePrompt,
                    SceneDisplayText: displayText
                );
            }).OrderBy(s => s.SceneNumber).ToList();

            return NormalizeToPlan(parsed, plan);
        }
        catch
        {
            return plan.Scenes.Select(s => BuildFallbackScene(s)).ToList();
        }
    }

    private static List<NarratedScene> NormalizeToPlan(List<NarratedScene> parsed, ScenePlan plan)
    {
        var byNumber = parsed
            .Where(s => s.SceneNumber > 0)
            .GroupBy(s => s.SceneNumber)
            .ToDictionary(g => g.Key, g => g.First());

        return plan.Scenes.Select(planned =>
        {
            if (!byNumber.TryGetValue(planned.SceneNumber, out var scene))
                return BuildFallbackScene(planned);

            var narration = TrimToWordLimit(scene.Narration, Math.Max(12, (int)Math.Ceiling(planned.TargetWordCount * 1.15)));
            var displayText = string.IsNullOrWhiteSpace(scene.SceneDisplayText)
                ? BuildDisplayText(planned.CoreIdea, narration)
                : TrimDisplayText(scene.SceneDisplayText, 7);
            return scene with
            {
                SceneNumber = planned.SceneNumber,
                Role = planned.Role,
                CoreIdea = planned.CoreIdea,
                PacingHint = planned.PacingHint,
                Narration = string.IsNullOrWhiteSpace(narration) ? BuildFallbackScene(planned).Narration : narration,
                SceneDisplayText = displayText
            };
        }).ToList();
    }

    private static NarratedScene BuildFallbackScene(PlannedScene s) =>
        new(
                SceneNumber: s.SceneNumber,
                Role: s.Role,
                CoreIdea: s.CoreIdea,
                Narration: $"Narration for {s.Role} scene about {s.CoreIdea}",
                VisualDescription: string.Empty,
                PacingHint: s.PacingHint,
                ImagePrompt: string.Empty);

    private static string TrimToWordLimit(string text, int maxWords)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= maxWords) return text;

        var trimmed = string.Join(' ', words.Take(maxWords)).Trim();
        return trimmed.TrimEnd(',', ';', ':') + ".";
    }

    private static string BuildDisplayText(string coreIdea, string narration)
    {
        var source = !string.IsNullOrWhiteSpace(coreIdea) ? coreIdea : narration;
        if (string.IsNullOrWhiteSpace(source)) return string.Empty;

        source = source
            .Replace("The viewer learns:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim(' ', '.', ',', ':', ';');

        var words = source.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('.', ',', ':', ';', '!', '?', '"'))
            .Where(w => w.Length > 0)
            .Take(7);

        return string.Join(' ', words);
    }

    private static string TrimDisplayText(string text, int maxWords)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('.', ',', ':', ';', '!', '?', '"'))
            .Where(w => w.Length > 0)
            .Take(maxWords);

        return string.Join(' ', words);
    }

    public bool NeedsLongFormExpansion(PipelineContext ctx, List<NarratedScene> scenes)
    {
        if (ctx.Intent?.TargetDurationSecs < 300 || ctx.Plan is null || scenes.Count == 0)
            return false;

        var plannedScenes = ctx.Plan.Scenes.ToDictionary(s => s.SceneNumber);
        var actualWords = 0;
        var targetWords = 0;
        var underfilledScenes = 0;

        foreach (var scene in scenes)
        {
            actualWords += WordCount(scene.Narration);

            if (!plannedScenes.TryGetValue(scene.SceneNumber, out var planned))
                continue;

            targetWords += planned.TargetWordCount;

            if (!scene.Role.Equals("CTA", StringComparison.OrdinalIgnoreCase) &&
                WordCount(scene.Narration) < (int)(planned.TargetWordCount * 0.65))
            {
                underfilledScenes++;
            }
        }

        if (targetWords == 0)
            return false;

        var coverage = actualWords / (double)targetWords;
        return coverage < 0.72 || underfilledScenes >= Math.Max(2, scenes.Count / 3);
    }

    public int WordCount(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
}
