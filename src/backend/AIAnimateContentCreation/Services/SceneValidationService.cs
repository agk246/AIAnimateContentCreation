using System.Text.RegularExpressions;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Pre-render scene validation layer.
/// Runs a set of fast, deterministic rules against every scene in a
/// <see cref="ContentResponse"/> and returns structured warnings.
///
/// Rules enforced:
///   NARRATION_TOO_SHORT     — narration under 15 words
///   NARRATION_TOO_LONG      — narration over 120 words
///   DUPLICATE_SENTENCE_OPEN — two or more sentences begin with the same word
///   TTS_UNSAFE_CHARS        — symbols that break TTS (&amp;, #, %, raw digits mid-sentence)
///   FORBIDDEN_PHRASE        — banned filler phrases from the narration rules
///   DIAGRAM_MISSING_CODE    — diagram_type set but diagram_code null/empty
///   DIAGRAM_INVALID_JSON    — diagram_code present but not valid JSON (for JSON-typed diagrams)
///   NO_VISUAL_DESCRIPTION   — visual_description is empty
///   ROLE_NARRATION_MISMATCH — CTA scene has too many words / Hook is empty
///   NO_CTA                  — last scene is not a CTA role
///   MISSING_STOCK_QUERY     — stock_search_query empty on a non-diagram scene
///   DUPLICATE_SCENE_CONTENT — two scenes share the same role+narration+visual signature
/// </summary>
public class SceneValidationService(ILogger<SceneValidationService> logger)
{
    // ── Pre-compiled patterns ─────────────────────────────────────────────────

    private static readonly Regex TtsUnsafeRx = new(
        @"[#%&]|\b\d{2,}\b",          // #, %, &, or any standalone number >= 2 digits
        RegexOptions.Compiled);

    // Pivot connectors that signal a second idea is being introduced
    private static readonly Regex KnowledgePivotRx = new(
        @"\b(additionally|furthermore|moreover|also|on top of that|another|second(ly)?|not only|besides|in addition)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] ForbiddenPhrases =
    [
        "in today's world", "have you ever wondered", "it is important to note",
        "in conclusion", "dive into", "let's get started", "without further ado",
        "at the end of the day", "needless to say", "as we all know",
        "stay tuned", "smash that", "hit the bell", "like and subscribe",
        "don't forget to", "check out my channel",
    ];

    private static readonly HashSet<string> JsonDiagramTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "infographic-steps", "infographic-vs", "bar", "architecture",
    };

    private static readonly HashSet<string> KnownRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Hook", "Problem", "Real Story", "Concept", "Analogy", "Deep Dive",
        "Mechanics", "Mistakes", "Examples", "Impact", "What's Next",
        "Takeaways", "Next Step", "CTA",
    };

    private static readonly HashSet<string> AbstractPromptWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "concept", "abstract", "metaphor", "vibe", "mood", "essence", "idea", "symbolic"
    };

    private static readonly HashSet<string> ConcreteVisualWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "developer","code","editor","json","api","server","datacenter","database","monitor","laptop",
        "whiteboard","classroom","meeting","office","phone","screen","keyboard","terminal","cloud"
    };

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Rules enforced:
    ///   NARRATION_TOO_SHORT       — narration under 15 words
    ///   NARRATION_TOO_LONG        — narration over 120 words
    ///   DUPLICATE_SENTENCE_OPEN   — two or more sentences begin with the same word
    ///   TTS_UNSAFE_CHARS          — symbols that break TTS (&amp;, #, %, raw digits mid-sentence)
    ///   FORBIDDEN_PHRASE          — banned filler phrases from the narration rules
    ///   DIAGRAM_MISSING_CODE      — diagram_type set but diagram_code null/empty
    ///   DIAGRAM_INVALID_JSON      — diagram_code present but not valid JSON (for JSON-typed diagrams)
    ///   NO_VISUAL_DESCRIPTION     — visual_description is empty
    ///   ROLE_NARRATION_MISMATCH   — CTA scene has too many words / Hook is empty
    ///   NO_CTA                    — last scene is not a CTA role
    ///   MISSING_STOCK_QUERY       — stock_search_query empty on a non-diagram scene
    ///   KNOWLEDGE_COMPRESSION     — scene narration contains multiple pivot words suggesting two ideas
    /// </summary>
    public List<SceneValidationWarning> Validate(ContentResponse content)
    {
        var warnings = new List<SceneValidationWarning>();
        var scenes   = content.SceneBreakdown;

        if (scenes.Count == 0)
        {
            logger.LogWarning("[Validation] No scenes generated.");
            return warnings;
        }

        for (int i = 0; i < scenes.Count; i++)
        {
            var scene = scenes[i];

            ValidateNarrationLength(scene, i, warnings);
            ValidateDuplicateSentenceOpenings(scene, i, warnings);
            ValidateTtsChars(scene, i, warnings);
            ValidateForbiddenPhrases(scene, i, warnings);
            ValidateDiagram(scene, i, warnings);
            ValidateVisualDescription(scene, i, warnings);
            ValidateVisualIntent(scene, i, warnings);
            ValidateRoleNarrationFit(scene, i, warnings);
            ValidateStockQuery(scene, i, warnings);
            ValidateStockQueryConcrete(scene, i, warnings);
            ValidateAiPromptAbstraction(scene, i, warnings);
            ValidateKnowledgeCompression(scene, i, warnings);
        }

        ValidateCtaExists(scenes, warnings);
        ValidateDuplicateSceneContent(scenes, warnings);

        if (warnings.Count > 0)
            logger.LogWarning("[Validation] {Count} warning(s) across {Scenes} scenes.",
                warnings.Count, scenes.Count);
        else
            logger.LogInformation("[Validation] All {Scenes} scenes passed.", scenes.Count);

        return warnings;
    }

    // ── Individual rules ──────────────────────────────────────────────────────

    private static void ValidateNarrationLength(Scene scene, int i, List<SceneValidationWarning> w)
    {
        var words = WordCount(scene.Narration);

        if (words < 15 && !string.Equals(scene.Role, "CTA", StringComparison.OrdinalIgnoreCase))
            w.Add(new(i, "NARRATION_TOO_SHORT",
                $"Scene {i + 1} ({scene.Role}): {words} words — minimum is 15."));

        if (words > 120)
            w.Add(new(i, "NARRATION_TOO_LONG",
                $"Scene {i + 1} ({scene.Role}): {words} words — maximum is 120."));
    }

    private static void ValidateDuplicateSentenceOpenings(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.IsNullOrWhiteSpace(scene.Narration)) return;

        var sentences = scene.Narration
            .Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        var firstWords = sentences
            .Select(s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant())
            .Where(fw => fw != null)
            .ToList();

        var dupes = firstWords
            .GroupBy(fw => fw)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key!)
            .ToList();

        if (dupes.Count > 0)
            w.Add(new(i, "DUPLICATE_SENTENCE_OPEN",
                $"Scene {i + 1} ({scene.Role}): sentences start with the same word: {string.Join(", ", dupes.Select(d => $"\"{d}\""))}."));
    }

    private static void ValidateTtsChars(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.IsNullOrWhiteSpace(scene.Narration)) return;

        var matches = TtsUnsafeRx.Matches(scene.Narration);
        if (matches.Count > 0)
        {
            var found = matches.Select(m => $"\"{m.Value}\"").Distinct().Take(5);
            w.Add(new(i, "TTS_UNSAFE_CHARS",
                $"Scene {i + 1} ({scene.Role}): TTS-unsafe characters found: {string.Join(", ", found)}."));
        }
    }

    private static void ValidateForbiddenPhrases(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.IsNullOrWhiteSpace(scene.Narration)) return;

        var lower = scene.Narration.ToLowerInvariant();
        var hits  = ForbiddenPhrases.Where(p => lower.Contains(p)).ToList();

        if (hits.Count > 0)
            w.Add(new(i, "FORBIDDEN_PHRASE",
                $"Scene {i + 1} ({scene.Role}): forbidden phrase(s): {string.Join(", ", hits.Select(h => $"\"{h}\""))}."));
    }

    private static void ValidateDiagram(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.IsNullOrWhiteSpace(scene.DiagramType)) return;

        if (string.IsNullOrWhiteSpace(scene.DiagramCode))
        {
            w.Add(new(i, "DIAGRAM_MISSING_CODE",
                $"Scene {i + 1} ({scene.Role}): diagram_type=\"{scene.DiagramType}\" but diagram_code is empty."));
            return;
        }

        // Only validate JSON for diagram types that produce JSON payloads (not mermaid-flow)
        if (!JsonDiagramTypes.Contains(scene.DiagramType)) return;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(scene.DiagramCode);
            _ = doc.RootElement; // trigger parse
        }
        catch (System.Text.Json.JsonException ex)
        {
            w.Add(new(i, "DIAGRAM_INVALID_JSON",
                $"Scene {i + 1} ({scene.Role}): diagram_code is not valid JSON — {ex.Message[..Math.Min(80, ex.Message.Length)]}."));
        }
    }

    private static void ValidateVisualDescription(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.IsNullOrWhiteSpace(scene.VisualDescription))
            w.Add(new(i, "NO_VISUAL_DESCRIPTION",
                $"Scene {i + 1} ({scene.Role}): visual_description is empty."));
    }

    private static void ValidateRoleNarrationFit(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.Equals(scene.Role, "CTA", StringComparison.OrdinalIgnoreCase))
        {
            var words = WordCount(scene.Narration);
            if (words > 30)
                w.Add(new(i, "ROLE_NARRATION_MISMATCH",
                    $"Scene {i + 1} (CTA): {words} words — CTA should be 15-20 words."));
        }
        else if (string.Equals(scene.Role, "Hook", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(scene.Narration))
                w.Add(new(i, "ROLE_NARRATION_MISMATCH",
                    $"Scene {i + 1} (Hook): narration is empty — Hook must stop the scroll."));
        }
    }

    private static void ValidateVisualIntent(Scene scene, int i, List<SceneValidationWarning> w)
    {
        var intent = string.IsNullOrWhiteSpace(scene.VisualIntent) ? scene.VisualDescription : scene.VisualIntent;
        if (string.IsNullOrWhiteSpace(intent))
        {
            w.Add(new(i, "NO_VISUAL_INTENT",
                $"Scene {i + 1} ({scene.Role}): visual_intent is empty."));
            return;
        }

        if (string.IsNullOrWhiteSpace(scene.Narration)) return;
        var overlap = OverlapScore(scene.Narration, intent);
        if (overlap < 0.08)
        {
            w.Add(new(i, "VISUAL_INTENT_MISMATCH",
                $"Scene {i + 1} ({scene.Role}): visual_intent appears weakly aligned to narration."));
        }
    }

    private static void ValidateStockQuery(Scene scene, int i, List<SceneValidationWarning> w)
    {
        // Diagram scenes don't need a stock query — they render locally
        if (!string.IsNullOrWhiteSpace(scene.DiagramType)) return;

        if (string.IsNullOrWhiteSpace(scene.StockSearchQuery) && string.IsNullOrWhiteSpace(scene.AiImagePrompt))
            w.Add(new(i, "MISSING_STOCK_QUERY",
                $"Scene {i + 1} ({scene.Role}): both stock_search_query and ai_image_prompt are empty."));
    }

    private static void ValidateStockQueryConcrete(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (!string.IsNullOrWhiteSpace(scene.DiagramType)) return;
        if (string.IsNullOrWhiteSpace(scene.StockSearchQuery)) return;

        var queryWords = Tokenize(scene.StockSearchQuery);
        if (queryWords.Count == 0) return;
        var concreteHits = queryWords.Count(wd => ConcreteVisualWords.Contains(wd));
        if (concreteHits == 0)
        {
            w.Add(new(i, "STOCK_QUERY_TOO_ABSTRACT",
                $"Scene {i + 1} ({scene.Role}): stock_search_query lacks concrete visual objects."));
        }
    }

    private static void ValidateAiPromptAbstraction(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.IsNullOrWhiteSpace(scene.AiImagePrompt)) return;
        var promptWords = Tokenize(scene.AiImagePrompt);
        var abstractHits = promptWords.Count(wd => AbstractPromptWords.Contains(wd));
        var concreteHits = promptWords.Count(wd => ConcreteVisualWords.Contains(wd));
        if (abstractHits >= 2 && concreteHits == 0)
        {
            w.Add(new(i, "AI_PROMPT_TOO_ABSTRACT",
                $"Scene {i + 1} ({scene.Role}): ai_image_prompt is abstract and may generate weak visuals."));
        }
    }

    private static void ValidateCtaExists(List<Scene> scenes, List<SceneValidationWarning> w)
    {
        var last = scenes[^1];
        if (!string.Equals(last.Role, "CTA", StringComparison.OrdinalIgnoreCase))
            w.Add(new(scenes.Count - 1, "NO_CTA",
                $"Last scene (scene {scenes.Count}) has role \"{last.Role}\" — expected \"CTA\"."));
    }

    private static void ValidateDuplicateSceneContent(List<Scene> scenes, List<SceneValidationWarning> w)
    {
        static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var lower = text.ToLowerInvariant();
            var chars = lower.Where(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c)).ToArray();
            return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < scenes.Count; i++)
        {
            var scene = scenes[i];
            var signature = string.Join("|",
                Normalize(scene.Role),
                Normalize(scene.Narration),
                Normalize(scene.VisualDescription));

            if (seen.TryGetValue(signature, out var firstIdx))
            {
                w.Add(new(i, "DUPLICATE_SCENE_CONTENT",
                    $"Scene {i + 1} duplicates scene {firstIdx + 1} content; consider regenerating this scene."));
            }
            else
            {
                seen[signature] = i;
            }
        }
    }

    private static void ValidateKnowledgeCompression(Scene scene, int i, List<SceneValidationWarning> w)
    {
        if (string.IsNullOrWhiteSpace(scene.Narration)) return;

        // Skip roles that legitimately summarise multiple points
        if (scene.Role is "Takeaways" or "CTA") return;

        var matches = KnowledgePivotRx.Matches(scene.Narration);
        if (matches.Count >= 2)
        {
            var pivots = matches.Select(m => m.Value.ToLowerInvariant()).Distinct();
            w.Add(new(i, "KNOWLEDGE_COMPRESSION",
                $"Scene {i + 1} ({scene.Role}): may contain more than one idea " +
                $"(pivot words found: {string.Join(", ", pivots)}). " +
                "Each scene should teach ONE core idea only."));
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static int WordCount(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static HashSet<string> Tokenize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return text
            .Split([' ', ',', '.', ':', ';', '!', '?', '(', ')', '-', '/', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().ToLowerInvariant())
            .Where(t => t.Length > 2)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static double OverlapScore(string a, string b)
    {
        var ta = Tokenize(a);
        var tb = Tokenize(b);
        if (ta.Count == 0 || tb.Count == 0) return 0;
        var overlap = ta.Intersect(tb, StringComparer.OrdinalIgnoreCase).Count();
        return overlap / (double)Math.Max(ta.Count, tb.Count);
    }
}
