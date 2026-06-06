using AIAnimateContentCreation.Agents.Video;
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
                var visualIntent = ResolveVisualIntent(
                    request.Topic,
                    s.Role,
                    s.Narration,
                    s.VisualDescription,
                    s.VisualIntent,
                    visualType);
                // Phase 2: extract visible objects first, then build stock query from those objects.
                var entity = visualEntityAgent.Extract(new VisualEntityRequest(
                    Topic: request.Topic,
                    Narration: s.Narration,
                    VisualIntent: visualIntent,
                    ExistingStockQuery: s.StockSearchQuery,
                    AiImagePrompt: s.AiImagePrompt,
                    ResearchContext: request.ResearchContext,
                    ResearchSources: request.ResearchSources ?? []));

                var objectSeed = string.Join(" ", entity.VisibleObjects);
                var stockQuery = SceneVideoQueryBuilder.Build(
                    request.Topic,
                    visualIntent,
                    objectSeed,
                    s.Narration,
                    s.AiImagePrompt);
                var aiPrompt = SceneVideoQueryBuilder.BuildImagePrompt(
                    request.Topic,
                    s.AiImagePrompt,
                    s.StockSearchQuery,
                    s.Narration);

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
        if (ContainsAny(text, "website", "landing page", "browser", "screenshot"))
            return "website_screenshot";
        if (ContainsAny(text, "dashboard", "ui", "interface", "product", "app", "tool"))
            return "product_ui_mockup";
        if (ContainsAny(text, "before", "after", "compare", "comparison"))
            return "text_callout";
        if (ContainsAny(text, "brand", "logo", "campaign", "mockup"))
            return "brand_mockup";
        if (isTutorial && ContainsAny(text, "json", "api", "rag", "agent", "database", "embedding", "architecture", "prompt"))
            return "explainer_diagram";
        if (ContainsAny(text, "office", "meeting", "classroom", "street", "factory", "newsroom", "interview"))
            return "stock_video";
        return "product_ui_mockup";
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
        if (!string.IsNullOrWhiteSpace(existingVisualIntent))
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
