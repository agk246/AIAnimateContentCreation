using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Stage 3 — Scene Planner.
/// Takes the intent and builds a concrete scene plan.
/// Every scene receives exactly ONE core idea (Knowledge Compression enforced here).
/// The plan is deterministic — no LLM call needed — using the role toolbox
/// and the intent's CoreConcepts list.
/// </summary>
public class ScenePlannerService(ILogger<ScenePlannerService> logger) : IScenePlannerStage
{
    // Role templates per category ─────────────────────────────────────────────
    // These are the MAXIMUM role sequences. TrimToTargetCount removes from the middle
    // when target < template length, and pads with concept-depth roles when target > length.

    private static readonly string[] TechnicalFlow =
    [
        "Hook", "Problem", "Concept", "Analogy", "Mechanics",
        "Deep Dive", "Architecture", "Examples", "Impact", "Takeaways",
        "What's Next", "Next Step", "CTA",
    ];

    private static readonly string[] EducationalFlow =
    [
        "Hook", "Problem", "Concept", "Analogy", "Deep Dive",
        "Mechanics", "Examples", "Impact", "Takeaways",
        "What's Next", "CTA",
    ];

    private static readonly string[] NewsFlow =
    [
        "Hook", "What Happened", "Key Facts", "Why It Matters",
        "Potential Impact", "Concerns / Limitations", "CTA",
    ];

    private static readonly string[] MotivationalFlow =
    [
        "Hook", "Real Story", "Problem", "Concept", "Analogy",
        "Impact", "Examples", "Takeaways", "Next Step", "CTA",
    ];

    private static readonly string[] HowToFlow =
    [
        "Hook", "Problem", "Concept", "Analogy", "Mechanics",
        "Deep Dive", "Examples", "Impact", "What's Next", "Next Step", "CTA",
    ];

    // Roles that can be repeated/expanded when target count exceeds template length
    private static readonly string[] ExpandableRoles =
    [
        "Deep Dive", "Examples", "Mechanics", "Concept", "Impact", "Takeaways",
    ];

    private static readonly Dictionary<string, int> RoleTargetWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hook"]         = 28,
        ["Problem"]      = 55,
        ["Real Story"]   = 75,
        ["Context"]      = 60,
        ["What Happened"] = 55,
        ["Key Facts"]    = 60,
        ["Why It Matters"] = 60,
        ["Concept"]      = 70,
        ["Analogy"]      = 70,
        ["Deep Dive"]    = 75,
        ["Architecture"] = 75,
        ["Mechanics"]    = 65,
        ["Mistakes"]     = 60,
        ["Examples"]     = 65,
        ["Impact"]       = 60,
        ["Potential Impact"] = 60,
        ["Concerns / Limitations"] = 55,
        ["What's Next"]  = 50,
        ["Takeaways"]    = 55,
        ["Next Step"]    = 35,
        ["CTA"]          = 20,
    };

    private static readonly Dictionary<string, string> RolePace = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hook"]         = "fast",
        ["Problem"]      = "medium",
        ["Real Story"]   = "slow",
        ["Context"]      = "medium",
        ["What Happened"] = "medium",
        ["Key Facts"]    = "medium",
        ["Why It Matters"] = "medium",
        ["Concept"]      = "medium",
        ["Analogy"]      = "slow",
        ["Deep Dive"]    = "medium",
        ["Architecture"] = "medium",
        ["Mechanics"]    = "medium",
        ["Mistakes"]     = "fast",
        ["Examples"]     = "medium",
        ["Impact"]       = "medium",
        ["Potential Impact"] = "medium",
        ["Concerns / Limitations"] = "slow",
        ["What's Next"]  = "medium",
        ["Takeaways"]    = "slow",
        ["Next Step"]    = "fast",
        ["CTA"]          = "fast",
    };

    // ── Public API ─────────────────────────────────────────────────────────────

    public Task<ScenePlan> PlanAsync(PipelineContext ctx)
    {
        var intent = ctx.Intent!;
        var userLockedSceneCount = ctx.Request.SceneCount > 0;
        var orderedImageConcepts = ExtractOrderedImageConcepts(ctx);

        if (ctx.OverviewDiagram.IsArchitectureDiagram && orderedImageConcepts.Length > 0)
        {
            var architecturePlan = BuildArchitectureImagePlan(intent, orderedImageConcepts, ctx.Request.VideoMode);
            ctx.Log("ScenePlanner",
                $"{architecturePlan.Scenes.Count} scenes planned from architecture image: {string.Join(" → ", architecturePlan.Scenes.Select(s => s.Role))}");
            return Task.FromResult(architecturePlan);
        }

        var baseFlow = SelectFlow(ctx, intent.Category, intent.ComplexityScore);

        // Supplement CoreConcepts with any explicitly enumerated items in the research/content context
        var allConcepts = MergeWithEnumeratedConcepts(intent.CoreConcepts, ctx.Research.Context);

        // Ensure there are enough concept slots for every item — expand scene list if needed
        var maxAutoScenes = MaxAutoScenesForDuration(intent.TargetDurationSecs, ctx.Request.VideoMode);
        var targetCount = userLockedSceneCount
            ? intent.RecommendedSceneCount
            : Math.Min(
                maxAutoScenes,
                Math.Max(intent.RecommendedSceneCount, allConcepts.Length + 2));
        var trimmed     = TrimToTargetCount(baseFlow, targetCount);
        if (!userLockedSceneCount && trimmed.Count < maxAutoScenes)
        {
            trimmed = EnsureConceptCoverage(trimmed, allConcepts);
            if (trimmed.Count > maxAutoScenes)
                trimmed = TrimToTargetCount(trimmed.ToArray(), maxAutoScenes);
        }

        var concepts = DistributeConcepts(trimmed, allConcepts);

        var scenes = trimmed.Select((role, i) => new PlannedScene(
            SceneNumber:    i + 1,
            Role:           role,
            CoreIdea:       concepts.GetValueOrDefault(i, BuildFallbackIdea(role, intent.Topic)),
            PacingHint:     RolePace.GetValueOrDefault(role, "medium"),
            TargetWordCount: ScaleWordCount(RoleTargetWords.GetValueOrDefault(role, 55), intent.TargetDurationSecs, trimmed.Count)
        )).ToList();
        scenes = EnsureUniqueCoreIdeas(scenes);

        var plan = new ScenePlan(
            Scenes:        scenes,
            StoryArc:      BuildStoryArc(scenes),
            NarrativeTheme: intent.NarrativeTheme
        );

        logger.LogInformation(
            "[ScenePlanner] topic={Topic} scenes={Count} arc={Arc}",
            intent.Topic, scenes.Count, plan.StoryArc);

        ctx.Log("ScenePlanner",
            $"{scenes.Count} scenes planned: {string.Join(" → ", scenes.Select(s => s.Role))}");

        return Task.FromResult(plan);
    }

    // ── Private helpers ────────────────────────────────────────────────────────

    private static string[] SelectFlow(PipelineContext ctx, TopicCategory cat, int complexity)
    {
        return cat switch
        {
            TopicCategory.Technical    => TechnicalFlow,
            TopicCategory.News         => NewsFlow,
            TopicCategory.Motivational => MotivationalFlow,
            TopicCategory.HowTo        => HowToFlow,
            _                          => EducationalFlow,
        };
    }

    private static List<string> TrimToTargetCount(string[] flow, int target)
    {
        if (target <= 1)
            return [flow[0]];
        // ── Trim: target is smaller than template ─────────────────────────────
        if (flow.Length > target)
        {
            var middle = flow[1..^1].ToList();
            while (middle.Count + 2 > target && middle.Count > 0)
                middle.RemoveAt(middle.Count / 2);
            return [flow[0], .. middle, flow[^1]];
        }

        // ── Expand: target is larger than template ────────────────────────────
        if (flow.Length < target)
        {
            var expanded = flow.ToList();
            // Insert expandable roles before the last 2 (Takeaways/CTA or Next Step/CTA)
            var insertAt = Math.Max(1, expanded.Count - 2);
            var ei = 0;
            while (expanded.Count < target)
            {
                expanded.Insert(insertAt, ExpandableRoles[ei % ExpandableRoles.Length]);
                insertAt = Math.Min(insertAt + 2, expanded.Count - 2); // spread them out
                ei++;
            }
            return expanded;
        }

        return [.. flow];
    }

    // ── Enumerated-concept helpers ────────────────────────────────────────────

    // Matches "Name (#N)" or "Name (#N):" — highly specific to user-formatted skill/feature lists.
    // Deliberately does NOT match generic "1. sentence" patterns (too common in news articles).
    private static readonly System.Text.RegularExpressions.Regex EnumeratedItemRx = new(
        @"([A-Za-z][A-Za-z\s&/+\-']{2,50}?)\s*\(#?\d+\)",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Extracts explicitly enumerated items from the content context (e.g. "Deep Research (#2)").
    /// Only fires on the "(#N)" pattern — deliberately ignores "1. sentence" patterns which are
    /// too common in news articles and would produce garbage scene concepts.
    /// </summary>
    private static string[] MergeWithEnumeratedConcepts(string[] baseConcepts, string? research)
    {
        if (string.IsNullOrWhiteSpace(research)) return baseConcepts;

        var from = EnumeratedItemRx.Matches(research)
            .Select(m => m.Groups[1].Value.Trim(' ', '.', ',', ':'))
            .Where(s => s.Length > 2 && s.Length < 55)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Only replace base concepts when ≥ 3 clearly structured items are found
        return from.Length >= 3 ? from : baseConcepts;
    }

    private static readonly HashSet<string> ConceptRoleSet = new(StringComparer.OrdinalIgnoreCase)
    {
        "Problem", "Concept", "Analogy", "Mechanics", "Deep Dive",
        "Architecture", "Context", "Examples", "Impact", "What's Next", "Takeaways",
        "What Happened", "Key Facts", "Why It Matters", "Potential Impact", "Concerns / Limitations",
    };

    /// <summary>
    /// Inserts extra "Concept" scenes before the CTA when <paramref name="concepts"/> has
    /// more items than the current plan has concept-bearing roles.
    /// </summary>
    private static List<string> EnsureConceptCoverage(List<string> roles, string[] concepts)
    {
        if (concepts.Length <= 1) return roles;

        var existingSlots = roles.Count(r => ConceptRoleSet.Contains(r));
        var overflow = concepts.Length - existingSlots;
        if (overflow <= 0) return roles;

        var result   = roles.ToList();
        var insertAt = Math.Max(1, result.Count - 2); // before last 2 (Takeaways / CTA)
        for (int i = 0; i < overflow; i++)
            result.Insert(Math.Min(insertAt + i, result.Count - 1), "Concept");

        return result;
    }

    private static Dictionary<int, string> DistributeConcepts(List<string> roles, string[] concepts)
    {
        var result = new Dictionary<int, string>();
        var ci     = 0;

        // Roles that carry educational concept load — everything except pure framing roles
        var conceptRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Problem", "Concept", "Analogy", "Mechanics", "Deep Dive",
            "Architecture", "Context", "Examples",
            "Impact", "What's Next", "Takeaways",
            "What Happened", "Key Facts", "Why It Matters", "Potential Impact", "Concerns / Limitations",
        };

        for (int i = 0; i < roles.Count; i++)
        {
            if (!conceptRoles.Contains(roles[i])) continue;

            if (ci < concepts.Length)
                result[i] = $"The viewer learns: {concepts[ci++]}";
        }
        return result;
    }

    private static string BuildFallbackIdea(string role, string topic) => role switch
    {
        "Hook"         => $"Why {topic} matters right now",
        "Problem"      => $"The cost of not understanding {topic}",
        "Concept"      => $"The core definition and purpose of {topic}",
        "Analogy"      => $"A real-world analogy that makes {topic} instantly intuitive",
        "Mechanics"    => $"Step-by-step: how {topic} actually works under the hood",
        "Deep Dive"    => $"The internal details and edge cases of {topic}",
        "Architecture" => $"The structural design and components of {topic}",
        "Context"      => $"The background and history that shapes {topic}",
        "What Happened" => $"What happened in this news update about {topic}",
        "Key Facts"    => $"The verified key facts and evidence about {topic}",
        "Why It Matters" => $"Why this development in {topic} matters right now",
        "Examples"     => $"A concrete real-world example of {topic} in action",
        "Mistakes"     => $"The most common misunderstanding about {topic} and how to avoid it",
        "Impact"       => $"The real-world outcome when {topic} is applied correctly",
        "Potential Impact" => $"Potential short-term and long-term impact of {topic}",
        "Concerns / Limitations" => $"Known concerns, caveats, and limitations in this {topic} update",
        "What's Next"  => $"What comes after mastering {topic}",
        "Takeaways"    => $"The three things to remember about {topic}",
        "CTA"          => "Follow for the next concept",
        "Real Story"   => $"A relatable person encounters {topic} for the first time",
        "Next Step"    => $"The one action the viewer takes today on {topic}",
        _              => $"A core aspect of {topic}",
    };

    private static int ScaleWordCount(int baseWords, int durationSecs, int sceneCount)
    {
        // Keep narration budgets tied to the selected target duration instead of role defaults.
        var secondsPerScene = durationSecs / Math.Max(1.0, sceneCount);
        var durationBudget = (int)Math.Round(secondsPerScene / 60.0 * 130);

        if (baseWords <= 30)
            return Math.Clamp(durationBudget, 12, 34);

        return Math.Clamp(durationBudget, 18, 95);
    }

    private static int MaxAutoScenesForDuration(int durationSecs, string? videoMode)
    {
        if (string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase))
            return durationSecs >= 480 ? 28 : 20;

        if (durationSecs <= 60) return 6;
        if (durationSecs <= 90) return 8;
        if (durationSecs <= 180) return 12;
        if (durationSecs <= 240) return 16;
        return 20;
    }

    // Guarantees each scene has a distinct learning target, even when
    // upstream concept extraction returns repeated or near-repeated items.
    private static List<PlannedScene> EnsureUniqueCoreIdeas(List<PlannedScene> scenes)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PlannedScene>(scenes.Count);

        foreach (var s in scenes)
        {
            var key = NormalizeCoreIdea(s.CoreIdea);
            if (!seen.TryGetValue(key, out var count))
            {
                seen[key] = 1;
                result.Add(s);
                continue;
            }

            count++;
            seen[key] = count;
            var uniqueCoreIdea = $"{s.CoreIdea} (scene-specific angle: {s.Role} #{count})";
            result.Add(s with { CoreIdea = uniqueCoreIdea });
        }

        return result;
    }

    private static string NormalizeCoreIdea(string coreIdea)
    {
        if (string.IsNullOrWhiteSpace(coreIdea)) return string.Empty;
        var lower = coreIdea.Trim().ToLowerInvariant();
        var chars = lower.Where(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c)).ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string BuildStoryArc(List<PlannedScene> scenes)
    {
        var roles = scenes.Select(s => s.Role).ToArray();
        if (roles.Contains("Real Story"))
            return "hook → empathy → revelation → mastery → action";
        if (roles.Contains("What Happened") && roles.Contains("Key Facts"))
            return "hook → what happened → facts → why it matters → impact and limits → action";
        if (roles.Contains("Deep Dive"))
            return "hook → tension → deep clarity → resolution";
        return "hook → problem → understanding → action";
    }

    private static ScenePlan BuildArchitectureImagePlan(PipelineIntent intent, string[] orderedConcepts, string? videoMode)
    {
        var architectureRoles = DetermineArchitectureImageRoles(intent.TargetDurationSecs, orderedConcepts.Length, videoMode);
        var groupedConcepts = GroupArchitectureConcepts(orderedConcepts, architectureRoles.Length);
        var scenes = new List<PlannedScene>
        {
            new(
                SceneNumber: 1,
                Role: "Hook",
                CoreIdea: $"Why {intent.Topic} matters right now",
                PacingHint: RolePace["Hook"],
                TargetWordCount: ScaleWordCount(RoleTargetWords["Hook"], intent.TargetDurationSecs, groupedConcepts.Count + 3)),
            new(
                SceneNumber: 2,
                Role: "Problem",
                CoreIdea: $"The cost of not understanding {intent.Topic}",
                PacingHint: RolePace["Problem"],
                TargetWordCount: ScaleWordCount(RoleTargetWords["Problem"], intent.TargetDurationSecs, groupedConcepts.Count + 3))
        };

        for (int i = 0; i < groupedConcepts.Count; i++)
        {
            var role = architectureRoles[Math.Min(i, architectureRoles.Length - 1)];
            scenes.Add(new PlannedScene(
                SceneNumber: scenes.Count + 1,
                Role: role,
                CoreIdea: $"The viewer learns: {groupedConcepts[i]}",
                PacingHint: RolePace.GetValueOrDefault(role, "medium"),
                TargetWordCount: ScaleWordCount(RoleTargetWords.GetValueOrDefault(role, 60), intent.TargetDurationSecs, groupedConcepts.Count + 4)
            ));
        }

        scenes.Add(new PlannedScene(
            SceneNumber: scenes.Count + 1,
            Role: "CTA",
            CoreIdea: "Follow for the next concept",
            PacingHint: RolePace["CTA"],
            TargetWordCount: ScaleWordCount(RoleTargetWords["CTA"], intent.TargetDurationSecs, groupedConcepts.Count + 4)
        ));

        return new ScenePlan(
            Scenes: scenes,
            StoryArc: "hook → problem → architecture clarity → action",
            NarrativeTheme: intent.NarrativeTheme
        );
    }

    private static readonly string[] ArchitectureImageRolesShort =
        ["Concept", "Mechanics", "Deep Dive", "Impact", "Takeaways", "What's Next"];

    private static readonly string[] ArchitectureImageRolesLong =
        [
            "Concept", "Mechanics", "Deep Dive", "Examples",
            "Mechanics", "Deep Dive", "Impact", "Examples",
            "Mechanics", "Deep Dive", "Impact", "Takeaways",
            "What's Next", "Next Step"
        ];

    private static string[] DetermineArchitectureImageRoles(int durationSecs, int conceptCount, string? videoMode)
    {
        var isLongMode = string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase);
        var source = (isLongMode || durationSecs >= 300) ? ArchitectureImageRolesLong : ArchitectureImageRolesShort;
        var maxRoles = durationSecs >= 480
            ? source.Length
            : Math.Min(source.Length, Math.Max(6, conceptCount));
        return source.Take(maxRoles).ToArray();
    }

    private static List<string> GroupArchitectureConcepts(string[] orderedConcepts, int targetGroupCount)
    {
        if (orderedConcepts.Length <= 3 || targetGroupCount >= orderedConcepts.Length)
            return orderedConcepts.Select(c => c.Trim()).Where(c => c.Length > 0).ToList();

        var targetGroups = Math.Min(targetGroupCount, Math.Max(3, orderedConcepts.Length));
        var groupSize = (int)Math.Ceiling(orderedConcepts.Length / (double)targetGroups);
        var groups = new List<string>();

        for (int i = 0; i < orderedConcepts.Length; i += groupSize)
        {
            var chunk = orderedConcepts.Skip(i).Take(groupSize).Select(c => c.Trim()).Where(c => c.Length > 0).ToArray();
            if (chunk.Length == 0) continue;
            groups.Add(string.Join(" → ", chunk));
        }

        return groups;
    }

    private static string[] ExtractOrderedImageConcepts(PipelineContext ctx)
    {
        if (!ctx.OverviewDiagram.IsArchitectureDiagram)
            return [];

        var text = string.IsNullOrWhiteSpace(ctx.Request.CustomResearchContext)
            ? ctx.Research.Context
            : ctx.Request.CustomResearchContext;

        if (string.IsNullOrWhiteSpace(text))
            return [];

        var keyConceptsIndex = text.IndexOf("Key Concepts", StringComparison.OrdinalIgnoreCase);
        if (keyConceptsIndex < 0)
            return [];

        var block = text[keyConceptsIndex..];
        var matches = System.Text.RegularExpressions.Regex.Matches(
            block,
            @"(?:^|\n)\s*\d+\.\s*(.+)",
            System.Text.RegularExpressions.RegexOptions.Multiline);

        return matches
            .Select(m => m.Groups[1].Value.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}


