using System.Text.Json;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Services.Pipeline;

/// <summary>
/// Stage 5 — Visual Director.
/// Maps each narrated scene to a visual strategy:
/// stock query, AI image prompt, diagram type/code, company domain, and
/// per-scene intent metadata (viewer_emotion, retention_goal, pace).
///
/// Deterministic — no LLM call. All decisions are rule-based.
/// </summary>
public class VisualDirectorService(ILogger<VisualDirectorService> logger)
{
    private static readonly string[] ArchitectureTopicKeywords =
    [
        "architecture", "pipeline", "workflow", "system", "data flow", "flow", "lifecycle",
        "process", "microservice", "microservices", "rag", "retrieval", "vector database",
        "vector db", "etl", "ingestion", "serving", "training", "inference", "api",
        "queue", "orchestration", "stream", "batch", "database", "auth", "authentication"
    ];

    // ── Diagram role assignments ───────────────────────────────────────────────

    private static readonly Dictionary<string, string> RoleToDiagramType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Concept"]    = "architecture-flowboard",
        ["Deep Dive"]  = "architecture-flowboard",
        ["Mechanics"]  = "architecture-flowboard",
        ["Impact"]     = "chart-bar",
    };

    // ── Emotion and retention mappings ────────────────────────────────────────

    private static readonly Dictionary<string, string> RoleToEmotion = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hook"]        = "shock",
        ["What Happened"] = "urgency",
        ["Key Facts"]   = "curiosity",
        ["Why It Matters"] = "urgency",
        ["Potential Impact"] = "curiosity",
        ["Concerns / Limitations"] = "calm",
        ["Problem"]     = "urgency",
        ["Real Story"]  = "curiosity",
        ["Concept"]     = "curiosity",
        ["Analogy"]     = "calm",
        ["Deep Dive"]   = "curiosity",
        ["Mechanics"]   = "curiosity",
        ["Mistakes"]    = "satisfaction",
        ["Examples"]    = "satisfaction",
        ["Impact"]      = "urgency",
        ["What's Next"] = "inspiration",
        ["Takeaways"]   = "inspiration",
        ["Next Step"]   = "inspiration",
        ["CTA"]         = "inspiration",
    };

    private static readonly Dictionary<string, string> RoleToRetentionGoal = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hook"]        = "curiosity_gap",
        ["What Happened"] = "pattern_interrupt",
        ["Key Facts"]   = "payoff",
        ["Why It Matters"] = "cliffhanger",
        ["Potential Impact"] = "cliffhanger",
        ["Concerns / Limitations"] = "payoff",
        ["Problem"]     = "pattern_interrupt",
        ["Real Story"]  = "social_proof",
        ["Concept"]     = "pattern_interrupt",
        ["Analogy"]     = "payoff",
        ["Deep Dive"]   = "cliffhanger",
        ["Mechanics"]   = "pattern_interrupt",
        ["Mistakes"]    = "payoff",
        ["Examples"]    = "social_proof",
        ["Impact"]      = "cliffhanger",
        ["What's Next"] = "cliffhanger",
        ["Takeaways"]   = "payoff",
        ["Next Step"]   = "payoff",
        ["CTA"]         = "resolution",
    };


    // ── Public API ─────────────────────────────────────────────────────────────

    // Usage: Called by pipeline orchestration (Visual stage) to transform narrated scenes
    // into render-ready visual directives (stock query, AI prompt, diagram metadata).
    public Task<List<DirectedScene>> DirectAsync(PipelineContext ctx)
    {
        var intent  = ctx.Intent!;
        var narrated = ctx.NarratedScenes;
        var imageModel = ctx.Request.ImageModel;
        var isNews = intent.Category == TopicCategory.News;
        var newsVisualStyle = (ctx.Request.NewsVisualStyle ?? string.Empty).Trim();
        var isEditorialNewsStyle = isNews && !newsVisualStyle.Equals("studio-explainer", StringComparison.OrdinalIgnoreCase);
        var architectureDiagramUsed = false;
        var prefersArchitectureDiagram = ShouldUseArchitectureDiagram(ctx, intent);

        var directed = narrated.Select(ns =>
        {
            var coreIdea    = ns.CoreIdea;
            var isOverview  = ns.Role.Equals("Overview", StringComparison.OrdinalIgnoreCase);

            var requestedDiagramType = isEditorialNewsStyle
                ? null
                : isOverview
                    ? (prefersArchitectureDiagram ? "architecture-flowboard" : null)
                    : ResolveDiagramType(ns.Role, intent.Category, prefersArchitectureDiagram);

            var diagramType = requestedDiagramType;
            if (!string.IsNullOrWhiteSpace(requestedDiagramType)
                && requestedDiagramType.StartsWith("architecture", StringComparison.OrdinalIgnoreCase))
            {
                if (architectureDiagramUsed)
                {
                    diagramType = null;
                }
                else
                {
                    architectureDiagramUsed = true;
                }
            }

            var diagramCode = isOverview && diagramType != null
                ? BuildOverviewFlowboardDiagramJson(intent.Topic, ctx.OverviewDiagram, intent.CoreConcepts)
                : BuildDiagramCode(diagramType, ns, intent.Topic);

            // Use GPT-generated image_prompt when available — it's scene-specific and search-optimised.
            // Fall back to the keyword extraction heuristic only when GPT didn't provide one.
            // Always enrich with key entities so generic queries pick up the actual subject.
            var rawStockQuery = isEditorialNewsStyle
                ? BuildNewsStockQuery(ns.Role, ns.VisualDescription, intent.Topic, coreIdea, ns.Narration)
                : !string.IsNullOrWhiteSpace(ns.ImagePrompt)
                    ? ns.ImagePrompt
                    : BuildStockQuery(ns.Role, ns.VisualDescription, intent.Topic, coreIdea);
            var stockQuery = EnrichStockQuery(rawStockQuery, intent.KeyEntities, ns.Narration);
            var aiPrompt   = isEditorialNewsStyle
                ? BuildNewsAiPrompt(ns.Role, ns.VisualDescription, intent.Topic, coreIdea, ns.Narration, ns.SceneNumber, intent.KeyEntities)
                : BuildAiPrompt(ns.Role, ns.VisualDescription, intent.Topic, coreIdea, imageModel, ns.SceneNumber, intent.KeyEntities);

            return new DirectedScene(
                SceneNumber:      ns.SceneNumber,
                Role:             ns.Role,
                Narration:        ns.Narration,
                VisualDescription: ns.VisualDescription,
                StockQuery:       stockQuery,
                AiImagePrompt:    aiPrompt,
                DiagramType:      diagramType,
                DiagramCode:      diagramCode,
                ViewerEmotion:    RoleToEmotion.GetValueOrDefault(ns.Role, "curiosity"),
                RetentionGoal:    RoleToRetentionGoal.GetValueOrDefault(ns.Role, "pattern_interrupt"),
                PacingHint:       ns.PacingHint,
                SceneDisplayText: ns.SceneDisplayText
            );
        }).ToList();

        logger.LogInformation(
            "[VisualDirector] directed {N} scenes for topic={Topic} imageModel={Model}",
            directed.Count, intent.Topic, imageModel);

        ctx.Log("VisualDirector",
            $"directed {directed.Count} scenes, {directed.Count(d => d.DiagramType != null)} with diagrams");

        return Task.FromResult(directed);
    }

    // ── Private helpers ────────────────────────────────────────────────────────

    private static string? ResolveDiagramType(string role, TopicCategory cat, bool prefersArchitectureDiagram)
    {
        if (!RoleToDiagramType.TryGetValue(role, out var t)) return null;
        if (t.StartsWith("architecture", StringComparison.OrdinalIgnoreCase) && !prefersArchitectureDiagram)
            return null;
        return t;
    }

    private static string? BuildDiagramCode(string? diagramType, NarratedScene scene, string topic) =>
        diagramType switch
        {
            "architecture-flowboard" => BuildFlowboardDiagramJson(topic, scene),
            "infographic-steps" => BuildStepsDiagramJson(topic, scene),
            "infographic-vs"    => BuildVsDiagramJson(topic, scene),
            "chart-bar"         => BuildChartDiagramJson(topic, scene),
            "architecture"      => BuildArchitectureDiagramJson(topic, scene),
            _                   => null,
        };

    private static string BuildFlowboardDiagramJson(string topic, NarratedScene scene)
    {
        var sourceItems = DetectFlowSourceItems($"{topic} {scene.Narration}");
        var mainStages = ExtractSteps(scene.Narration, scene.CoreIdea)
            .Select((text, index) => BuildStepHeading(text, index + 1))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();

        if (mainStages.Length == 0)
            mainStages = [CleanCoreIdea(scene.CoreIdea)];

        var topLaneItems = DetectTopLaneItems(scene.Narration);
        var bottomLaneItems = DetectBottomLaneItems(scene.Narration);

        var payload = new
        {
            type = "flowboard",
            title = BuildArchitectureTitle(topic),
            subtitle = "Big-picture system explanation",
            leftRailTitle = "Data Sources",
            leftRailItems = sourceItems,
            mainStages,
            topLaneTitle = topLaneItems.Length > 0 ? "Processing" : "",
            topLaneItems,
            bottomLaneTitle = bottomLaneItems.Length > 0 ? "Serving" : "",
            bottomLaneItems,
            footer = CleanCoreIdea(scene.CoreIdea)
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildOverviewFlowboardDiagramJson(string topic, OverviewDiagramContext overview, string[] keyConcepts)
    {
        var combined = $"{overview.DiagramDescription} {string.Join(' ', keyConcepts)}";
        var leftRailItems = DetectFlowSourceItems(combined);

        var mainStages = keyConcepts
            .Select(CleanCoreIdea)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();

        if (mainStages.Length == 0)
            mainStages = ["Data Ingestion", "Processing", "Feature Layer", "Serving"];

        var topLaneItems = DetectTopLaneItems(combined);
        var bottomLaneItems = DetectBottomLaneItems(combined);

        var payload = new
        {
            type = "flowboard",
            title = BuildArchitectureTitle(topic),
            subtitle = "Big-picture system flow",
            leftRailTitle = "Inputs",
            leftRailItems,
            mainStages,
            topLaneTitle = topLaneItems.Length > 0 ? "Processing Layer" : "",
            topLaneItems,
            bottomLaneTitle = bottomLaneItems.Length > 0 ? "Serving Layer" : "",
            bottomLaneItems,
            footer = string.IsNullOrWhiteSpace(overview.Title) ? topic : overview.Title
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildStepsDiagramJson(string topic, NarratedScene scene)
    {
        var steps = ExtractSteps(scene.Narration, scene.CoreIdea)
            .Select((text, index) => new
            {
                heading = BuildStepHeading(text, index + 1),
                detail  = text
            })
            .ToArray();

        var payload = new
        {
            type = "steps",
            title = $"{topic} Mechanics",
            footer = CleanCoreIdea(scene.CoreIdea),
            steps
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildVsDiagramJson(string topic, NarratedScene scene)
    {
        var (leftItems, rightItems) = ExtractVsColumns(scene.Narration, scene.CoreIdea);
        var payload = new
        {
            type = "vs",
            title = $"{topic} {scene.Role}",
            leftLabel = "Common Mistake",
            rightLabel = "Better Approach",
            left = leftItems,
            right = rightItems,
            footer = CleanCoreIdea(scene.CoreIdea),
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildChartDiagramJson(string topic, NarratedScene scene)
    {
        var bars = ExtractChartBars(scene.Narration, scene.CoreIdea)
            .Select((label, index) => new
            {
                label,
                value = Math.Max(40, 90 - (index * 15))
            })
            .ToArray();

        var payload = new
        {
            type = "bar",
            title = $"{topic} Impact",
            xLabel = "Outcomes",
            yLabel = "Relative Effect",
            series = new[]
            {
                new
                {
                    name = "Impact",
                    data = bars
                }
            },
            footer = CleanCoreIdea(scene.CoreIdea),
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildArchitectureDiagramJson(string topic, NarratedScene scene)
    {
        var nodeLabels = ExtractArchitectureNodes(scene.Narration, scene.CoreIdea);
        var nodes = nodeLabels
            .Select((label, index) => new
            {
                id = $"N{index + 1}",
                label,
                icon = "◻",
                color = "#6366f1"
            })
            .ToArray();

        var edges = nodes
            .Skip(1)
            .Select((node, index) => new
            {
                from = nodes[index].id,
                to = node.id,
                label = index == 0 ? "starts" : "connects"
            })
            .ToArray();

        var payload = new
        {
            title = $"{topic} Deep Dive",
            footer = CleanCoreIdea(scene.CoreIdea),
            nodes,
            edges,
            lanes = Array.Empty<object>(),
            globals = nodeLabels.Take(3).ToArray()
        };

        return JsonSerializer.Serialize(payload);
    }

    private static bool ShouldUseArchitectureDiagram(PipelineContext ctx, PipelineIntent intent)
    {
        if (ctx.OverviewDiagram.IsArchitectureDiagram)
            return true;

        var combined = string.Join(' ', new[]
        {
            intent.Topic,
            intent.NarrativeTheme,
            string.Join(' ', intent.CoreConcepts),
            string.Join(' ', intent.KeyEntities)
        });

        return ArchitectureTopicKeywords.Any(keyword =>
            combined.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildArchitectureTitle(string topic)
    {
        var cleaned = topic.Trim();
        cleaned = StripLeadingPrefix(cleaned, "explain ");
        cleaned = StripLeadingPrefix(cleaned, "understanding ");
        cleaned = StripLeadingPrefix(cleaned, "understand ");
        cleaned = StripLeadingPrefix(cleaned, "learn ");
        cleaned = StripLeadingPrefix(cleaned, "how to ");

        return $"ARCHITECTURE OF {cleaned.ToUpperInvariant()}";
    }

    private static string StripLeadingPrefix(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? value[prefix.Length..].TrimStart()
            : value;

    private static string[] ExtractSteps(string narration, string coreIdea)
    {
        var steps = narration
            .Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Take(5)
            .ToList();

        if (steps.Count == 0)
            steps.Add(CleanCoreIdea(coreIdea));

        return steps.ToArray();
    }

    private static string[] DetectFlowSourceItems(string text)
    {
        var hits = new List<string>();
        var lower = text.ToLowerInvariant();

        if (lower.Contains("request") || lower.Contains("prompt") || lower.Contains("user"))
            hits.Add("User Request");
        if (lower.Contains("storage") || lower.Contains("file") || lower.Contains("bucket"))
            hits.Add("Storage");
        if (lower.Contains("database") || lower.Contains("sql") || lower.Contains("db"))
            hits.Add("Database");
        if (lower.Contains("api") || lower.Contains("http") || lower.Contains("webhook"))
            hits.Add("API");
        if (lower.Contains("stream") || lower.Contains("kafka") || lower.Contains("event"))
            hits.Add("Event Stream");

        if (hits.Count == 0)
            hits.AddRange(["Inputs", "Signals", "Events"]);

        return hits.Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray();
    }

    private static string[] DetectTopLaneItems(string text)
    {
        var hits = new List<string>();
        var lower = text.ToLowerInvariant();

        if (lower.Contains("clean") || lower.Contains("transform") || lower.Contains("etl"))
            hits.Add("Data Transformation");
        if (lower.Contains("aggregate") || lower.Contains("join") || lower.Contains("merge"))
            hits.Add("Aggregation");
        if (lower.Contains("feature") || lower.Contains("embedding"))
            hits.Add("Feature Engineering");
        if (lower.Contains("monitor") || lower.Contains("quality") || lower.Contains("validate"))
            hits.Add("Monitoring");

        return hits.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
    }

    private static string[] DetectBottomLaneItems(string text)
    {
        var hits = new List<string>();
        var lower = text.ToLowerInvariant();

        if (lower.Contains("store") || lower.Contains("warehouse") || lower.Contains("lake") || lower.Contains("cache"))
            hits.Add("Feature Store");
        if (lower.Contains("train") || lower.Contains("training") || lower.Contains("model"))
            hits.Add("Model Training");
        if (lower.Contains("serve") || lower.Contains("inference") || lower.Contains("endpoint") || lower.Contains("api"))
            hits.Add("Model Serving");

        return hits.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
    }

    private static (string[] leftItems, string[] rightItems) ExtractVsColumns(string narration, string coreIdea)
    {
        var sentences = narration
            .Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        var wrong = new List<string>();
        var right = new List<string>();

        foreach (var sentence in sentences)
        {
            if (sentence.Contains("but actually", StringComparison.OrdinalIgnoreCase))
            {
                var parts = sentence.Split("but actually", 2, StringSplitOptions.TrimEntries);
                wrong.Add(parts[0].Replace("Most people think", "", StringComparison.OrdinalIgnoreCase).Trim(' ', ',', ':'));
                if (parts.Length > 1) right.Add(parts[1].Trim(' ', ',', ':'));
                continue;
            }

            if (wrong.Count <= right.Count) wrong.Add(sentence);
            else right.Add(sentence);
        }

        if (wrong.Count == 0) wrong.Add(CleanCoreIdea(coreIdea));
        if (right.Count == 0) right.Add("Use the correct mental model");

        return (wrong.Take(4).ToArray(), right.Take(4).ToArray());
    }

    private static string[] ExtractChartBars(string narration, string coreIdea)
    {
        var labels = narration
            .Split(['.', '!', '?', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(text =>
            {
                var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3).ToArray();
                return words.Length == 0 ? text : string.Join(' ', words);
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();

        if (labels.Count == 0)
            labels.Add(CleanCoreIdea(coreIdea));

        return labels.ToArray();
    }

    private static string[] ExtractArchitectureNodes(string narration, string coreIdea)
    {
        var phrases = narration
            .Split(['.', '!', '?', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(text =>
            {
                var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4).ToArray();
                return words.Length == 0 ? text : string.Join(' ', words);
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();

        if (phrases.Count == 0)
            phrases.Add(CleanCoreIdea(coreIdea));

        return phrases.ToArray();
    }

    private static string CleanStepText(string text)
    {
        var cleaned = text.Trim();

        foreach (var prefix in new[] { "First,", "Then,", "Next,", "Finally,", "After that,", "Last," })
        {
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return cleaned[prefix.Length..].Trim();
        }

        return cleaned;
    }

    private static string BuildStepHeading(string text, int stepNumber)
    {
        var words = text
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(5)
            .ToArray();

        return words.Length == 0
            ? $"Step {stepNumber}"
            : string.Join(' ', words);
    }

    private static string CleanCoreIdea(string coreIdea)
    {
        const string prefix = "The viewer learns:";
        var cleaned = coreIdea.Trim();
        return cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? cleaned[prefix.Length..].Trim()
            : cleaned;
    }

    // Usage: Called inside DirectAsync when NarrationWriter did not provide scene.ImagePrompt.
    // Output is used by stock providers (Pexels/Unsplash/Pixabay) as the search query.
    private static string BuildStockQuery(string role, string visualDesc, string topic, string coreIdea)
    {
        var roleHint = role switch
        {
            "Hook" => "stakes consequence",
            "Problem" => "problem bottleneck consequence",
            "Concept" => "diagram system components",
            "Mechanics" => "process steps workflow",
            "Deep Dive" => "internal component closeup",
            "Examples" => "real company product usage",
            "Impact" => "business outcome metrics",
            "Takeaways" => "summary roadmap notes",
            _ => string.Empty
        };

        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a","an","the","of","in","on","at","to","for","with","by","showing",
            "diagram","flowchart","illustration","scene","image","person","people","man","woman",
            "viewer","learns","core","idea","visual","description"
        };

        var words = $"{topic} {coreIdea} {visualDesc} {roleHint}"
            .Split([' ', ':', ',', '.', ';', '(', ')', '-', '>', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim())
            .Where(w => !stopWords.Contains(w) && w.Length > 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToArray();

        return words.Length >= 2
            ? string.Join(" ", words).ToLowerInvariant()
            : $"{topic} {coreIdea} {roleHint}".ToLowerInvariant();
    }

    private static string BuildNewsStockQuery(string role, string visualDesc, string topic, string coreIdea, string narration)
    {
        var roleQuery = role switch
        {
            "Hook" => "breaking news newsroom live report",
            "What Happened" => "press conference official statement microphones",
            "Key Facts" => "documents report data analysis desk",
            "Why It Matters" => "business operations people using technology",
            "Potential Impact" => "market reaction financial district screens",
            "Concerns / Limitations" => "regulatory hearing legal review committee",
            "CTA" => "news studio closing shot anchor desk",
            _ => "news report technology update"
        };

        var contextWords = $"{topic} {coreIdea} {visualDesc} {narration}"
            .Split([' ', ':', ',', '.', ';', '(', ')', '-', '>', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4);

        return $"{roleQuery} {string.Join(' ', contextWords)}".ToLowerInvariant();
    }

    // Usage: Called inside DirectAsync for every scene.
    // Routes to provider-specific prompt builders based on selected image model.
    private static string BuildAiPrompt(string role, string visualDesc, string topic, string coreIdea, string imageModel, int sceneNumber, string[] keyEntities)
    {
        var entityHint = keyEntities.Length > 0 ? string.Join(", ", keyEntities.Take(3)) : topic;
        return imageModel switch
        {
            "studio-3d" or "pixar-3d"       => BuildStudioPrompt(role, visualDesc, entityHint, sceneNumber),
            "cinematic" or "cinematic-fast"  => BuildCinematicPrompt(role, visualDesc, entityHint, sceneNumber),
            var m when m.StartsWith("pollinations", StringComparison.OrdinalIgnoreCase)
                    || m is "gpt-image-1" or "gpt-image-1-mini" or "dall-e-3"
                => BuildIllustrationPrompt(role, visualDesc, entityHint, sceneNumber),
            _ => string.IsNullOrWhiteSpace(visualDesc) ? $"{topic} {coreIdea}" : visualDesc,
        };
    }

    private static string BuildNewsAiPrompt(string role, string visualDesc, string topic, string coreIdea, string narration, int sceneNumber, string[] keyEntities)
    {
        var entityHint = keyEntities.Length > 0 ? string.Join(", ", keyEntities.Take(3)) : topic;
        var roleDirection = role switch
        {
            "Hook" => "Breaking-news editorial frame with real-world context, no stylization.",
            "What Happened" => "Show the concrete event moment with realistic environment and participants.",
            "Key Facts" => "Evidence-focused frame: documents, charts, official briefings, and concrete details.",
            "Why It Matters" => "Real users or businesses affected by the change, grounded everyday context.",
            "Potential Impact" => "Near-future consequence visualized through realistic operations or markets.",
            "Concerns / Limitations" => "Balanced risk frame showing constraints, policy, compliance, or uncertainty.",
            "CTA" => "Clean newsroom-style closing frame with credible editorial tone.",
            _ => "Editorial news-style realistic frame."
        };

        return $"{visualDesc}. {roleDirection} Subject: {entityHint}. Scene {sceneNumber}. " +
               "Photorealistic editorial news image, natural lighting, documentary composition, no fantasy style, no neon aesthetic, no generic person-with-laptop trope. " +
               $"Narration context: {narration}";
    }

    // Entity enrichment: if GPT's stock query missed the main subject, prepend the most-mentioned entity.
    private static string EnrichStockQuery(string query, string[] entities, string narration)
    {
        if (entities.Length == 0) return query;
        if (entities.Any(e => query.Contains(e, StringComparison.OrdinalIgnoreCase))) return query;

        var topEntity = entities
            .Where(e => narration.Contains(e, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => CountOccurrences(narration, e))
            .FirstOrDefault();

        return topEntity != null ? $"{topEntity.ToLowerInvariant()} {query}" : query;
    }

    private static int CountOccurrences(string text, string term) =>
        (text.Length - text.Replace(term, string.Empty, StringComparison.OrdinalIgnoreCase).Length) / term.Length;

    // Provider-specific prompt builders:
    // We keep a shared "scene intent" structure but adapt wording for each renderer
    // so outputs stay stylistically consistent while preserving scene meaning.
    // Usage: Called by BuildAiPrompt for "studio-3d" / "pixar-3d" models.
    private static string BuildStudioPrompt(string role, string visualDesc, string entityHint, int sceneNumber) =>
        $"{visualDesc}. {BuildRoleVisualDirection(role)} Subject: {entityHint}. Scene {sceneNumber}. " +
        "Expressive 3D educational illustration grounded in realistic technology environments, devices, infrastructure, industrial systems, or software interfaces. Distinct scene composition, and the subject must directly explain the same mechanism described in the narration. Avoid repeating the same character, desk, headset, or camera angle across scenes.";

    // Cinematic mode is the most sensitive to "static poster" outputs.
    // Explicit motion/process wording increases the chance of dynamic compositions.
    // Usage: Called by BuildAiPrompt for "cinematic" / "cinematic-fast" models.
    private static string BuildCinematicPrompt(string role, string visualDesc, string entityHint, int sceneNumber) =>
        $"{visualDesc}. {BuildRoleVisualDirection(role)} Subject: {entityHint}. Scene {sceneNumber}. " +
        "Cinematic photorealistic frame with a unique subject, setting, and composition. Include implied motion and process in-frame, not static posing. Use realistic technology-related scenes such as data centers, factory automation, control rooms, developer workstations, cloud infrastructure, network equipment, robotics, dashboards, or production systems when relevant. The image must show the exact object, system step, or consequence being explained, not a generic tech mood shot. Avoid repeating the same person, desk scene, meeting room, headset portrait, or neon background across scenes.";

    // Usage: Called by BuildAiPrompt for illustration-style generators
    // (pollinations, gpt-image, dall-e variants).
    private static string BuildIllustrationPrompt(string role, string visualDesc, string entityHint, int sceneNumber) =>
        $"{visualDesc}. {BuildRoleIllustrationDirection(role)} Subject: {entityHint}. Scene {sceneNumber}. " +
        "Abstract digital concept art — bold colors, strong visual metaphor, dramatic lighting, clean uncluttered composition. " +
        "The image must visually embody the specific idea being explained, not repeat a generic background or character.";

    // Usage: Called by BuildIllustrationPrompt to attach role-specific visual intent.
    private static string BuildRoleIllustrationDirection(string role) => role switch
    {
        "Hook"         => "Eye-catching concept art that telegraphs high stakes in a single glance.",
        "Problem"      => "Dramatic tension illustration showing the core conflict or failure mode.",
        "Analogy"      => "Striking metaphor visual where the analogy object maps the abstract concept unmistakably.",
        "Concept"      => "Clear conceptual diagram-style illustration breaking down the main components.",
        "Mechanics"    => "Process-flow illustration showing step-by-step transformation with clear directional motion.",
        "Examples"     => "Bold real-world application anchored by a specific brand, product, or recognizable context.",
        "Deep Dive"    => "Close-up conceptual art focused on one internal mechanism or hidden layer.",
        "Impact"       => "Bold data-driven visual communicating scale or consequence with icons or charts.",
        "What's Next"  => "Forward-looking roadmap illustration with progression and optimistic energy.",
        "Takeaways"    => "Clean infographic-style summary visual with distinct icons and concise layout.",
        "Next Step"    => "Action-focused single-step illustration with a strong directional call-out.",
        "CTA"          => "High-contrast closing illustration with bold call-to-action energy, memorable and distinct.",
        _              => "Clear conceptual illustration with a strong focal subject and unambiguous visual message."
    };

    // Role-level shot guidance gives each scene a different cinematic job
    // (hook = wide stakes, deep dive = close mechanism, CTA = final hero frame).
    // Usage: Called by BuildStudioPrompt and BuildCinematicPrompt to enforce shot variety by scene role.
    private static string BuildRoleVisualDirection(string role) => role switch
    {
        "Hook" => "Bold editorial hero frame that communicates stakes instantly, wide shot with active motion",
        "Problem" => "Operational tension scene with visible consequences and realistic system strain, side angle",
        "Analogy" => "Show only the real-world analogy object in action, overhead or side angle",
        "Concept" => "Realistic technology explainer scene showing main components clearly, medium-wide composition",
        "Mechanics" => "Step-focused technology process scene showing handoffs between concrete system parts, close-up detail",
        "Examples" => "Specific real-world technology usage scene with brand, product, or platform context, dynamic framing",
        "Deep Dive" => "Focused close explanatory technology scene centered on one internal mechanism, macro close-up",
        "What's Next" or "What’s Next" => "Forward-looking roadmap scene with progression and next-step energy, wide cinematic framing",
        "Takeaways" => "Clean summary visual with distinct layout and realistic context, stable top-down composition",
        "Next Step" => "Action-oriented single-step visual with a strong focal interface and directional movement",
        "CTA" => "High-contrast closing frame with bold call-to-action energy, final hero composition",
        _ => "Distinct educational technology scene with fresh composition, clear focal subject, and implied motion"
    };

}
