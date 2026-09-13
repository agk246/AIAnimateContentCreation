using AIAnimateContentCreation.Agents.StockQuery;
using AIAnimateContentCreation.Agents.VisualEntity.Contracts;
using AIAnimateContentCreation.Agents.VisualStoryboard.Contracts;

namespace AIAnimateContentCreation.Agents.VisualStoryboard;

/// <summary>
/// Rule-based visual storyboard generator.
/// Converts script scenes into render instructions:
/// visual type, intent, search/create prompts, motion, and transition.
/// </summary>
public sealed class VisualStoryboardAgentService(IVisualEntityAgent visualEntityAgent) : IVisualStoryboardAgent
{
    public Task<VisualStoryboardResponse> CreateAsync(VisualStoryboardRequest request)
    {
        var scenes = request.Content.SceneBreakdown
            .OrderBy(s => s.SceneNumber)
            .Select(s =>
            {
                var visualType = ResolveVisualType(request.Topic, request.Tone, s.Role, s.Narration, s.VisualDescription);

                // A scene narrates THROUGH an illustrative analogy ("prompt security is like
                // privacy in a coffee shop...") to explain its concept. Only an Analogy-role
                // scene should have that analogy's vehicle become its visible subject — for
                // every other role, feeding the raw narration into ResolveVisualIntent/
                // VisualEntityAgent.Extract would seed the visual intent and VisibleObjects/
                // objectSeed with "coffee shop conversation drink" instead of "ai chatbot
                // laptop confidential data", leaving the query builder downstream with far
                // less to work with after filtering those back out.
                //
                // News = information-first. Analogies belong in educational content only;
                // for news tone, treat every scene (including analogy-role) as a concept
                // scene so simile vehicles never reach the visual pipeline.
                var isNews = request.Tone.Equals("news", StringComparison.OrdinalIgnoreCase);
                var isAnalogyScene = !isNews && string.Equals(s.Role, "analogy", StringComparison.OrdinalIgnoreCase);
                var effectiveNarration = isAnalogyScene
                    ? s.Narration
                    : SceneVideoQueryBuilder.RemoveAnalogySentences(s.Narration);

                var visualIntent = ResolveVisualIntent(
                    request.Topic,
                    s.Role,
                    effectiveNarration,
                    s.VisualDescription,
                    s.VisualIntent,
                    visualType);

                // An upstream-seeded stock query can carry the same analogy-vehicle drift as
                // narration/visual intent ("coffee shop privacy conversation") — feeding that
                // into VisualEntityAgent.Extract would pollute objectSeed with vehicle nouns
                // for non-Analogy scenes. ExistingStockQuery is non-nullable, so suppress with
                // string.Empty rather than null (functionally identical for Extract's keyword
                // scan, and avoids introducing a nullability warning).
                var effectiveExistingStockQuery =
                    isAnalogyScene || !SceneVideoQueryBuilder.ReadsLikeAnalogyVehicle(s.StockSearchQuery)
                        ? s.StockSearchQuery
                        : string.Empty;

                // Phase 2: extract visible objects first, then build stock query from those objects.
                var entity = visualEntityAgent.Extract(new VisualEntityRequest(
                    Topic: request.Topic,
                    Narration: effectiveNarration,
                    VisualIntent: visualIntent,
                    ExistingStockQuery: effectiveExistingStockQuery,
                    AiImagePrompt: s.AiImagePrompt,
                    ResearchContext: request.ResearchContext,
                    ResearchSources: request.ResearchSources ?? []));

                var objectSeed = string.Join(" ", entity.VisibleObjects);
                var stockQuery = SceneVideoQueryBuilder.Build(
                    request.Topic,
                    s.Role,
                    visualIntent,
                    objectSeed,
                    s.Narration,
                    s.AiImagePrompt);
                // Ground the AI prompt in the corrected concept query and analogy-cleaned
                // narration/seed query — otherwise a non-Analogy scene's AI image could still
                // be steered toward the analogy's vehicle ("coffee shop") via raw narration.
                var aiPrompt = SceneVideoQueryBuilder.BuildImagePrompt(
                    request.Topic,
                    s.Role,
                    s.AiImagePrompt,
                    stockQuery,
                    effectiveNarration);

                return new VisualStoryboardScene(
                    SceneNumber: s.SceneNumber,
                    Narration: s.Narration,
                    VisualType: visualType,
                    VisualIntent: visualIntent,
                    ScreenText: ResolveScreenText(s.SceneDisplayText, s.Narration),
                    AiImagePrompt: aiPrompt,
                    StockSearchQuery: stockQuery,
                    Motion: ResolveMotion(s.Role, visualType),
                    Transition: ResolveTransition(s.Role));
            })
            .ToList();

        return Task.FromResult(new VisualStoryboardResponse(
            Topic: request.Topic,
            Tone: request.Tone,
            Scenes: scenes));
    }

    private static string ResolveVisualType(string topic, string tone, string role, string narration, string visualDescription)
    {
        var text = $"{topic} {tone} {role} {narration} {visualDescription}".ToLowerInvariant();
        var isNews = tone.Equals("news", StringComparison.OrdinalIgnoreCase);
        var isTutorial = tone.Equals("educational", StringComparison.OrdinalIgnoreCase)
            || tone.Equals("mentor", StringComparison.OrdinalIgnoreCase)
            || tone.Equals("eli5", StringComparison.OrdinalIgnoreCase)
            || tone.Equals("feynman", StringComparison.OrdinalIgnoreCase)
            || tone.Equals("youtube", StringComparison.OrdinalIgnoreCase)
            || ContainsAny(text, "tutorial", "learn", "explain", "step", "how to");
        var isTechnicalExplainer = ContainsAny(text,
            "rag", "retrieval augmented generation", "metadata filtering", "metadata filter",
            "data filtering", "vector database", "embedding", "semantic search",
            "retrieval", "query", "search results", "chatbot", "llm", "api", "json");

        // Force workflow visuals for AI/prompt-interaction educational scenes.
        if (ContainsAny(text,
                "dynamic prompting", "prompt refinement", "refine prompt", "ai interaction",
                "chatbot", "conversation with ai", "prompt -> ai", "real-time adaptation", "feedback loop"))
            return "workflow_diagram";

        // Hook policy:
        // - News: editorial/opening real-world visual
        // - Tutorials/technical: concrete explainer visual (not random portrait)
        if (role.Equals("Hook", StringComparison.OrdinalIgnoreCase))
        {
            if (isNews) return "stock_video";
            if (ContainsAny(text, "dashboard", "ui", "interface", "app", "product", "tool"))
                return "product_ui_mockup";
            return "explainer_diagram";
        }

        if (ContainsAny(text, "diagram", "architecture", "flow", "pipeline", "workflow"))
            return "workflow_diagram";
        if (ContainsAny(text, "metadata filtering", "metadata filter", "data filtering", "retrieval", "query", "search results"))
            return "workflow_diagram";
        if (ContainsAny(text, "website", "landing page", "browser", "screenshot"))
            return "website_screenshot";
        if (ContainsAny(text, "dashboard", "ui", "interface", "product", "app", "tool"))
            return "product_ui_mockup";
        if (ContainsAny(text, "before", "after", "compare", "comparison"))
            return "text_callout";
        if (ContainsAny(text, "brand", "logo", "campaign", "mockup"))
            return "brand_mockup";
        if ((isTutorial || isTechnicalExplainer)
            && ContainsAny(text, "json", "api", "rag", "agent", "database", "embedding", "architecture", "prompt", "metadata", "filtering", "retrieval"))
            return "explainer_diagram";
        if (ContainsAny(text, "office", "meeting", "classroom", "street", "factory", "newsroom", "interview"))
            return "stock_video";

        // No specific visual signal detected — defer to the role/scene-position-based asset
        // model in VideoController.GetAssetModel (which already mixes real video footage into
        // middle scenes) rather than declaring "product_ui_mockup". ResolveStoryboardAssetModel
        // treats product_ui_mockup as an EXPLICIT storyboard instruction and forcibly converts
        // it to a synthetic image model — using it as a catch-all default silently discarded
        // every scene's chance at real stock video, which is why generated videos showed only
        // images. "stock_video" has no override case there, so GetAssetModel's choice survives
        // (still guarded by IsAbstractTechnicalScene for genuinely abstract technical content).
        return "stock_video";
    }

    /// <summary>
    /// Builds a concrete visual instruction so each scene says what to show
    /// (not only what to narrate), reducing portrait/cinematic drift.
    /// </summary>
    private static string ResolveVisualIntent(
        string topic,
        string role,
        string narration,
        string visualDescription,
        string existingVisualIntent,
        string visualType)
    {
        // An upstream-provided visual intent is normally the richest, most specific
        // description available — keep it. The one case worth correcting: a non-Analogy
        // scene whose visual intent describes the analogy's vehicle ("people talking
        // privately in a coffee shop") instead of the concept it explains. Detecting that
        // specific drift — rather than rebuilding every scene's intent from the generic
        // templates below — preserves the specificity of the many existing visual intents
        // that have nothing to do with analogies.
        var isAnalogyScene = role.Equals("Analogy", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(existingVisualIntent)
            && (isAnalogyScene || !SceneVideoQueryBuilder.ReadsLikeAnalogyVehicle(existingVisualIntent)))
            return existingVisualIntent;

        var text = $"{topic} {role} {narration} {visualDescription}".ToLowerInvariant();
        if (visualType.Equals("workflow_diagram", StringComparison.OrdinalIgnoreCase))
        {
            if (ContainsAny(text, "prompt", "ai interaction", "conversation", "refine", "feedback"))
                return "User writes prompt, AI responds, user refines prompt, output quality improves in a visible loop.";
            return "Step-by-step workflow showing input, processing, and improved output.";
        }

        if (visualType.Equals("explainer_diagram", StringComparison.OrdinalIgnoreCase))
            return "Clean explainer diagram with labeled blocks and arrows matching the narrated concept.";

        if (visualType.Equals("product_ui_mockup", StringComparison.OrdinalIgnoreCase))
            return "Modern software UI scene with dashboard elements directly matching the narrated feature.";

        return visualDescription;
    }

    private static string ResolveScreenText(string sceneDisplayText, string narration)
    {
        if (!string.IsNullOrWhiteSpace(sceneDisplayText))
            return sceneDisplayText.Trim();

        var words = narration
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(6);
        return string.Join(" ", words);
    }

    private static string ResolveMotion(string role, string visualType) => role switch
    {
        "Hook" => "slow zoom in",
        "Concept" or "Mechanics" => visualType == "explainer_diagram" ? "pan left to right" : "slow zoom in",
        "Examples" => "subtle parallax",
        "Takeaways" => "hold steady",
        "CTA" => "slow zoom out",
        _ => "slow zoom in"
    };

    private static string ResolveTransition(string role) => role switch
    {
        "Hook" => "cut",
        "Concept" or "Mechanics" => "swipe",
        "Examples" => "crossfade",
        "Takeaways" => "crossfade",
        "CTA" => "fade to black",
        _ => "crossfade"
    };

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
}
