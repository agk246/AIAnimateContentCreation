using System.Text.RegularExpressions;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Strict content-to-scene accuracy reviewer.
/// Checks:
/// 1) narration vs original content
/// 2) invented unsupported facts
/// 3) missing important points
/// 4) visual_description vs narration
/// 5) image_prompt vs same idea
/// </summary>
public class SceneAccuracyCheckService(ILogger<SceneAccuracyCheckService> logger)
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","and","or","to","of","in","on","for","with","is","are","was","were","be","by",
        "this","that","it","as","at","from","into","about","your","you","we","our","their","they"
    };
    private static readonly string[] GenericVisualTerms =
    [
        "person", "people", "man", "woman", "team", "office", "desk", "laptop", "computer",
        "headphones", "headset", "camera", "meeting", "workspace", "studio", "generic",
        "background", "portrait", "stock", "smile", "typing"
    ];

    public List<SceneAccuracyCheck> Validate(PipelineContext ctx)
    {
        var checks = new List<SceneAccuracyCheck>();
        var planByScene = (ctx.Plan?.Scenes ?? []).ToDictionary(s => s.SceneNumber, s => s, EqualityComparer<int>.Default);
        var originalContent = BuildOriginalContent(ctx);
        var originalTokens = Tokenize(originalContent);

        foreach (var scene in ctx.DirectedScenes)
        {
            var coreIdea = planByScene.TryGetValue(scene.SceneNumber, out var planned)
                ? planned.CoreIdea
                : string.Empty;

            var issueParts = new List<string>();
            var fixParts = new List<string>();

            if (string.IsNullOrWhiteSpace(coreIdea))
            {
                issueParts.Add("Missing core idea mapping for this scene.");
                fixParts.Add("Ensure ScenePlanner produces a core idea for every scene number.");
            }

            if (string.IsNullOrWhiteSpace(scene.Narration))
            {
                issueParts.Add("Narration is empty.");
                fixParts.Add("Rewrite narration to explicitly explain the core idea in sentence one.");
            }

            if (string.IsNullOrWhiteSpace(scene.VisualDescription))
            {
                issueParts.Add("Visual description is empty.");
                fixParts.Add("Add concrete visual elements that directly represent the narration.");
            }

            var coreToNarrationOverlap = OverlapScore(coreIdea, scene.Narration);
            if (!string.IsNullOrWhiteSpace(coreIdea) && !string.IsNullOrWhiteSpace(scene.Narration) && coreToNarrationOverlap < 0.15)
            {
                issueParts.Add("Narration weakly matches the planned core idea.");
                fixParts.Add("Include the main entities/action from core idea in narration and remove side topics.");
            }

            var narrationToVisualOverlap = OverlapScore(scene.Narration, scene.VisualDescription);
            if (!string.IsNullOrWhiteSpace(scene.Narration) && !string.IsNullOrWhiteSpace(scene.VisualDescription) && narrationToVisualOverlap < 0.12)
            {
                issueParts.Add("Visual description does not clearly represent narration.");
                fixParts.Add("Describe the exact object, actor, and action named in narration.");
            }

            var narrationToImagePromptOverlap = OverlapScore(scene.Narration, scene.AiImagePrompt);
            if (!string.IsNullOrWhiteSpace(scene.Narration) && !string.IsNullOrWhiteSpace(scene.AiImagePrompt) && narrationToImagePromptOverlap < 0.10)
            {
                issueParts.Add("image_prompt does not represent the same idea as narration.");
                fixParts.Add("Align image_prompt keywords with the narration's main entity and action.");
            }

            var unsupportedFacts = FindUnsupportedClaims(scene.Narration, originalTokens);
            if (unsupportedFacts.Count > 0)
            {
                issueParts.Add($"Possible unsupported facts: {string.Join(", ", unsupportedFacts)}.");
                fixParts.Add("Remove unsupported claims or add those facts to source content before generation.");
            }

            var isNews = string.Equals(ctx.Intent?.NormalizedTone, "news", StringComparison.OrdinalIgnoreCase)
                      || ctx.Intent?.Category == TopicCategory.News;
            var isTutorial = !isNews && (string.Equals(ctx.Intent?.NormalizedTone, "educational", StringComparison.OrdinalIgnoreCase)
                      || ctx.Intent?.Category is TopicCategory.Educational or TopicCategory.HowTo or TopicCategory.Technical);
            if (isNews && !ContainsAny(scene.Narration, "source", "reported", "according to", "official", "statement"))
            {
                issueParts.Add("News narration is missing source framing.");
                fixParts.Add("Add source attribution phrase such as 'According to <source>...'.");
            }

            if (isTutorial && IsConceptHeavyRole(scene.Role))
            {
                var genericVisual = IsGenericVisual(scene.VisualDescription) || IsGenericVisual(scene.AiImagePrompt);
                var tutorialSpecificOverlap = OverlapScore(
                    $"{ctx.Request.Topic} {coreIdea} {string.Join(' ', ctx.Intent?.KeyEntities ?? [])}",
                    $"{scene.VisualDescription} {scene.AiImagePrompt}");

                if (genericVisual && tutorialSpecificOverlap < 0.20)
                {
                    issueParts.Add("Tutorial visual is too generic and does not reflect the teaching point.");
                    fixParts.Add("Use topic-specific entities, interfaces, components, and actions from narration/core idea; avoid generic person-at-desk imagery.");
                }
            }

            var issue = string.Join(" ", issueParts);
            var fix = string.Join(" ", fixParts);

            checks.Add(new SceneAccuracyCheck
            {
                SceneNumber = scene.SceneNumber,
                IsAccurate = issueParts.Count == 0,
                Issue = issue,
                SuggestedFix = fix
            });
        }

        var failed = checks.Count(c => !c.IsAccurate);
        logger.LogInformation("[SceneAccuracy] checked={Total} failed={Failed}", checks.Count, failed);
        return checks;
    }

    private static bool ContainsAny(string text, params string[] needles) =>
        needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    private static bool IsConceptHeavyRole(string role) =>
        role.Equals("Concept", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Mechanics", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Deep Dive", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Examples", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Impact", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Takeaways", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Problem", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Analogy", StringComparison.OrdinalIgnoreCase)
        || role.Equals("What Happened", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Key Facts", StringComparison.OrdinalIgnoreCase)
        || role.Equals("Why It Matters", StringComparison.OrdinalIgnoreCase);

    private static bool IsGenericVisual(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var lower = text.ToLowerInvariant();
        return GenericVisualTerms.Count(term => lower.Contains(term, StringComparison.Ordinal)) >= 2;
    }

    private static double OverlapScore(string left, string right)
    {
        var a = Tokenize(left);
        var b = Tokenize(right);
        if (a.Count == 0 || b.Count == 0) return 0;
        var overlap = a.Intersect(b, StringComparer.OrdinalIgnoreCase).Count();
        return overlap / (double)Math.Max(1, a.Count);
    }

    private static HashSet<string> Tokenize(string text)
    {
        var tokens = Regex.Matches(text.ToLowerInvariant(), "[a-z0-9][a-z0-9\\-]*")
            .Select(m => m.Value)
            .Where(t => t.Length > 2 && !StopWords.Contains(t));
        return new HashSet<string>(tokens, StringComparer.OrdinalIgnoreCase);
    }

    private static string BuildOriginalContent(PipelineContext ctx)
    {
        var parts = new List<string>
        {
            ctx.Request.Topic ?? string.Empty,
            ctx.Research.Context ?? string.Empty
        };

        if (ctx.Plan is { Scenes.Count: > 0 })
            parts.Add(string.Join(" ", ctx.Plan.Scenes.Select(s => $"{s.Role} {s.CoreIdea}")));

        return string.Join("\n", parts.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    private static List<string> FindUnsupportedClaims(string narration, HashSet<string> sourceTokens)
    {
        var suspect = new List<string>();
        var facts = Regex.Matches(narration, "\\b\\d+(?:\\.\\d+)?%?\\b|\\b\\d{4}\\b")
            .Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4);

        foreach (var fact in facts)
        {
            if (!sourceTokens.Contains(fact.ToLowerInvariant()))
                suspect.Add(fact);
        }

        return suspect;
    }
}
