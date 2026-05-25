using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Services.Pipeline;

/// <summary>
/// Stage 1 — Intent Analyzer.
/// Classifies the incoming request and decides topic complexity, key entities,
/// core concepts, recommended scene count, and the narrative theme.
/// This runs before research and before any LLM call — it gates everything downstream.
/// </summary>
public class IntentAnalyzerService(ILogger<IntentAnalyzerService> logger)
{
    // ── Word lists ─────────────────────────────────────────────────────────────

    private static readonly HashSet<string> TechnicalWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "api", "database", "cache", "queue", "redis", "kafka", "docker", "kubernetes",
        "microservice", "algorithm", "neural", "transformer", "architecture", "protocol",
        "http", "rest", "graphql", "oauth", "jwt", "sql", "nosql", "vector", "embedding",
        "llm", "gpu", "cicd", "devops", "terraform", "serverless", "lambda", "grpc",
        "websocket", "webhook", "latency", "throughput", "sharding", "replication",
    };

    private static readonly HashSet<string> NewsWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "latest", "breaking", "update", "release", "launch", "new", "2024", "2025",
        "just", "announced", "acquired", "fired", "hired", "raises", "funding", "ipo",
    };

    private static readonly HashSet<string> MotivationalWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "success", "habit", "mindset", "discipline", "focus", "goal", "productivity",
        "growth", "hustle", "morning", "routine", "wealth", "invest",
    };

    private static readonly HashSet<string> HowToWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "how to", "step by step", "tutorial", "guide", "build", "create", "make",
        "setup", "configure", "install", "deploy", "implement",
    };

    // ── Words per minute by language (approximation) ──────────────────────────
    private static int WordsPerMinute(string language) =>
        language.Equals("english", StringComparison.OrdinalIgnoreCase) ? 130 : 150;

    // ── Public API ─────────────────────────────────────────────────────────────

    public Task<PipelineIntent> AnalyzeAsync(PipelineContext ctx)
    {
        var req   = ctx.Request;
        var topic = req.Topic.ToLowerInvariant();
        var words = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var category = ClassifyCategory(topic, words, req.ContentTone);
        var complexity = EstimateComplexity(topic, words, category);

        var coreCount = EstimateCoreConceptCount(complexity);
        var recommended = coreCount + 2; // Hook + concepts + CTA skeleton

        var videoMode = NormalizeVideoMode(req.VideoMode);
        // Effective duration: use user value if given, otherwise derive from video mode.
        var effectiveDurationSecs = req.TargetDurationSecs > 0
            ? req.TargetDurationSecs
            : videoMode == "full_explainer" ? 480 : 60;

        if (req.SceneCount > 0)
        {
            recommended = req.SceneCount;                   // honour explicit override
        }
        else if (videoMode == "full_explainer")
        {
            recommended = Math.Clamp(
                effectiveDurationSecs / 24,
                14, 28);
        }
        else if (effectiveDurationSecs <= 90)
        {
            recommended = Math.Clamp(
                effectiveDurationSecs / 18,
                5, 10);
        }
        else if (effectiveDurationSecs <= 240)
        {
            recommended = Math.Clamp(
                effectiveDurationSecs / 22,
                6, 16);
        }
        else
        {
            // Longer explainers need more room to teach, but not so many scenes that
            // each scene turns into a one-sentence fragment.
            recommended = Math.Clamp(
                effectiveDurationSecs / 24,
                8, 24);
        }

        var entities  = ExtractEntities(req.Topic);
        var concepts  = ExtractConcepts(req.Topic, category, complexity);
        var targetWords = (effectiveDurationSecs / 60.0) * WordsPerMinute(req.Language);
        var wordsPerScene = (int)(targetWords / Math.Max(1, recommended));

        var theme = BuildNarrativeTheme(req.Topic, category, req.ContentTone);

        var intent = new PipelineIntent(
            Topic:                  req.Topic,
            NormalizedTone:         NormalizeTone(req.ContentTone),
            ComplexityScore:        complexity,
            Category:               category,
            KeyEntities:            entities,
            CoreConcepts:           concepts,
            RecommendedSceneCount:  recommended,
            TargetDurationSecs:     effectiveDurationSecs,
            NarrativeTheme:         theme
        );

        logger.LogInformation(
            "[IntentAnalyzer] topic={Topic} category={Cat} complexity={C} scenes={S} theme={Theme}",
            req.Topic, category, complexity, recommended, theme);

        ctx.Log("IntentAnalyzer",
            $"category={category} complexity={complexity}/10 scenes={recommended} theme=\"{theme}\"");

        return Task.FromResult(intent);
    }

    // ── Private helpers ────────────────────────────────────────────────────────

    private static TopicCategory ClassifyCategory(string topic, string[] words, string tone)
    {
        if (tone.Equals("news", StringComparison.OrdinalIgnoreCase))
            return TopicCategory.News;
        if (tone.Equals("motivational", StringComparison.OrdinalIgnoreCase))
            return TopicCategory.Motivational;
        if (tone.Equals("storytelling", StringComparison.OrdinalIgnoreCase))
            return TopicCategory.Narrative;

        var techHits = words.Count(w => TechnicalWords.Contains(w));
        var newsHits = words.Count(w => NewsWords.Contains(w));
        var motivHits = words.Count(w => MotivationalWords.Contains(w));

        if (topic.Contains("how to", StringComparison.OrdinalIgnoreCase)
            || words.Any(w => HowToWords.Contains(w)))
            return TopicCategory.HowTo;

        if (techHits >= 1) return TopicCategory.Technical;
        if (newsHits >= 2) return TopicCategory.News;
        if (motivHits >= 1) return TopicCategory.Motivational;
        return TopicCategory.Educational;
    }

    private static int EstimateComplexity(string topic, string[] words, TopicCategory cat)
    {
        int score = 3; // baseline

        // Multi-word technical topics are inherently more complex
        score += Math.Min(3, words.Count(w => TechnicalWords.Contains(w)));

        // Long topics tend to be more specific/complex
        if (topic.Length > 40) score++;
        if (topic.Length > 70) score++;

        // News and motivational are typically lighter
        if (cat is TopicCategory.News or TopicCategory.Motivational) score -= 2;
        if (cat is TopicCategory.Technical) score += 1;

        return Math.Clamp(score, 1, 10);
    }

    private static int EstimateCoreConceptCount(int complexity) =>
        complexity switch
        {
            <= 3 => 3,
            <= 6 => 5,
            <= 8 => 7,
            _    => 9,
        };

    private static string[] ExtractEntities(string topic)
    {
        // Simple named-entity extraction: capitalised words not at sentence start
        return topic.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 2 && char.IsUpper(w[0]) &&
                        !string.Equals(w, "How", StringComparison.Ordinal) &&
                        !string.Equals(w, "Why", StringComparison.Ordinal))
            .Select(w => w.Trim('.', ',', '?', '!'))
            .Distinct()
            .Take(5)
            .ToArray();
    }

    // Matches "Name (#N)" or "Name (#N):" — specific to user-formatted skill/feature lists
    private static readonly System.Text.RegularExpressions.Regex NumberedItemRx = new(
        @"([A-Za-z][A-Za-z\s&/+\-']{2,50}?)\s*\(#?\d+\)",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string[] ExtractConcepts(string topic, TopicCategory cat, int complexity)
    {
        // Priority 1: explicitly numbered items in the topic text e.g. "Deep Research (#2)"
        var numbered = NumberedItemRx.Matches(topic)
            .Select(m => m.Groups[1].Value.Trim(' ', '.', ',', ':'))
            .Where(s => s.Length > 2 && s.Length < 55)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (numbered.Length >= 3) return numbered;

        // Fallback: significant words from the topic string
        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "with", "that", "this", "how", "why", "what",
            "does", "work", "into", "from", "your", "about",
        };

        return topic.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 3 && !stopWords.Contains(w))
            .Select(w => w.Trim('.', ',', '?', '!').ToLowerInvariant())
            .Distinct()
            .Take(Math.Min(complexity, 15)) // raised from 8 → 15 for large content
            .ToArray();
    }

    private static string NormalizeTone(string tone) =>
        tone.ToLowerInvariant() switch
        {
            "eli5" or "feynman" => "educational",
            "youtube"           => "educational",
            var t               => t,
        };

    private static string NormalizeVideoMode(string? mode) =>
        string.Equals(mode, "full_explainer", StringComparison.OrdinalIgnoreCase)
            ? "full_explainer"
            : "short";

    private static string BuildNarrativeTheme(string topic, TopicCategory cat, string tone) =>
        cat switch
        {
            TopicCategory.Technical    => $"Demystify {topic} so any developer can use it confidently",
            TopicCategory.News         => $"Explain the real impact of {topic} before anyone else does",
            TopicCategory.Motivational => $"Show how {topic} changes outcomes for people who act on it",
            TopicCategory.HowTo        => $"Guide the viewer from zero to working knowledge of {topic}",
            TopicCategory.Narrative    => $"Tell the human story behind {topic}",
            _                          => $"Make {topic} instantly clear and impossible to forget",
        };
}
