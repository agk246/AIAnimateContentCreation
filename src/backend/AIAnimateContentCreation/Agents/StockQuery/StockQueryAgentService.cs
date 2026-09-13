using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.StockQuery;

/// <summary>
/// Builds and evaluates stock-search queries from scene context.
/// </summary>
public interface IStockQueryAgent
{
    string Build(string? topic, string? role, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt);
    string BuildImagePrompt(string? topic, string? role, string? aiImagePrompt, string? stockSearchQuery, string? narration);
    SceneQueryVariants BuildVariants(string? topic, string? role, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt);
    QueryQualityScore ScoreQueryQuality(string? query);
    string GetSceneCategory(string? source);
    string ExtractFallbackQuery(string prompt);

    /// <summary>
    /// Logs semantic match quality between scene text and generated query and
    /// auto-strengthens weak queries before asset fetch.
    /// </summary>
    string TuneAndLogSceneQuery(string phase, int sceneIndex, string role, string model, string? topic, string? visualIntent, string? narration, string? aiImagePrompt, string query);

    string ResolveSceneCategory(string? topic, string? narration, string? stockQuery, string? role);
    (int VisibleObjectCount, int AbstractWordCount, bool IsSearchable) ResolveQueryQuality(string? stockQuery);
    bool IsStockLikeModel(string model);
}

/// <summary>
/// Quality score for stock search query validation.
/// </summary>
public sealed class QueryQualityScore
{
    public int VisibleObjectCount { get; init; }
    public int AbstractWordCount { get; init; }
    public bool IsSearchable { get; init; }
}

/// <summary>
/// Multi-query strategy for stock retrieval.
/// </summary>
public sealed record SceneQueryVariants(
    string PrimaryQuery,
    string FallbackQuery,
    string AlternativeQuery);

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
        ["news"] = "newsroom anchor studio breaking news",
        // Neutral catch-all for scenes that don't match any known domain — keeps
        // unrelated narrations (e.g. "a person walks through a modern city") from
        // being forced into AI-themed footage just because "ai" was the old default.
        ["general"] = "person working modern office computer"
    };

    // Fallback/alternative frame the same category from a different subject + action +
    // object + environment than CategoryTemplates (the primary), so retries pull visually
    // distinct footage instead of near-duplicates of the primary shot.
    private static readonly Dictionary<string, string> CategoryFallbackTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["coding"] = "engineer reviewing code monitor screen",
        ["ai"] = "person typing chatbot conversation screen",
        ["cloud"] = "engineer monitoring server racks datacenter",
        ["business"] = "office team reviewing analytics dashboard",
        ["healthcare"] = "nurse checking patient monitor hospital",
        ["education"] = "student practicing coding classroom computer",
        ["news"] = "reporter presenting news broadcast studio",
        ["general"] = "professional using laptop office"
    };

    private static readonly Dictionary<string, string> CategoryAlternativeTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["coding"] = "programmer debugging terminal screen office",
        ["ai"] = "developer testing chatbot security laptop",
        ["cloud"] = "technician inspecting server rack network",
        ["business"] = "team discussing strategy office whiteboard",
        ["healthcare"] = "doctor reviewing patient scans clinic",
        ["education"] = "teacher explaining lesson whiteboard classroom",
        ["news"] = "anchor presenting breaking news broadcast",
        ["general"] = "person reviewing documents workspace"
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
        "future","advanced","intelligence","transformation","transformations",
        "metadata","filtering","filter","filters","retrieval","relevant","information",
        // figurative words with no camera-visible referent in tech/news content
        "magic","magical","imagine","imagination","awesome","cool","instantly","appear","appears"
    };

    // Concrete "scene-setting" nouns that recur in illustrative analogies narration uses to
    // explain a concept (e.g. "imagine a private conversation in a busy coffee shop" to
    // explain AI prompt privacy). They read fine for the Analogy-role scene that owns that
    // framing, but for any other role they hijack the query toward the analogy's setting
    // instead of the concept being explained — "busy coffee shop privacy" instead of
    // "employee typing secure ai prompt laptop". Suppressed unless the scene IS the analogy.
    private static readonly HashSet<string> AnalogyVehicleWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "coffee","shop","cafe","café","restaurant","kitchen","garden","library","park",
        "playground","neighborhood","neighbor","neighbors","friend","friends","stranger",
        "strangers","conversation","chatting","chat","gathering","party","diner","bakery",
        "barista","table","booth"
    };

    // Phrases that introduce an illustrative analogy mid-narration (e.g. "imagine ordering
    // a drink at a busy coffee shop while explaining AI prompt security..."). Sentences
    // carrying these markers describe the analogy's vehicle, not the concept itself —
    // stripping them out of non-Analogy narration keeps keyword extraction focused on
    // "AI prompt security safeguards sensitive information" instead of "coffee shop".
    private static readonly string[] AnalogyMarkers =
    [
        "think of",
        "imagine",
        "like a",
        "it's like",     // "It's like having a magic paintbrush!" — "like a" misses this
        "it is like",    // formal variant
        "like having",   // "like having a X" without "it's like" preamble
        "just like",
        "similar to",
        "as if",
        "as though",     // symmetric with "as if"
        "picture this",
        "for example"
    ];

    // Words that are genuinely ambiguous: "lock"/"key"/"vault"/"traffic"/"coffee" can be
    // the scene's real subject (a video literally about coffee culture or road traffic) OR
    // an analogy's vehicle ("prompt security is like a vault" / "data flows like traffic").
    // Unlike AnalogyVehicleWords (always-suppressed scene-setting nouns for non-Analogy
    // scenes), these must NOT be globally removed — only suppressed when we have
    // independent corroborating evidence that this scene is about a known technical
    // concept (a curated ConceptVisualMappings match) and isn't itself the analogy.
    //
    // Note: RemoveAnalogySentences() only catches sentences that contain explicit markers
    // ("imagine", "think of", etc.). Sentences like "When you quietly ask for a drink,
    // your order stays confidential" carry vehicle words without any marker — those words
    // must be caught here at the keyword level instead.
    private static readonly HashSet<string> AnalogyVisualWords =
        new(StringComparer.OrdinalIgnoreCase)
    {
        // coffee-shop / service-domain analogy vehicle
        "coffee", "cafe", "latte", "drink", "barista", "restaurant", "kitchen",
        "order", "customer", "waiter",
        // manner adverbs that appear in service-domain analogy sentences but carry no
        // useful signal for stock search ("quietly ask", "share loudly")
        "quietly", "loudly",
        // other common analogy vehicles
        "lock", "key", "vault", "traffic", "highway"
    };

    // A small allow-list of camera-visible nouns that perform well on stock providers.
    // Subjects, actions, objects, and environments that are camera-visible and raise a query's
    // IsSearchable score. Organised into four semantic bands so the scorer implicitly captures
    // subject + action + object + environment (the long-term quality axis) without needing a
    // full structural parser right now.
    private static readonly HashSet<string> VisibleObjectWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // subjects — who the camera sees
        "person","employee","worker","engineer","developer","team","doctor","patient","nurse",
        "reporter","anchor","student",
        // actions — what the subject is doing (camera-legible verbs)
        "coding","typing","reviewing","using","testing","presenting","writing","analyzing",
        // objects — things the camera can frame
        "laptop","screen","monitor","keyboard","chatbot","server","rack","datacenter","terminal",
        "repository","vscode","computer","phone","smartphone","tablet","camera","robot","dashboard",
        "document","documents","database","cloud","network","router","cable","microphone","whiteboard",
        "presentation",
        // environments — recognisable locations
        "office","meeting","classroom","factory","warehouse","studio","newsroom","broadcast",
        "interview","hospital","clinic","workspace","desk","car","vehicle"
    };

    // Technology concept -> concrete camera-visible words.
    private static readonly Dictionary<string, string> ConceptVisualMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["prompt security"] = "employee typing chatbot laptop confidential prompt",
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
        ["rag metadata filtering"] = "software dashboard metadata filter results",
        ["metadata filtering"] = "software dashboard metadata filter results",
        ["metadata filters"] = "software dashboard metadata filter results",
        ["metadata filter"] = "software dashboard metadata filter results",
        ["data filtering"] = "analytics dashboard filter results screen",
        ["retrieval augmented generation"] = "database search retrieval dashboard",
        ["rag"] = "database search retrieval dashboard",
        ["semantic search"] = "search results dashboard database",
        ["information retrieval"] = "search results dashboard database",
        ["query filtering"] = "search filter dashboard screen",
        ["vector database"] = "server rack cloud database",
        ["embedding"] = "binary code screen developer",
        ["api"] = "code editor api response json",
        ["json"] = "code editor json response"
    };

    /// <summary>Builds a search query for a scene model.</summary>
    public static string Build(string? topic, AIAnimateContentCreation.Models.Scene scene) =>
        Build(topic, scene.Role, scene.VisualIntent, scene.StockSearchQuery, scene.Narration, scene.AiImagePrompt);

    /// <summary>
    /// Returns normalized scene category from free-form text context.
    /// </summary>
    public static string GetSceneCategory(string? source) =>
        DetectSceneCategory(source ?? string.Empty);

    /// <summary>
    /// Builds primary/fallback/alternative stock queries for robust asset retrieval.
    /// </summary>
    public static SceneQueryVariants BuildVariants(string? topic, string? role, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt)
    {
        var category = ResolvePrimaryCategory(topic, visualIntent, stockSearchQuery, narration, aiImagePrompt);
        var primary = Build(topic, role, visualIntent, stockSearchQuery, narration, aiImagePrompt);

        // Resolve once and hand down to both variant builders so fallback/alternative
        // queries get the same role-aware analogy suppression and concept anchoring as
        // the primary — otherwise a non-Analogy scene's retries could still drift toward
        // "coffee shop" footage while the primary correctly shows the concept.
        var source = $"{topic} {visualIntent} {stockSearchQuery} {narration} {aiImagePrompt}";
        var conceptAnchor = ResolveConceptVisual(source);

        // Pure category templates repeat verbatim across every scene in that category —
        // ten coding scenes would all retrieve "software engineer laptop" footage. Folding
        // in 1-2 concrete, scene-specific keywords keeps the same differentiated visual
        // framing (subject/action/environment) while grounding each retry in this scene's
        // actual content, so repeats land on different-but-relevant footage.
        var fallback = BuildVariantQuery(CategoryFallbackTemplates[category], role, visualIntent, stockSearchQuery, narration, conceptAnchor);
        var alternative = BuildVariantQuery(CategoryAlternativeTemplates[category], role, visualIntent, stockSearchQuery, narration, conceptAnchor);
        return new SceneQueryVariants(primary, fallback, alternative);
    }

    /// <summary>
    /// Blends a category template (subject + action + object + environment, framed
    /// differently from the primary's visual approach) with up to two concrete,
    /// scene-specific keywords. Abstract narration words ("innovation", "transformation",
    /// "future"...) are filtered out — they read poorly to stock search engines.
    /// </summary>
    private static string BuildVariantQuery(string categoryTemplate, string? role, string? visualIntent, string? stockSearchQuery, string? narration, string? conceptAnchor)
    {
        var isAnalogyScene = string.Equals(role, "analogy", StringComparison.OrdinalIgnoreCase);

        // Same analogy-sentence stripping as the primary builder — without it, a retry's
        // "scene focus" keywords would still be drawn from the analogy's own illustrative
        // sentence ("imagine ordering a drink at a busy coffee shop...") instead of the
        // concept sentence it explains.
        var effectiveNarration = isAnalogyScene ? narration : RemoveAnalogySentences(narration);

        // Concept mapping and visual intent outrank narration here too — narration is
        // spoken content, not a literal shot description, so it should season the retry's
        // focus rather than dominate it.
        var sceneFocus = ExtractKeywords(conceptAnchor)
            .Concat(ExtractKeywords(visualIntent))
            .Concat(ExtractKeywords(stockSearchQuery))
            .Concat(ExtractKeywords(effectiveNarration))
            .Where(k => !AbstractQueryWords.Contains(k) && !DriftWords.Contains(k) && !QueryStopWords.Contains(k))
            .Where(k => isAnalogyScene || !AnalogyVehicleWords.Contains(k))
            .Where(k => isAnalogyScene || conceptAnchor is null || !AnalogyVisualWords.Contains(k))
            .Take(2);

        var keywords = ExtractKeywords(categoryTemplate)
            .Concat(sceneFocus)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        return string.Join(" ", keywords).ToLowerInvariant();
    }

    /// <summary>Builds a topic-aware search query from raw scene fields.</summary>
    public static string Build(string? topic, string? stockSearchQuery, string? narration, string? aiImagePrompt) =>
        Build(topic, role: null, visualIntent: null, stockSearchQuery, narration, aiImagePrompt);

    /// <summary>Builds a topic-aware search query from raw scene fields.</summary>
    public static string Build(string? topic, string? role, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt)
    {
       // Priority: Visual Intent -> Stock Search Query -> Narration -> AI Image Prompt.
        var source = $"{topic} {visualIntent} {stockSearchQuery} {narration} {aiImagePrompt}";
        var category = ResolvePrimaryCategory(topic, visualIntent, stockSearchQuery, narration, aiImagePrompt);
        var categoryTemplate = CategoryTemplates[category];

        // A matched concept mapping anchors the query toward a concrete, camera-visible
        // phrase — but returning it directly made every scene mentioning e.g. "dynamic
        // prompting" produce the exact same query regardless of role, environment, or
        // topic. Folding its keywords into the pipeline below keeps that concrete
        // grounding while still reflecting what THIS scene specifically narrates/shows.
        var conceptAnchor = ResolveConceptVisual(source);
        // Take(5) instead of Take(3) — mapping values have 4-6 filtered terms and the first
        // 3 were often the weakest (e.g. "confidential prompt" before "chatbot laptop" in
        // the prompt-security mapping). The final Distinct().Take(7) caps the overall query.
        var conceptAnchorKeywords = ExtractKeywords(conceptAnchor).Take(5);

        var topicKeywords = ExtractKeywords(topic).Take(2);

        // Only an Analogy-role scene should retrieve footage of its own illustrative
        // setting (e.g. "people having private conversation coffee shop"). Every other
        // role narrates THROUGH an analogy to explain its concept, and must keep the
        // visual on that concept — "employee typing secure ai prompt laptop" — rather
        // than drifting to the analogy's vehicle ("busy coffee shop privacy").
        var isAnalogyScene = string.Equals(role, "analogy", StringComparison.OrdinalIgnoreCase);

        // Strip the analogy's own illustrative sentences ("imagine ordering a drink at a
        // busy coffee shop while explaining AI prompt security...") out of non-Analogy
        // narration before keyword extraction — otherwise the analogy's vehicle nouns
        // outcompete the concept sentence it's explaining ("AI prompt security safeguards
        // sensitive information from prying ears").
        var effectiveNarration = isAnalogyScene ? narration : RemoveAnalogySentences(narration);

        var visualIntentKeywords = ExtractKeywords(visualIntent).Take(4);
        var stockQueryKeywords = ExtractKeywords(stockSearchQuery).Take(4);
        var categoryTemplateKeywords = ExtractKeywords(categoryTemplate).Take(3);
        var narrationKeywords = ExtractKeywords(effectiveNarration, aiImagePrompt).Take(6);

        // Concept anchor first, then the fields that say what the camera should literally
        // frame (visual intent, stock query, category template), then narration, then
        // topic. Narration is spoken content — not always a literal shot description — so
        // it must season the query rather than dominate it; ranking it ahead of the
        // concrete "what to show" fields gave it outsized influence over framing.
        var orderedKeywords = conceptAnchorKeywords
            .Concat(visualIntentKeywords)
            .Concat(stockQueryKeywords)
            .Concat(categoryTemplateKeywords)
            .Concat(narrationKeywords)
            .Concat(topicKeywords)
            .Where(k => !DriftWords.Contains(k))
            .Where(k => !QueryStopWords.Contains(k))
            .Where(k => isAnalogyScene || !AnalogyVehicleWords.Contains(k));

        // Ambiguous literal-or-metaphorical nouns ("lock", "vault", "coffee", "traffic")
        // are suppressed only once we have independent evidence that this scene is about a
        // known technical concept (a curated ConceptVisualMappings match) and isn't itself
        // the analogy — never globally, because sometimes the real topic genuinely IS
        // coffee or traffic.
        if (!isAnalogyScene && conceptAnchor is not null)
            orderedKeywords = orderedKeywords.Where(k => !AnalogyVisualWords.Contains(k));

        var keywords = orderedKeywords
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(7)
            .ToList();

        if (keywords.Count < 2)
            return conceptAnchor ?? ResolveGenericVisualContext(topic);

        var built = string.Join(" ", keywords).ToLowerInvariant();
        return EnsureConcreteStockQuery(source, built);
    }

    /// <summary>
    /// Builds AI-image prompt text that includes narration intent so visuals follow spoken content.
    /// </summary>
    public static string BuildImagePrompt(string? topic, string? role, string? aiImagePrompt, string? stockSearchQuery, string? narration)
    {
        var isAnalogyScene = string.Equals(role, "analogy", StringComparison.OrdinalIgnoreCase);
        var effectiveNarration = isAnalogyScene ? narration : RemoveAnalogySentences(narration);

        var basePrompt = !string.IsNullOrWhiteSpace(aiImagePrompt)
            ? aiImagePrompt.Trim()
            : Build(topic, role, visualIntent: null, stockSearchQuery, effectiveNarration, aiImagePrompt);

        var narrationFocus = string.Join(" ",
            ExtractKeywords(effectiveNarration)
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
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);

        // Plain space-splitting left punctuation glued to words (e.g. "developer," stayed
        // "developer,"), which stock providers treat as a literal, unmatched token. Reuse
        // the category builder's separator set and noise/abstract filters so fallback
        // queries are just as clean as the primary pipeline's.
        var keywords = prompt
            .Split(CategoryWordSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim().ToLowerInvariant())
            .Where(w =>
                w.Length > 2 &&
                !QueryStopWords.Contains(w) &&
                !StockNoiseWords.Contains(w) &&
                !AbstractQueryWords.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();

        return keywords.Count > 0
            ? string.Join(" ", keywords)
            : "professional working laptop office";
    }

    /// <summary>
    /// Scores query quality for stock-search suitability.
    /// </summary>
    public static QueryQualityScore ScoreQueryQuality(string? query)
    {
        var terms = (query ?? string.Empty)
            .Split(CategoryWordSeparators, StringSplitOptions.RemoveEmptyEntries)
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
        // CategoryWordSeparators (not just ' ') so hyphenated/slash/underscore-joined
        // terms ("AI-powered", "client/server", "real-time", "developer_terminal")
        // split into their individual words instead of staying glued together —
        // matching the tokenization category detection and fallback extraction use.
        return fields
            .SelectMany(f => (f ?? string.Empty)
                .Split(CategoryWordSeparators, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Trim().ToLowerInvariant())
                .Where(w =>
                    w.Length > 2 &&
                    !StockNoiseWords.Contains(w) &&
                    !QueryStopWords.Contains(w)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(14);
    }

    /// <summary>
    /// Drops sentences that introduce an illustrative analogy (<see cref="AnalogyMarkers"/>),
    /// leaving only the sentences that describe the concept itself. Used so a non-Analogy
    /// scene's keyword extraction isn't pulled toward the analogy's vehicle/setting.
    /// Internal (not private) so VisualStoryboardAgentService can clean narration BEFORE
    /// it reaches VisualEntityAgent.Extract — otherwise the analogy's vehicle nouns
    /// ("coffee shop", "conversation", "drink") get baked into VisibleObjects/objectSeed
    /// upstream, where this builder's keyword filters can no longer fully undo it.
    /// </summary>
    internal static string RemoveAnalogySentences(string? narration)
    {
        if (string.IsNullOrWhiteSpace(narration))
            return string.Empty;

        var sentences = narration.Split(
            ['.', '!', '?'],
            StringSplitOptions.RemoveEmptyEntries);

        var conceptSentences = sentences
            .Where(sentence => !AnalogyMarkers.Any(marker =>
                sentence.Contains(
                    marker,
                    StringComparison.OrdinalIgnoreCase)))
            .ToList();

        return string.Join(" ", conceptSentences);
    }

    /// <summary>
    /// Detects whether free-form text reads like an analogy's illustrative vehicle (its
    /// scene-setting nouns or introductory phrasing — "people talking privately in a
    /// coffee shop") rather than the concept it explains. Used by VisualStoryboardAgentService
    /// to decide whether an upstream-provided VisualIntent needs correcting for a non-Analogy
    /// scene — a narrow, evidence-based check, not a global censor (see <see cref="AnalogyVisualWords"/>
    /// for why blanket removal of these words would be wrong).
    /// </summary>
    internal static bool ReadsLikeAnalogyVehicle(string? text) =>
        !string.IsNullOrWhiteSpace(text)
        && (AnalogyMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            || ExtractKeywords(text).Any(AnalogyVehicleWords.Contains));

    /// <summary>
    /// Finds a curated concept-to-visual mapping within the combined scene context, if any.
    /// Returned as an anchor/seed for keyword building rather than the final query — see
    /// the comment in <see cref="Build(string?, string?, string?, string?, string?)"/> for
    /// why returning it directly produced identical queries across unrelated scenes.
    /// </summary>
   private static string? ResolveConceptVisual(string source)
{
    if (string.IsNullOrWhiteSpace(source))
        return null;

    var normalized = source.ToLowerInvariant();

    var words = new HashSet<string>(
        normalized.Split(
            CategoryWordSeparators,
            StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    foreach (var mapping in ConceptVisualMappings
        .OrderByDescending(x => x.Key.Length))
    {
        var concept = mapping.Key;

        var matches = concept.Contains(' ')
            ? normalized.Contains(
                concept,
                StringComparison.OrdinalIgnoreCase)
            : words.Contains(concept);

        if (matches)
            return mapping.Value;
    }

    return null;
}

    private static string ResolveGenericVisualContext(string? topic)
    {
        // Reuses the whole-word category detector instead of raw substring checks —
        // "email workflow" contains "ai" and would have misclassified as AI here.
        var category = DetectSceneCategory(topic ?? string.Empty);

        return CategoryTemplates.TryGetValue(category, out var template)
            ? template
            : CategoryTemplates["general"];
    }

    private static readonly char[] CategoryWordSeparators =
        [' ', '\t', '\n', '\r', ',', '.', ':', ';', '!', '?', '"', '\'', '(', ')', '[', ']', '-', '_', '/', '\\'];

    /// <summary>
    /// Resolves category from the most authoritative scene fields first. Combining every
    /// field into one blob let an incidental keyword from a less relevant field win the
    /// classification — e.g. "A business team discusses a new AI model" combined-matches
    /// "ai" (via "model") even though the intended visual is a business meeting. visualIntent
    /// and stockSearchQuery describe "what to show" directly, so they're checked before the
    /// narrative prose fields, with the combined-source detection only as a final guarantee.
    /// </summary>
    private static string ResolvePrimaryCategory(string? topic, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt) =>
        TryDetectSceneCategory(visualIntent)
        ?? TryDetectSceneCategory(stockSearchQuery)
        ?? TryDetectSceneCategory(narration)
        ?? TryDetectSceneCategory(topic)
        ?? DetectSceneCategory($"{topic} {visualIntent} {stockSearchQuery} {narration} {aiImagePrompt}");

    /// <summary>
    /// Phase 3 category detection for scene-level query templating. Always returns a
    /// concrete category — defaults to "general" (a neutral office/workspace framing)
    /// rather than "ai", so unrelated scenes (e.g. "a person walks through a modern
    /// city") aren't forced into AI-themed footage AND don't spuriously register as
    /// "sameCategory" with an actually-AI scene in <see cref="StockQueryAgentService.TuneAndLogSceneQuery"/>.
    /// </summary>
    private static string DetectSceneCategory(string source) =>
        TryDetectSceneCategory(source) ?? "general";

    /// <summary>
    /// Keeps category vocabulary short and camera-visible. Returns null when the field
    /// carries no recognizable category signal, so callers can fall through to a less
    /// authoritative field instead of locking onto a coincidental keyword match.
    /// </summary>
    private static string? TryDetectSceneCategory(string? source)
{
    if (string.IsNullOrWhiteSpace(source))
        return null;

    var normalized = source.ToLowerInvariant();

    var words = new HashSet<string>(
        normalized.Split(
            CategoryWordSeparators,
            StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    if (ContainsAny(
        normalized,
        words,
        "ai",
        "prompt",
        "llm",
        "chatbot",
        "openai",
        "artificial intelligence",
        "machine learning",
        "language model",
        "ai model",
        "ai agent",
        "agentic ai",
        "prompt injection"))
    {
        return "ai";
    }

    if (ContainsAny(
        normalized,
        words,
        "vscode",
        "code",
        "coding",
        "programming",
        "git",
        "repository",
        "terminal",
        "debug"))
    {
        return "coding";
    }

    if (ContainsAny(
        normalized,
        words,
        "cloud",
        "aws",
        "azure",
        "gcp",
        "datacenter",
        "server",
        "kubernetes"))
    {
        return "cloud";
    }

    if (ContainsAny(
        normalized,
        words,
        "health",
        "healthcare",
        "hospital",
        "doctor",
        "patient",
        "medical",
        "clinic"))
    {
        return "healthcare";
    }

    if (ContainsAny(
        normalized,
        words,
        "education",
        "student",
        "teacher",
        "classroom",
        "tutorial",
        "course",
        "learn"))
    {
        return "education";
    }

    if (ContainsAny(
        normalized,
        words,
        "news",
        "breaking",
        "journalist",
        "headline",
        "press",
        "newsroom"))
    {
        return "news";
    }

    if (ContainsAny(
        normalized,
        words,
        "business",
        "company",
        "team",
        "meeting",
        "sales",
        "strategy",
        "office"))
    {
        return "business";
    }

    return null;
}

    /// <summary>
    /// Matches single-word terms against whole tokens (set lookup) and multi-word
    /// phrases against the raw source (substring), so "ai"/"code" only match as
    /// standalone words while phrases like "prompt injection" still match inline.
    /// </summary>
    private static bool ContainsAny(string source, HashSet<string> words, params string[] terms)
    {
        foreach (var term in terms)
        {
            if (term.Contains(' '))
            {
                if (source.Contains(term, StringComparison.Ordinal))
                    return true;
            }
            else if (words.Contains(term))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whole-word containment check — guards against substrings like "ai" inside
    /// "email"/"available"/"training" or "code" inside "encode"/"decode" matching
    /// when callers only care about the standalone word.
    /// </summary>
    private static bool ContainsWholeWord(string source, string term)
    {
        var words = new HashSet<string>(
            source.Split(CategoryWordSeparators, StringSplitOptions.RemoveEmptyEntries),
            StringComparer.OrdinalIgnoreCase);

        return words.Contains(term);
    }

    private static string EnsureConcreteStockQuery(string source, string query)
    {
        var terms = query
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !AbstractQueryWords.Contains(t))
            .ToList();

        var s = source.ToLowerInvariant();

        // Avoid abstract-only queries like "ai interaction technology".
        if (terms.Count < 3)
        {
            if (ContainsWholeWord(s, "prompt") || ContainsWholeWord(s, "conversation") || ContainsWholeWord(s, "chat"))
                return "developer typing ai chatbot laptop";
            if (ContainsWholeWord(s, "api") || ContainsWholeWord(s, "json") || ContainsWholeWord(s, "code"))
                return "developer coding api json monitor";
        }

        var cleaned = terms.Count == 0 ? query : string.Join(" ", terms);
        var quality = ScoreQueryQuality(cleaned);
        if (quality.IsSearchable)
            return cleaned;

        if (ContainsWholeWord(s, "prompt") && (ContainsWholeWord(s, "security") || ContainsWholeWord(s, "safe") || ContainsWholeWord(s, "cyber")))
            return "employee typing chatbot laptop security";
        if (ContainsWholeWord(s, "server") || ContainsWholeWord(s, "cloud") || ContainsWholeWord(s, "database"))
            return "server rack datacenter monitor";
        if (ContainsWholeWord(s, "chat") || ContainsWholeWord(s, "prompt") || ContainsWholeWord(s, "ai"))
            return "chatbot conversation screen laptop";
        return "developer coding laptop screen";
    }
}

/// <summary>
/// Agent wrapper around stock-query strategy logic.
/// Keeps controllers/orchestrators decoupled from concrete query builders.
/// </summary>
public sealed class StockQueryAgentService(ILogger<StockQueryAgentService> logger) : IStockQueryAgent
{
    private static readonly char[] QuerySplitChars = [' ', ':', ',', '.', ';', '(', ')', '-', '>', '/', '"', '\'', '[', ']'];
    private static readonly HashSet<string> QueryMatchStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a","an","the","of","in","on","at","to","for","with","by","from","and","or","but",
        "this","that","these","those","is","are","was","were","be","been","being",
        "into","about","across","very","more","most","less","over","under","your","their",
        "scene","image","video","visual","show","shows","showing","content"
    };

    public string Build(string? topic, string? role, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt) =>
        SceneVideoQueryBuilder.Build(topic, role, visualIntent, stockSearchQuery, narration, aiImagePrompt);

    public string BuildImagePrompt(string? topic, string? role, string? aiImagePrompt, string? stockSearchQuery, string? narration) =>
        SceneVideoQueryBuilder.BuildImagePrompt(topic, role, aiImagePrompt, stockSearchQuery, narration);

    public SceneQueryVariants BuildVariants(string? topic, string? role, string? visualIntent, string? stockSearchQuery, string? narration, string? aiImagePrompt) =>
        SceneVideoQueryBuilder.BuildVariants(topic, role, visualIntent, stockSearchQuery, narration, aiImagePrompt);

    public QueryQualityScore ScoreQueryQuality(string? query) =>
        SceneVideoQueryBuilder.ScoreQueryQuality(query);

    public string GetSceneCategory(string? source) =>
        SceneVideoQueryBuilder.GetSceneCategory(source);

    public string ExtractFallbackQuery(string prompt) =>
        SceneVideoQueryBuilder.ExtractFallbackQuery(prompt);

    /// <summary>
    /// Logs semantic match quality between scene text and generated query and
    /// auto-strengthens weak queries before asset fetch.
    /// </summary>
    public string TuneAndLogSceneQuery(
        string phase,
        int sceneIndex,
        string role,
        string model,
        string? topic,
        string? visualIntent,
        string? narration,
        string? aiImagePrompt,
        string query)
    {
        var textTokens = ExtractQueryTokens($"{topic} {narration}");
        var queryTokens = ExtractQueryTokens(query);

        var overlap = textTokens.Intersect(queryTokens, StringComparer.OrdinalIgnoreCase).ToList();
        var lexicalScore = textTokens.Count == 0 ? 1d : (double)overlap.Count / textTokens.Count;

        // Lexical overlap misses queries that describe the same scene in different words —
        // e.g. narration "AI dynamically adapts prompts based on user context" vs. query
        // "developer typing ai chat interface" share almost no tokens but are visually aligned.
        // Category match is a cheap semantic-relevance signal that catches those cases.
        var sameCategory = string.Equals(
            SceneVideoQueryBuilder.GetSceneCategory($"{topic} {narration}"),
            SceneVideoQueryBuilder.GetSceneCategory(query),
            StringComparison.OrdinalIgnoreCase);

        var quality = SceneVideoQueryBuilder.ScoreQueryQuality(query);

        // Category match alone was too permissive — "AI detects fraud in banking
        // transactions" and "developer typing chatbot conversation screen" both land in
        // the broad "ai" bucket despite describing unrelated visuals, so sameCategory used
        // to wave every same-bucket query through untuned. Now: a query that isn't even
        // stock-searchable is always weak; a different-category query needs at least some
        // lexical grounding; and even a same-category query is flagged when it shares
        // literally nothing with the scene text.
        var weakMatch =
            !quality.IsSearchable ||
            (!sameCategory && overlap.Count < 2) ||
            (sameCategory && overlap.Count == 0 && lexicalScore < 0.10d);
        var isStockLikeModel = IsStockLikeModel(model);

        var tuned = query;
        if (weakMatch && isStockLikeModel)
        {
            // Re-run the curated builder using the full scene context (visual intent, AI
            // image prompt) instead of folding the weak query back in as the high-priority
            // stockSearchQuery — that just asked the weak query to improve itself, and the
            // builder's keyword-priority order meant it came back nearly unchanged
            // ("busy coffee shop privacy" -> "busy coffee shop privacy"). Passing the real
            // visual intent gives the builder a concrete, camera-visible action to anchor on
            // ("person typing private message laptop coffee shop") that the bare query lacks.
            var rebuilt = SceneVideoQueryBuilder.Build(topic, role, visualIntent, stockSearchQuery: null, narration, aiImagePrompt);

            // Only swap if the rebuild is both independently searchable and a genuine
            // improvement — tuning must never downgrade a strong query, and ">" (not ">=")
            // ensures an equally weak/generic rebuild doesn't replace the original for no gain.
            if (SceneVideoQueryBuilder.ScoreQueryQuality(rebuilt).IsSearchable && QualityRank(rebuilt) > QualityRank(query))
                tuned = rebuilt;
        }

        logger.LogInformation(
            "[SceneQueryMatch] phase={Phase} scene={SceneIndex} role={Role} model={Model} score={Score} overlap={OverlapCount} overlapTerms={OverlapTerms} sameCategory={SameCategory} searchable={Searchable} weak={Weak} original={Original} tuned={Tuned}",
            phase,
            sceneIndex,
            role,
            model,
            Math.Round(lexicalScore, 2),
            overlap.Count,
            string.Join(" ", overlap.Take(6)),
            sameCategory,
            quality.IsSearchable,
            weakMatch,
            Cap(query, 180),
            Cap(tuned, 180));

        return tuned;
    }

    public string ResolveSceneCategory(string? topic, string? narration, string? stockQuery, string? role)
    {
        var source = $"{topic} {role} {narration} {stockQuery}";
        return SceneVideoQueryBuilder.GetSceneCategory(source);
    }

    public (int VisibleObjectCount, int AbstractWordCount, bool IsSearchable) ResolveQueryQuality(string? stockQuery)
    {
        var q = SceneVideoQueryBuilder.ScoreQueryQuality(stockQuery);
        return (q.VisibleObjectCount, q.AbstractWordCount, q.IsSearchable);
    }

    public bool IsStockLikeModel(string model) =>
        model.Contains("pexels", StringComparison.OrdinalIgnoreCase) ||
        model.Contains("pixabay", StringComparison.OrdinalIgnoreCase) ||
        model.Contains("unsplash", StringComparison.OrdinalIgnoreCase) ||
        model.Contains("openverse", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Ranks a query's suitability for stock search — concrete, camera-visible terms
    /// score higher, abstract terms are penalized. Mirrors the ranking used when
    /// picking the winning result among query variants.
    /// </summary>
    private static int QualityRank(string? query)
    {
        var q = SceneVideoQueryBuilder.ScoreQueryQuality(query);
        return (q.VisibleObjectCount * 2) - q.AbstractWordCount + (q.IsSearchable ? 2 : 0);
    }

    private static List<string> ExtractQueryTokens(string? text)
    {
        return (text ?? string.Empty)
            .Split(QuerySplitChars, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().ToLowerInvariant())
            .Where(t => t.Length > 2 && !QueryMatchStopWords.Contains(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Cap(string? text, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return text.Length <= maxChars ? text : text[..maxChars] + "…[truncated]";
    }
}
