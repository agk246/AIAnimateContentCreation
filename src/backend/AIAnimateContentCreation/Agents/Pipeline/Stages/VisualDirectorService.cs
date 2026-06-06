using AIAnimateContentCreation.Agents.Pipeline.Stages.Visual;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Stage 5 - Visual Director orchestrator.
/// Delegates diagram and prompt generation to focused collaborators and only coordinates scene-level decisions.
/// </summary>
public class VisualDirectorService(
    IVisualDiagramBuilder diagramBuilder,
    IVisualPromptStrategy promptStrategy,
    ILogger<VisualDirectorService> logger) : IVisualDirectorStage
{
    private static readonly string[] GenericVisualTerms =
    [
        "person", "people", "man", "woman", "team", "office", "desk", "laptop", "computer",
        "headphones", "headset", "meeting", "workspace", "portrait", "stock", "typing"
    ];
    private static readonly Dictionary<string, string> RoleToEmotion = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hook"] = "shock",
        ["What Happened"] = "urgency",
        ["Key Facts"] = "curiosity",
        ["Why It Matters"] = "urgency",
        ["Potential Impact"] = "curiosity",
        ["Concerns / Limitations"] = "calm",
        ["Problem"] = "urgency",
        ["Real Story"] = "curiosity",
        ["Concept"] = "curiosity",
        ["Analogy"] = "calm",
        ["Deep Dive"] = "curiosity",
        ["Mechanics"] = "curiosity",
        ["Mistakes"] = "satisfaction",
        ["Examples"] = "satisfaction",
        ["Impact"] = "urgency",
        ["What's Next"] = "inspiration",
        ["Takeaways"] = "inspiration",
        ["Next Step"] = "inspiration",
        ["CTA"] = "inspiration",
    };

    private static readonly Dictionary<string, string> RoleToRetentionGoal = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hook"] = "curiosity_gap",
        ["What Happened"] = "pattern_interrupt",
        ["Key Facts"] = "payoff",
        ["Why It Matters"] = "cliffhanger",
        ["Potential Impact"] = "cliffhanger",
        ["Concerns / Limitations"] = "payoff",
        ["Problem"] = "pattern_interrupt",
        ["Real Story"] = "social_proof",
        ["Concept"] = "pattern_interrupt",
        ["Analogy"] = "payoff",
        ["Deep Dive"] = "cliffhanger",
        ["Mechanics"] = "pattern_interrupt",
        ["Mistakes"] = "payoff",
        ["Examples"] = "social_proof",
        ["Impact"] = "cliffhanger",
        ["What's Next"] = "cliffhanger",
        ["Takeaways"] = "payoff",
        ["Next Step"] = "payoff",
        ["CTA"] = "resolution",
    };

    public Task<List<DirectedScene>> DirectAsync(PipelineContext ctx)
    {
        var intent = ctx.Intent!;
        var narrated = ctx.NarratedScenes;
        var imageModel = ctx.Request.ImageModel;
        var isTutorial = string.Equals(intent.NormalizedTone, "educational", StringComparison.OrdinalIgnoreCase)
                      || intent.Category is TopicCategory.Educational or TopicCategory.HowTo or TopicCategory.Technical;
        var isNews = intent.Category == TopicCategory.News;
        var newsVisualStyle = (ctx.Request.NewsVisualStyle ?? string.Empty).Trim();
        var isEditorialNewsStyle = isNews && !newsVisualStyle.Equals("studio-explainer", StringComparison.OrdinalIgnoreCase);
        var architectureDiagramUsed = false;
        var prefersArchitectureDiagram = diagramBuilder.ShouldUseArchitectureDiagram(ctx, intent);

        var directed = narrated.Select(ns =>
        {
            var coreIdea = ns.CoreIdea;
            var isOverview = ns.Role.Equals("Overview", StringComparison.OrdinalIgnoreCase);

            var requestedDiagramType = isEditorialNewsStyle
                ? null
                : isOverview
                    ? (prefersArchitectureDiagram ? "architecture-flowboard" : null)
                    : diagramBuilder.ResolveDiagramType(ns.Role, intent.Category, prefersArchitectureDiagram);

            var diagramType = requestedDiagramType;
            if (!string.IsNullOrWhiteSpace(requestedDiagramType)
                && requestedDiagramType.StartsWith("architecture", StringComparison.OrdinalIgnoreCase))
            {
                if (architectureDiagramUsed)
                    diagramType = null;
                else
                    architectureDiagramUsed = true;
            }

            var diagramCode = isOverview && diagramType != null
                ? diagramBuilder.BuildOverviewFlowboardDiagramJson(intent.Topic, ctx.OverviewDiagram, intent.CoreConcepts)
                : diagramBuilder.BuildDiagramCode(diagramType, ns, intent.Topic);

            var rawStockQuery = isEditorialNewsStyle
                ? promptStrategy.BuildNewsStockQuery(ns.Role, ns.VisualDescription, intent.Topic, coreIdea, ns.Narration)
                : !string.IsNullOrWhiteSpace(ns.ImagePrompt)
                    ? ns.ImagePrompt
                    : promptStrategy.BuildStockQuery(ns.Role, ns.VisualDescription, intent.Topic, coreIdea);

            var stockQuery = promptStrategy.EnrichStockQuery(rawStockQuery, intent.KeyEntities, ns.Narration);
            var aiPrompt = isEditorialNewsStyle
                ? promptStrategy.BuildNewsAiPrompt(ns.Role, ns.VisualDescription, intent.Topic, coreIdea, ns.Narration, ns.SceneNumber, intent.KeyEntities)
                : promptStrategy.BuildAiPrompt(ns.Role, ns.VisualDescription, intent.Topic, coreIdea, imageModel, ns.SceneNumber, intent.KeyEntities);

            if (isTutorial)
            {
                stockQuery = ForceTutorialSpecificStockQuery(stockQuery, intent.Topic, coreIdea, ns.Role, ns.SceneNumber);
                aiPrompt = ForceTutorialSpecificAiPrompt(aiPrompt, intent.Topic, coreIdea, ns.Role, ns.SceneNumber);
                if (LooksGeneric(aiPrompt))
                {
                    // One hard deterministic regeneration pass for tutorial quality.
                    aiPrompt = BuildTutorialFallbackPrompt(intent.Topic, coreIdea, ns.Role, ns.SceneNumber, intent.KeyEntities);
                    stockQuery = ForceTutorialSpecificStockQuery(
                        $"{intent.Topic} {coreIdea} {string.Join(' ', intent.KeyEntities.Take(2))}",
                        intent.Topic, coreIdea, ns.Role, ns.SceneNumber);
                }
            }

            return new DirectedScene(
                SceneNumber: ns.SceneNumber,
                Role: ns.Role,
                Narration: ns.Narration,
                VisualDescription: ns.VisualDescription,
                StockQuery: stockQuery,
                AiImagePrompt: aiPrompt,
                DiagramType: diagramType,
                DiagramCode: diagramCode,
                ViewerEmotion: RoleToEmotion.GetValueOrDefault(ns.Role, "curiosity"),
                RetentionGoal: RoleToRetentionGoal.GetValueOrDefault(ns.Role, "pattern_interrupt"),
                PacingHint: ns.PacingHint,
                SceneDisplayText: ns.SceneDisplayText
            );
        }).ToList();

        logger.LogInformation(
            "[VisualDirector] directed {N} scenes for topic={Topic} imageModel={Model}",
            directed.Count, intent.Topic, imageModel);

        ctx.Log("VisualDirector", $"directed {directed.Count} scenes, {directed.Count(d => d.DiagramType != null)} with diagrams");
        return Task.FromResult(directed);
    }

    private static string ForceTutorialSpecificStockQuery(string query, string topic, string coreIdea, string role, int sceneNumber)
    {
        var baseQuery = StripGenericTerms(query);
        if (string.IsNullOrWhiteSpace(baseQuery))
            baseQuery = StripGenericTerms($"{topic} {coreIdea} {role}");

        return $"{baseQuery} {topic} scene{sceneNumber} {role}".ToLowerInvariant();
    }

    private static string ForceTutorialSpecificAiPrompt(string aiPrompt, string topic, string coreIdea, string role, int sceneNumber)
    {
        var cleaned = StripGenericTerms(aiPrompt);
        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = $"{topic}. {coreIdea}.";

        return $"{cleaned} Explicitly depict the teaching point: {coreIdea}. " +
               $"Scene {sceneNumber} role {role}. Avoid generic person-at-desk, laptop-only, or headset portrait visuals. " +
               "Show concrete components, interfaces, and actions tied to the topic.";
    }

    private static string StripGenericTerms(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var words = text.Split([' ', ',', '.', ';', ':', '(', ')', '-', '/', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var filtered = words.Where(w => !GenericVisualTerms.Contains(w, StringComparer.OrdinalIgnoreCase));
        return string.Join(' ', filtered).Trim();
    }

    private static bool LooksGeneric(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var lower = text.ToLowerInvariant();
        var genericHits = GenericVisualTerms.Count(t => lower.Contains(t, StringComparison.Ordinal));
        return genericHits >= 2;
    }

    private static string BuildTutorialFallbackPrompt(string topic, string coreIdea, string role, int sceneNumber, string[] keyEntities)
    {
        var entity = keyEntities.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e)) ?? topic;
        var roleDirective = role switch
        {
            "Concept" => "Show a labeled component diagram and how parts connect.",
            "Mechanics" => "Show a step-by-step process flow with clear directional action.",
            "Deep Dive" => "Show an internal close-up of one subsystem and its data/control path.",
            "Examples" => "Show a concrete real-world usage case with recognizable context.",
            "Impact" => "Show measurable outcome indicators, before/after state, or operational effects.",
            "Takeaways" => "Show a clean 3-point visual summary board aligned to the lesson.",
            "Problem" => "Show the specific bottleneck or failure mode caused by missing this concept.",
            "Analogy" => "Show a real-world analogy object mapping directly to the concept.",
            _ => "Show concrete system components, interface elements, and explicit action."
        };

        return
            $"Educational tutorial visual for topic '{topic}'. " +
            $"Teaching point: {coreIdea}. " +
            $"{roleDirective} " +
            $"Primary subject: {entity}. Scene {sceneNumber}. " +
            "Use distinct composition and non-generic context. " +
            "Do not use person-at-desk, laptop-only, headset portrait, or generic office trope.";
    }
}
