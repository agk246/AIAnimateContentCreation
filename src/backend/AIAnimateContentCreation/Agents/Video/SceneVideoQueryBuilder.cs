using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.Video;

/// <summary>
/// Builds compact, concrete stock-video queries from scene content.
/// Keeps query/prompt heuristics out of controllers so orchestration stays clean.
/// </summary>
public static class SceneVideoQueryBuilder
{
    private static readonly Dictionary<string, string> CategoryTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["coding"] = "developer coding vscode laptop",
        ["ai"] = "developer ai chat interface laptop",
        ["cloud"] = "server room datacenter network",
        ["business"] = "team meeting office presentation",
        ["healthcare"] = "doctor patient hospital monitor",
        ["education"] = "teacher student classroom whiteboard",
        ["news"] = "newsroom anchor studio breaking news"
    };
    
    private static readonly Dictionary<string, string> CategoryFallbackTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["coding"] = "software engineer laptop",
        ["ai"] = "chatbot conversation screen",
        ["cloud"] = "server rack datacenter",
        ["business"] = "team office discussion",
        ["healthcare"] = "hospital doctor patient",
        ["education"] = "classroom teacher students",
        ["news"] = "reporter newsroom broadcast"
    };

    private static readonly Dictionary<string, string> CategoryAlternativeTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["coding"] = "programmer terminal screen",
        ["ai"] = "ai assistant laptop workflow",
        ["cloud"] = "network servers monitoring",
        ["business"] = "office strategy meeting",
        ["healthcare"] = "medical monitor clinic",
        ["education"] = "study desk learning",
        ["news"] = "breaking news studio"
    };

    private static readonly HashSet<string> StockNoiseWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "illustration","cartoon","anime","drawing","render","3d","pixar","poster",
        "image","photo","picture","visual","showing","depicting","whimsical",
        "colorful","cute","friendly","graphic"
    };

    // Terms that often drift results to unrelated entertainment/night clips.
    private static readonly HashSet<string> DriftWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "cinematic","dramatic","moody","performance","concert","guitar","stage","club","nightlife","dance","dj","music",
        "portrait","fashion","editorial","beauty","model","glamour"
    };

    private static readonly HashSet<string> QueryStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a","an","the","of","in","on","at","to","for","with","by","from","and","or","but",
        "this","that","these","those","is","are","was","were","be","been","being",
        "showing","depicting","illustrating","featuring","scene","image","photo"
    };
    
    // Abstract terms that are semantically valid but weak for stock engines.
    private static readonly HashSet<string> AbstractQueryWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "technology","innovation","capability","capabilities","solution","system","platform","interaction","interactions",
        "future","advanced","intelligence"
    };

    // A small allow-list of camera-visible nouns that perform well on stock providers.
    private static readonly HashSet<string> VisibleObjectWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "developer","coding","laptop","screen","monitor","keyboard","chatbot","conversation","server","rack",
        "datacenter","terminal","repository","vscode","office","team","meeting","classroom","doctor","patient"
    };

    // Technology concept -> concrete camera-visible words.
    private static readonly Dictionary<string, string> ConceptVisualMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["prompt security"] = "person using ai chatbot security",
        ["secure prompt"] = "secure ai chat conversation",
        ["prompt injection"] = "developer testing ai chatbot",
        ["ai safety prompt"] = "ai assistant laptop cybersecurity",
        ["dynamic prompting"] = "developer typing ai chat interface",
        ["dynamic prompt"] = "developer typing ai chat interface",
        ["prompt engineering"] = "laptop ai prompt editor",
        ["ai interaction"] = "person using ai chat screen",
        ["ai interactions"] = "person using ai chat screen",
        ["real-time adaptation"] = "live dashboard updates monitor",
        ["real time adaptation"] = "live dashboard updates monitor",
        ["story refinement"] = "before after text comparison",
        ["ai conversations"] = "chat bubbles laptop interface",
        ["ai conversation"] = "chat bubbles laptop interface",
        ["rag"] = "datacenter server retrieval dashboard",
        ["vector database"] = "server rack cloud database",
        ["embedding"] = "binary code screen developer",
        ["api"] = "code editor api response json",
        ["json"] = "code editor json response"
    };

    /// <summary>Builds a search query for a scene model.</summary>
    public static string Build(string? topic, AIAnimateContentCreation.Models.Scene scene) =>
        Build(topic, scene.VisualIntent, scene.StockSearchQuery, scene.Narration, scene.AiImagePrompt);

    /// <summary>
    /// Returns normalized scene category from free-form text context.
    /// </summary>
    public static string GetSceneCategory(string? source) =>
        DetectSceneCategory(source ?? string.Empty);

    /// <summary>
    /// Builds primary/fallback/alternative stock queries for robust asset retrieval.
    /// </summary>
    public static SceneQueryVariants BuildVariants(string? topic, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt)
    {
        var source = $"{topic} {visualIntent} {stockSearchQuery} {narration} {aiImagePrompt}";
        var category = DetectSceneCategory(source);
        var primary = Build(topic, visualIntent, stockSearchQuery, narration, aiImagePrompt);
        var fallback = CategoryFallbackTemplates[category];
        var alternative = CategoryAlternativeTemplates[category];
        return new SceneQueryVariants(primary, fallback, alternative);
    }

    /// <summary>Builds a topic-aware search query from raw scene fields.</summary>
    public static string Build(string? topic, string? stockSearchQuery, string? narration, string? aiImagePrompt) =>
        Build(topic, visualIntent: null, stockSearchQuery, narration, aiImagePrompt);

    /// <summary>Builds a topic-aware search query from raw scene fields.</summary>
    public static string Build(string? topic, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt)
    {
        // Phase 1 priority: Narration -> Visual Intent -> Stock Query.
        // Visual intent carries explicit "what to show" guidance and should steer retrieval first.
        var source = $"{topic} {visualIntent} {stockSearchQuery} {narration} {aiImagePrompt}";
        var category = DetectSceneCategory(source);
        var categoryTemplate = CategoryTemplates[category];

        // Phase 3: category template as a strong baseline.
        // If category is clear and concept mapping does not trigger, template still anchors to domain visuals.
        foreach (var kv in ConceptVisualMappings)
        {
            if (source.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))
                return kv.Value;
        }

        var topicKeywords = ExtractKeywords(topic).Take(3);
        var sceneKeywords = ExtractPriorityKeywords(visualIntent, stockSearchQuery, narration, aiImagePrompt).Take(5);

        var keywords = topicKeywords
            .Concat(ExtractKeywords(categoryTemplate).Take(3))
            .Concat(sceneKeywords)
            .Where(k => !DriftWords.Contains(k))
            .Where(k => !QueryStopWords.Contains(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        if (keywords.Count < 2)
            return ResolveGenericVisualContext(topic);

        var built = string.Join(" ", keywords).ToLowerInvariant();
        return EnsureConcreteStockQuery(source, built);
    }

    /// <summary>
    /// Builds AI-image prompt text that includes narration intent so visuals follow spoken content.
    /// </summary>
    public static string BuildImagePrompt(string? topic, string? aiImagePrompt, string? stockSearchQuery, string? narration)
    {
        var basePrompt = !string.IsNullOrWhiteSpace(aiImagePrompt)
            ? aiImagePrompt.Trim()
            : Build(topic, visualIntent: null, stockSearchQuery, narration, aiImagePrompt);

        var narrationFocus = string.Join(" ",
            ExtractKeywords(narration)
                .Where(k => !DriftWords.Contains(k))
                .Take(6));

        if (string.IsNullOrWhiteSpace(narrationFocus))
            return basePrompt;

        return $"{basePrompt}. Focus on: {narrationFocus}. Keep subject concrete and context-specific.";
    }

    /// <summary>
    /// Derives a minimal fallback query from verbose prompts for stock provider retries.
    /// </summary>
    public static string ExtractFallbackQuery(string prompt)
    {
        var keywords = prompt
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !QueryStopWords.Contains(w) && w.Length > 2)
            .Take(3);
        var result = string.Join(" ", keywords);
        return string.IsNullOrWhiteSpace(result) ? prompt.Split(' ').First() : result;
    }

    /// <summary>
    /// Scores query quality for stock-search suitability.
    /// </summary>
    public static QueryQualityScore ScoreQueryQuality(string? query)
    {
        var terms = (query ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().ToLowerInvariant())
            .ToList();

        var visibleObjectCount = terms.Count(t => VisibleObjectWords.Contains(t));
        var abstractWordCount = terms.Count(t => AbstractQueryWords.Contains(t));
        var isSearchable = visibleObjectCount >= 2 && abstractWordCount <= 1;

        return new QueryQualityScore
        {
            VisibleObjectCount = visibleObjectCount,
            AbstractWordCount = abstractWordCount,
            IsSearchable = isSearchable
        };
    }

    private static IEnumerable<string> ExtractKeywords(params string?[] fields)
    {
        return fields
            .SelectMany(f => (f ?? string.Empty)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Trim().Trim(',', '.', ':', ';', '!', '?', '"', '\'', '(', ')', '[', ']'))
                .Where(w => w.Length > 2 && !StockNoiseWords.Contains(w)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(14);
    }

    private static IEnumerable<string> ExtractPriorityKeywords(string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt)
    {
        var intent = ExtractKeywords(visualIntent).Take(4);
        var primary = ExtractKeywords(stockSearchQuery).Take(4);
        var secondary = ExtractKeywords(narration, aiImagePrompt).Take(6);
        return intent.Concat(primary).Concat(secondary).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string ResolveGenericVisualContext(string? topic)
    {
        var t = topic?.ToLowerInvariant() ?? string.Empty;

        if (t.Contains("ai") || t.Contains("agent") || t.Contains("prompt"))
            return "ai software workflow dashboard";

        if (t.Contains("dotnet") || t.Contains("api") || t.Contains("code"))
            return "software developer coding monitor";

        if (t.Contains("cloud") || t.Contains("azure"))
            return "cloud server datacenter";

        if (t.Contains("business") || t.Contains("team"))
            return "business team meeting office";

        return "technology office computer";
    }

    /// <summary>
    /// Phase 3 category detection for scene-level query templating.
    /// Keeps category vocabulary short and camera-visible.
    /// </summary>
    private static string DetectSceneCategory(string source)
    {
        var s = source.ToLowerInvariant();

        if (ContainsAny(s, "vscode", "code", "coding", "git", "repository", "terminal", "debug", "developer"))
            return "coding";
        if (ContainsAny(s, "ai", "prompt", "llm", "agent", "chatbot", "model", "openai"))
            return "ai";
        if (ContainsAny(s, "cloud", "aws", "azure", "gcp", "datacenter", "server", "kubernetes"))
            return "cloud";
        if (ContainsAny(s, "business", "company", "team", "meeting", "sales", "strategy"))
            return "business";
        if (ContainsAny(s, "health", "healthcare", "hospital", "doctor", "patient", "medical"))
            return "healthcare";
        if (ContainsAny(s, "education", "student", "teacher", "classroom", "tutorial", "course", "learn"))
            return "education";
        if (ContainsAny(s, "news", "breaking", "report", "journalist", "headline", "press"))
            return "news";
        if (ContainsAny(s, "security", "secure", "cybersecurity", "safety", "prompt injection"))
            return "ai";

        // default: AI is the most common product mode in this app's current use cases.
        return "ai";
    }

    private static bool ContainsAny(string source, params string[] terms) =>
        terms.Any(t => source.Contains(t, StringComparison.Ordinal));

    private static string EnsureConcreteStockQuery(string source, string query)
    {
        var terms = query
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !AbstractQueryWords.Contains(t))
            .ToList();

        // Avoid abstract-only queries like "ai interaction technology".
        if (terms.Count < 3)
        {
            var s = source.ToLowerInvariant();
            if (s.Contains("prompt") || s.Contains("conversation") || s.Contains("chat"))
                return "developer typing ai chatbot laptop";
            if (s.Contains("api") || s.Contains("json") || s.Contains("code"))
                return "developer coding api json monitor";
        }

        var cleaned = terms.Count == 0 ? query : string.Join(" ", terms);
        var quality = ScoreQueryQuality(cleaned);
        if (quality.IsSearchable)
            return cleaned;

        var s2 = source.ToLowerInvariant();
        if (s2.Contains("prompt") && (s2.Contains("security") || s2.Contains("safe") || s2.Contains("cyber")))
            return "person using ai chatbot security";
        if (s2.Contains("server") || s2.Contains("cloud") || s2.Contains("database"))
            return "server rack datacenter monitor";
        if (s2.Contains("chat") || s2.Contains("prompt") || s2.Contains("ai"))
            return "chatbot conversation screen laptop";
        return "developer coding laptop screen";
    }
}
