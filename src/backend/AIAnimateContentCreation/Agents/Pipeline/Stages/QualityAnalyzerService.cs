using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Stage 9 — Quality Analyzer.
/// Scores the final <see cref="ContentResponse"/> across four dimensions:
/// Narration, Structure, Visuals, and Knowledge Compression.
///
/// Deterministic — no LLM call. Returns a <see cref="QualityReport"/> with a
/// 0–100 score, flagged issues, and highlighted strengths.
/// PassesThreshold = score >= 70.
/// </summary>
public class QualityAnalyzerService(ILogger<QualityAnalyzerService> logger)
{
    private static readonly string[] RequiredNewsRoles =
    [
        "Hook",
        "What Happened",
        "Key Facts",
        "Why It Matters",
        "Potential Impact",
        "Concerns / Limitations",
        "CTA",
    ];

    private static readonly string[] ForbiddenPhrases =
    [
        "in today's world", "have you ever wondered", "it is important to note",
        "in conclusion", "dive into", "let's get started", "without further ado",
    ];

    private static readonly System.Text.RegularExpressions.Regex PivotRx = new(
        @"\b(additionally|furthermore|moreover|also|besides|in addition)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase |
        System.Text.RegularExpressions.RegexOptions.Compiled);

    public Task<QualityReport> AnalyzeAsync(PipelineContext ctx)
    {
        var content = ctx.FinalContent;
        if (content is null)
        {
            ctx.Log("QualityAnalyzer", "skipped — no content generated");
            return Task.FromResult(new QualityReport(0, ["No content to analyze"], [], false));
        }

        var issues     = new List<string>();
        var highlights = new List<string>();
        int score      = 100;

        // ── Structure (25 pts) ─────────────────────────────────────────────────
        var scenes = content.SceneBreakdown;

        if (scenes.Count == 0)
        {
            issues.Add("STRUCTURE: no scenes generated");
            score -= 25;
        }
        else
        {
            if (!scenes[0].Role.Equals("Hook", StringComparison.OrdinalIgnoreCase))
            { issues.Add("STRUCTURE: first scene is not a Hook"); score -= 8; }

            if (!scenes[^1].Role.Equals("CTA", StringComparison.OrdinalIgnoreCase))
            { issues.Add("STRUCTURE: last scene is not a CTA"); score -= 8; }

            if (ctx.Intent?.Category == TopicCategory.News)
            {
                var missingNewsRoles = RequiredNewsRoles
                    .Where(required => !scenes.Any(s => s.Role.Equals(required, StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                if (missingNewsRoles.Count > 0)
                {
                    issues.Add($"STRUCTURE: news template missing required sections: {string.Join(", ", missingNewsRoles)}");
                    score -= missingNewsRoles.Count * 6;
                }

                var roleIndexMap = scenes
                    .Select((scene, idx) => new { scene.Role, idx })
                    .GroupBy(x => x.Role, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Min(x => x.idx), StringComparer.OrdinalIgnoreCase);

                var orderedPresent = RequiredNewsRoles
                    .Where(roleIndexMap.ContainsKey)
                    .ToList();

                bool outOfOrder = false;
                for (int i = 1; i < orderedPresent.Count; i++)
                {
                    if (roleIndexMap[orderedPresent[i]] < roleIndexMap[orderedPresent[i - 1]])
                    {
                        outOfOrder = true;
                        break;
                    }
                }

                if (outOfOrder)
                {
                    issues.Add("STRUCTURE: news sections are out of order; expected Hook -> What Happened -> Key Facts -> Why It Matters -> Potential Impact -> Concerns / Limitations -> CTA");
                    score -= 10;
                }

                if (missingNewsRoles.Count == 0 && !outOfOrder)
                    highlights.Add("STRUCTURE: news template complete and in required order");
            }

            if (scenes.Count >= 5)
                highlights.Add($"STRUCTURE: solid {scenes.Count}-scene arc");
        }

        // ── Narration quality (35 pts) ─────────────────────────────────────────
        int forbiddenCount = 0;
        int shortCount     = 0;
        int longCount      = 0;
        int underTargetCount = 0;
        var plannedByScene = ctx.Plan?.Scenes.ToDictionary(s => s.SceneNumber, s => s);
        var isLongExplainer = ctx.Intent?.TargetDurationSecs >= 300;

        foreach (var scene in scenes)
        {
            var words = WordCount(scene.Narration);

            if (scene.Role.Equals("CTA", StringComparison.OrdinalIgnoreCase))
            {
                if (words > 25) { issues.Add($"NARRATION: CTA scene {scene.SceneNumber} is too long ({words}w)"); score -= 3; }
            }
            else
            {
                if (words < 15) { shortCount++; score -= 3; }
                if (words > 120) { longCount++; score -= 3; }
            }

            if (isLongExplainer == true &&
                !scene.Role.Equals("CTA", StringComparison.OrdinalIgnoreCase) &&
                plannedByScene is not null &&
                plannedByScene.TryGetValue(scene.SceneNumber, out var planned) &&
                words < (int)(planned.TargetWordCount * 0.65))
            {
                underTargetCount++;
                score -= 4;
            }

            foreach (var phrase in ForbiddenPhrases)
            {
                if (scene.Narration.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                { forbiddenCount++; score -= 2; }
            }
        }

        if (forbiddenCount > 0)
            issues.Add($"NARRATION: {forbiddenCount} forbidden phrase(s) detected");
        if (shortCount > 0)
            issues.Add($"NARRATION: {shortCount} scene(s) with under 15 words");
        if (longCount > 0)
            issues.Add($"NARRATION: {longCount} scene(s) with over 120 words");
        if (underTargetCount > 0)
            issues.Add($"NARRATION: {underTargetCount} long-form scene(s) significantly under target length");
        if (forbiddenCount == 0 && shortCount == 0 && longCount == 0)
            highlights.Add("NARRATION: all scenes within word budget, no forbidden phrases");

        // ── Knowledge Compression (25 pts) ────────────────────────────────────
        int multiIdeaCount = 0;
        foreach (var scene in scenes)
        {
            if (scene.Role is "Takeaways" or "CTA") continue;
            if (PivotRx.Matches(scene.Narration).Count >= 2)
            {
                multiIdeaCount++;
                score -= 4;
            }
        }

        if (multiIdeaCount > 0)
            issues.Add($"COMPRESSION: {multiIdeaCount} scene(s) may contain more than one idea");
        else
            highlights.Add("COMPRESSION: every scene is single-idea focused");

        // ── Visuals (15 pts) ───────────────────────────────────────────────────
        int missingVisuals = scenes.Count(s =>
            string.IsNullOrWhiteSpace(s.StockSearchQuery) &&
            string.IsNullOrWhiteSpace(s.AiImagePrompt) &&
            string.IsNullOrWhiteSpace(s.DiagramType));

        if (missingVisuals > 0)
        { issues.Add($"VISUALS: {missingVisuals} scene(s) have no visual strategy"); score -= missingVisuals * 2; }
        else
            highlights.Add("VISUALS: every scene has a visual strategy");

        score = Math.Clamp(score, 0, 100);
        var passes = score >= 70;

        logger.LogInformation(
            "[QualityAnalyzer] score={Score} pass={Pass} issues={Issues} highlights={Highlights}",
            score, passes, issues.Count, highlights.Count);

        ctx.Log("QualityAnalyzer", $"score={score}/100 pass={passes} issues={issues.Count}");

        return Task.FromResult(new QualityReport(score, issues, highlights, passes));
    }

    private static int WordCount(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0
        : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
}
