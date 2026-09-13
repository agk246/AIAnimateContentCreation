namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Visual;

/// <summary>
/// Default implementation for scene-level stock query and image prompt generation.
/// </summary>
public sealed class VisualPromptStrategy : IVisualPromptStrategy
{
    private static readonly char[] QuerySplitChars = [' ', ':', ',', '.', ';', '(', ')', '-', '>', '/'];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "of", "in", "on", "at", "to", "for", "with", "by", "showing",
        "diagram", "flowchart", "illustration", "scene", "image", "person", "people", "man", "woman",
        "viewer", "learns", "core", "idea", "visual", "description"
    };

    private static readonly Dictionary<string, string> CompanyVisualHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google"] = "google campus office signage",
        ["microsoft"] = "microsoft campus office signage",
        ["openai"] = "ai company office newsroom",
        ["amazon"] = "amazon campus office signage",
        ["meta"] = "meta campus office signage",
        ["apple"] = "apple campus office signage",
        ["nvidia"] = "nvidia campus office signage"
    };

    // Semantic technology -> concrete visual noun tags for stock engines.
    private static readonly Dictionary<string, string> ConceptVisualMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rag metadata filtering"] = "software dashboard metadata filter results",
        ["metadata filtering"] = "software dashboard metadata filter results",
        ["metadata filters"] = "software dashboard metadata filter results",
        ["metadata filter"] = "software dashboard metadata filter results",
        ["data filtering"] = "analytics dashboard filter results screen",
        ["semantic search"] = "search results dashboard database",
        ["information retrieval"] = "search results dashboard database",
        ["query filtering"] = "search filter dashboard screen",
        ["rag"] = "database search retrieval dashboard",
        ["retrieval augmented generation"] = "database search retrieval dashboard",
        ["vector database"] = "server rack cloud database",
        ["pinecone"] = "cloud server cluster storage",
        ["milvus"] = "network server flashing lights",
        ["embedding"] = "digital binary code screen",
        ["embeddings"] = "digital binary code screen",
        ["retrieval"] = "server network query",
        ["chunking"] = "document blocks data pipeline"
    };

    public string BuildStockQuery(string role, string visualDesc, string topic, string coreIdea)
    {
        var normalizedRole = NormalizeRole(role);

        var roleHint = normalizedRole switch
        {
            "Hook" => "breaking news",
            "Problem" => "incident risk",
            "Concept" => "system diagram",
            "Mechanics" => "process workflow",
            "Deep Dive" => "internal system",
            "Examples" => "real product usage",
            "Impact" => "business impact",
            "Takeaways" => "summary board",
            _ => string.Empty
        };

        var words = $"{topic} {coreIdea} {visualDesc} {roleHint}"
            .Split(QuerySplitChars, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim())
            .Where(w => !StopWords.Contains(w) && w.Length > 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();

        var baseQuery = words.Length >= 2
            ? string.Join(" ", words).ToLowerInvariant()
            : $"{topic} {coreIdea} {roleHint}".ToLowerInvariant();

        return ExpandEntitySpecificQuery(baseQuery, topic, coreIdea, visualDesc, normalizedRole);
    }

    public string BuildNewsStockQuery(string role, string visualDesc, string topic, string coreIdea, string narration)
    {
        var normalizedRole = NormalizeRole(role);
        var combined = $"{topic} {coreIdea} {narration} {visualDesc}";
        var company = DetectCompanyHint(combined);
        var companyPrefix = !string.IsNullOrWhiteSpace(company)
            ? $"{company} {CompanyVisualHints[company]} "
            : string.Empty;

        var roleQuery = normalizedRole switch
        {
            "Hook" => "breaking newsroom",
            "What Happened" => "corporate press briefing",
            "Key Facts" => "investigation documents",
            "Why It Matters" => "company operations",
            "Potential Impact" => "market reaction",
            "Concerns / Limitations" => "compliance review",
            "CTA" => "newsroom closing",
            _ => "news update"
        };

        var marketFocused = ContainsAny(combined,
            ["stock", "market", "shares", "nasdaq", "valuation", "trading"]);
        if (normalizedRole.Equals("Key Facts", StringComparison.OrdinalIgnoreCase) && marketFocused)
            roleQuery = "market chart";

        var contextWords = combined
            .Split(QuerySplitChars, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2);

        return $"{companyPrefix}{roleQuery} {string.Join(' ', contextWords)}".ToLowerInvariant();
    }

    public string BuildAiPrompt(string role, string visualDesc, string topic, string coreIdea, string imageModel, int sceneNumber, string[] keyEntities)
    {
        var normalizedRole = NormalizeRole(role);
        var entityHint = keyEntities.Length > 0 ? string.Join(", ", keyEntities.Take(3)) : topic;
        var basePrompt = imageModel switch
        {
            "studio-3d" or "pixar-3d" => BuildStudioPrompt(normalizedRole, visualDesc, entityHint, sceneNumber),
            "cinematic" or "cinematic-fast" => BuildCinematicPrompt(normalizedRole, visualDesc, entityHint, sceneNumber),
            var m when m.StartsWith("pollinations", StringComparison.OrdinalIgnoreCase)
                    || m is "gpt-image-1" or "gpt-image-1-mini" or "dall-e-3"
                => BuildIllustrationPrompt(normalizedRole, visualDesc, entityHint, sceneNumber),
            _ => string.IsNullOrWhiteSpace(visualDesc) ? $"{topic} {coreIdea}" : visualDesc,
        };

        return ExpandEntitySpecificPrompt(basePrompt, topic, coreIdea, normalizedRole);
    }

    public string BuildNewsAiPrompt(string role, string visualDesc, string topic, string coreIdea, string narration, int sceneNumber, string[] keyEntities)
    {
        var normalizedRole = NormalizeRole(role);
        var entityHint = keyEntities.Length > 0 ? string.Join(", ", keyEntities.Take(3)) : topic;
        var company = DetectCompanyHint($"{topic} {coreIdea} {narration} {entityHint}");
        var companyDirective = !string.IsNullOrWhiteSpace(company)
            ? $"Anchor scene to {company} company context with recognizable environment and products relevant to the story."
            : "Anchor scene to the named organization in the story context.";

        var roleDirection = normalizedRole switch
        {
            "Hook" => "Breaking-news editorial frame with real-world context.",
            "What Happened" => "Show concrete event moment in realistic corporate or legal setting tied to the company.",
            "Key Facts" => "Evidence-focused frame with documents, timeline, and official briefing context tied to the event.",
            "Why It Matters" => "Real users or businesses affected by the change.",
            "Potential Impact" => "Near-future consequence visualized through realistic operations or markets.",
            "Concerns / Limitations" => "Balanced risk frame showing constraints, policy, compliance, or uncertainty.",
            "CTA" => "Clean newsroom-style closing frame.",
            _ => "Editorial news-style realistic frame."
        };

        return $"{visualDesc}. {roleDirection} Subject: {entityHint}. Scene {sceneNumber}. " +
               $"{companyDirective} " +
               "Photorealistic editorial news image, natural lighting, documentary composition, no fantasy style, no unrelated brands. " +
               $"Narration context: {narration}";
    }

    public string EnrichStockQuery(string query, string[] entities, string narration)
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

    private static string NormalizeRole(string role) => (role ?? string.Empty).Replace("’", "'", StringComparison.Ordinal).Trim();

    private static string BuildStudioPrompt(string role, string visualDesc, string entityHint, int sceneNumber) =>
        $"{visualDesc}. {BuildRoleVisualDirection(role)} Subject: {entityHint}. Scene {sceneNumber}. " +
        "Expressive 3D educational illustration in realistic technology environments with distinct scene composition.";

    private static string BuildCinematicPrompt(string role, string visualDesc, string entityHint, int sceneNumber) =>
        $"{visualDesc}. {BuildRoleVisualDirection(role)} Subject: {entityHint}. Scene {sceneNumber}. " +
        "Cinematic photorealistic frame with unique subject, setting, and composition. Show specific object, system step, or consequence being explained.";

    private static string BuildIllustrationPrompt(string role, string visualDesc, string entityHint, int sceneNumber) =>
        $"{visualDesc}. {BuildRoleIllustrationDirection(role)} Subject: {entityHint}. Scene {sceneNumber}. " +
        "Abstract concept art with strong visual metaphor and clean composition tied to the exact teaching point.";

    private static string BuildRoleIllustrationDirection(string role) => role switch
    {
        "Hook" => "Eye-catching concept art that telegraphs high stakes instantly.",
        "Problem" => "Dramatic tension illustration showing the core conflict.",
        "Analogy" => "Metaphor visual where analogy object maps the concept clearly.",
        "Concept" => "Diagram-style illustration breaking down main components.",
        "Mechanics" => "Process-flow illustration with clear directional motion.",
        "Examples" => "Real-world application anchored by recognizable context.",
        "Deep Dive" => "Close-up conceptual art focused on internal mechanism.",
        "Impact" => "Data-driven visual communicating scale or consequence.",
        "What's Next" => "Roadmap illustration with progression energy.",
        "Takeaways" => "Summary visual with distinct icons and concise layout.",
        "Next Step" => "Action-focused illustration with strong directional cue.",
        "CTA" => "High-contrast closing illustration with clear call-to-action.",
        _ => "Clear conceptual illustration with unambiguous visual message."
    };

    private static string BuildRoleVisualDirection(string role) => role switch
    {
        "Hook" => "Bold editorial hero frame with visible stakes",
        "Problem" => "Operational tension scene with realistic system strain",
        "Analogy" => "Real-world analogy object in action",
        "Concept" => "Technology explainer scene showing components clearly",
        "Mechanics" => "Process scene showing handoffs between concrete system parts",
        "Examples" => "Real usage scene with specific product or platform context",
        "Deep Dive" => "Focused close explanatory scene centered on one internal mechanism",
        "What's Next" => "Forward-looking roadmap scene with progression",
        "Takeaways" => "Summary scene with distinct layout and clear context",
        "Next Step" => "Action-oriented single-step visual",
        "CTA" => "Closing frame with strong call-to-action",
        _ => "Distinct educational technology scene with clear focal subject"
    };

    private static string ExpandEntitySpecificQuery(string query, string topic, string coreIdea, string visualDesc, string role)
    {
        var combined = $"{topic} {coreIdea} {visualDesc}";
        var mappedConcept = ResolveConceptVisualMapping(combined);
        if (!string.IsNullOrWhiteSpace(mappedConcept))
            return $"{mappedConcept} {query}".ToLowerInvariant();

        var companyHint = DetectCompanyHint(combined);
        if (!string.IsNullOrWhiteSpace(companyHint))
            return $"{companyHint} {CompanyVisualHints[companyHint]} {role} {query}".ToLowerInvariant();

        return query;
    }

    private static string ExpandEntitySpecificPrompt(string prompt, string topic, string coreIdea, string role)
    {
        var combined = $"{topic} {coreIdea}";
        var mappedConcept = ResolveConceptVisualMapping(combined);
        if (!string.IsNullOrWhiteSpace(mappedConcept))
        {
            return $"{prompt} Use concrete visual anchors: {mappedConcept}. " +
                   "Show labeled components and directional flow; avoid generic office-only composition.";
        }

        var companyHint = DetectCompanyHint(combined);
        if (!string.IsNullOrWhiteSpace(companyHint))
        {
            return $"{prompt} Keep scene grounded in {companyHint} company context and relevant product/business environment.";
        }

        return prompt;
    }

    private static string ResolveConceptVisualMapping(string text)
    {
        foreach (var kvp in ConceptVisualMappings)
        {
            if (text.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                return kvp.Value;
        }

        return string.Empty;
    }

    private static bool ContainsAny(string text, IEnumerable<string> keywords) =>
        keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

    private static string DetectCompanyHint(string text)
    {
        foreach (var kvp in CompanyVisualHints)
        {
            if (text.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                return kvp.Key;
        }

        return string.Empty;
    }
}
