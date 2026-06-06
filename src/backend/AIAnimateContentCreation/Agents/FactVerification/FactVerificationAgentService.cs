using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Agents.FactVerification.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.FactVerification;

public sealed class FactVerificationAgentService : IFactVerificationAgent
{
    private static readonly string[] PlatformTerms =
    {
        "github", "hugging face", "huggingface", "repository", "open-source", "open source"
    };
    private static readonly string[] NewsRoleSignals =
    {
        "What Happened", "Key Facts", "Why It Matters", "Potential Impact", "Concerns / Limitations"
    };
    private static readonly string[] InterpretationPhrases =
    {
        "this means",
        "proves that",
        "guarantees",
        "enhancing lives across homes and industries"
    };
    private static readonly string[] AttributionOrUncertaintyCues =
    {
        "according to", "the company says", "the announcement says", "the release says",
        "nvidia says", "believes", "expects", "may", "could", "likely", "potential"
    };
    private static readonly string[] FuturePossibilityCues =
    {
        "may eventually", "in the future", "could one day", "someday", "future", "might", "may", "could"
    };
    private static readonly string[] OmnimodelSourceCues = { "omnimodel", "omni-model", "fully open", "text", "images", "video", "audio", "actions" };
    private static readonly string[] OmnimodelSceneCues = { "omnimodel", "omni-model", "multimodal", "text", "image", "video", "audio", "action" };
    private static readonly string[] PhysicalAiSourceCues = { "perceive", "reason", "plan", "act", "physical ai", "physical reasoning" };
    private static readonly string[] PhysicalAiSceneCues = { "perceive", "reason", "plan", "act", "physical ai", "physical reasoning", "real-world decision" };
    private static readonly string[] WorldModelSourceCues = { "world simulation", "world model", "simulated worlds", "simulation", "predicts physical", "future states" };
    private static readonly string[] WorldModelSceneCues = { "world simulation", "world model", "simulation", "simulated", "predict", "future states", "before real-world" };
    private static readonly string[] OpenEcosystemSourceCues = { "hugging face", "huggingface", "github", "open model", "open-source", "open source", "developers", "researchers", "ecosystem" };
    private static readonly string[] OpenEcosystemSceneCues = { "hugging face", "huggingface", "github", "open model", "open-source", "open source", "developer", "researcher", "ecosystem", "available" };
    private static readonly string[] ExternalEntityTerms =
    {
        "amazon", "amazon robotics", "tesla", "optimus", "boston dynamics", "figure ai", "openai robotics", "meta", "microsoft", "google", "waymo"
    };

    public FactVerificationResult Verify(ContentResponse content, FactExtractionResult extracted)
    {
        var corpus = string.Join(" ", content.SceneBreakdown.Select(s => s.Narration)).ToLowerInvariant();
        var forbiddenNewsPhrases = new[]
        {
            "think of it as",
            "swiss army knife",
            "toy box",
            "imagine it like",
            "multi-situation responses"
        };
        var hasAnalogyDrift = forbiddenNewsPhrases.Any(p => corpus.Contains(p, StringComparison.OrdinalIgnoreCase));

        var missingEntities = extracted.Entities
            .Where(e => !corpus.Contains(e, StringComparison.OrdinalIgnoreCase))
            .Take(6)
            .ToList();

        var factTokens = extracted.KeyFacts
            .SelectMany(f => f.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(t => t.Trim(',', '.', ':', ';', '"', '\''))
            .Where(t => t.Length > 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(24)
            .ToList();

        var missingFactKeywords = factTokens
            .Where(t => !corpus.Contains(t, StringComparison.OrdinalIgnoreCase))
            .Take(10)
            .ToList();

        // Early-scene grounding check: scenes 1-3 should be heavily fact/entity anchored for news.
        var firstScenes = content.SceneBreakdown
            .OrderBy(s => s.SceneNumber)
            .Take(3)
            .Select(s => s.Narration ?? string.Empty)
            .ToList();
        var earlySceneGroundingMisses = firstScenes.Count(n =>
            !extracted.Entities.Any(e => n.Contains(e, StringComparison.OrdinalIgnoreCase))
            && !factTokens.Any(t => n.Contains(t, StringComparison.OrdinalIgnoreCase)));

        // Every non-CTA scene should be traceable to at least one fact/entity signal.
        var untraceableScenes = content.SceneBreakdown
            .Where(s => !string.Equals(s.Role, "CTA", StringComparison.OrdinalIgnoreCase))
            .Where(s =>
                !extracted.Entities.Any(e => s.Narration.Contains(e, StringComparison.OrdinalIgnoreCase))
                && !factTokens.Any(t => s.Narration.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .Select(s => s.SceneNumber)
            .ToList();

        // Build a single normalized fact corpus used by downstream verification guards.
        var sourceFactCorpus = string.Join(" ",
            extracted.KeyFacts
                .Concat(extracted.Announcements)
                .Concat(extracted.Statistics)
                .Concat(extracted.Quotes))
            .ToLowerInvariant();

        // Guard against unsupported extrapolation:
        // if a scene makes hard future claims for domains not present in source facts, flag it.
        var speculativeDomains = new[] { "healthcare", "patient", "wait times", "home robots", "homes", "manufacturing", "factories", "logistics" };
        var overclaimScenes = content.SceneBreakdown
            .Where(s =>
                s.Narration.Contains(" will ", StringComparison.OrdinalIgnoreCase)
                || s.Narration.Contains(" is going to ", StringComparison.OrdinalIgnoreCase))
            .Where(s => speculativeDomains.Any(d =>
                s.Narration.Contains(d, StringComparison.OrdinalIgnoreCase)
                && !sourceFactCorpus.Contains(d, StringComparison.OrdinalIgnoreCase)))
            .Select(s => s.SceneNumber)
            .ToList();

        // Invented date guard:
        // Prefer strict matching against verified extracted dates.
        // If no verified dates exist, explicit dates are disallowed in News mode.
        var dateRegex = new System.Text.RegularExpressions.Regex(@"\b(?:jan|feb|mar|apr|may|jun|jul|aug|sep|sept|oct|nov|dec)[a-z]*\s+\d{1,2},?\s+\d{4}\b|\b\d{4}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var verifiedDates = (extracted.VerifiedPayload?.VerifiedDates ?? [])
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => d.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var inventedDateScenes = content.SceneBreakdown
            .Where(s => dateRegex.IsMatch(s.Narration))
            .Where(s =>
            {
                var matches = dateRegex.Matches(s.Narration).Select(m => m.Value.ToLowerInvariant());
                if (verifiedDates.Count == 0)
                    return true;

                return matches.Any(d => !verifiedDates.Any(v =>
                    v.Contains(d, StringComparison.OrdinalIgnoreCase)
                    || d.Contains(v, StringComparison.OrdinalIgnoreCase)));
            })
            .Select(s => s.SceneNumber)
            .ToList();

        // Unsupported platform/source guard (e.g., GitHub claim when research only mentions Hugging Face).
        var unsupportedPlatformScenes = content.SceneBreakdown
            .Where(s => PlatformTerms.Any(p => s.Narration.Contains(p, StringComparison.OrdinalIgnoreCase)))
            .Where(s => PlatformTerms.Any(p =>
                s.Narration.Contains(p, StringComparison.OrdinalIgnoreCase)
                && !sourceFactCorpus.Contains(p, StringComparison.OrdinalIgnoreCase)))
            .Select(s => s.SceneNumber)
            .ToList();

        // Unsupported external-entity guard:
        // prevent model-knowledge drift like unrelated company mentions not present in research.
        var unsupportedExternalEntityScenes = content.SceneBreakdown
            .Where(s => ExternalEntityTerms.Any(e => s.Narration.Contains(e, StringComparison.OrdinalIgnoreCase)))
            .Where(s => ExternalEntityTerms.Any(e =>
                s.Narration.Contains(e, StringComparison.OrdinalIgnoreCase)
                && !sourceFactCorpus.Contains(e, StringComparison.OrdinalIgnoreCase)
                && !extracted.Entities.Any(src => src.Contains(e, StringComparison.OrdinalIgnoreCase) || e.Contains(src, StringComparison.OrdinalIgnoreCase))))
            .Select(s => s.SceneNumber)
            .ToList();

        // Interpretation-vs-fact guard for News mode:
        // Flag interpretation-heavy claims when no attribution or uncertainty cue is present.
        var isLikelyNews = content.SceneBreakdown.Any(s =>
            NewsRoleSignals.Any(r => string.Equals(s.Role, r, StringComparison.OrdinalIgnoreCase)));
        var interpretationWithoutAttributionScenes = isLikelyNews
            ? content.SceneBreakdown
                .Where(s => InterpretationPhrases.Any(p => s.Narration.Contains(p, StringComparison.OrdinalIgnoreCase)))
                .Where(s => !AttributionOrUncertaintyCues.Any(c => s.Narration.Contains(c, StringComparison.OrdinalIgnoreCase)))
                .Select(s => s.SceneNumber)
                .ToList()
            : [];

        // Ensure news stays announcement-first, not future-heavy:
        // cap future-possibility-heavy scenes to <= 20% of non-CTA scenes (with small-scene grace up to 1 scene).
        var nonCtaScenes = content.SceneBreakdown
            .Where(s => !string.Equals(s.Role, "CTA", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var futureHeavyScenes = isLikelyNews
            ? nonCtaScenes
                .Where(s => FuturePossibilityCues.Any(c => s.Narration.Contains(c, StringComparison.OrdinalIgnoreCase)))
                .Select(s => s.SceneNumber)
                .ToList()
            : [];
        var allowedFutureSceneCount = Math.Max(1, (int)Math.Floor(nonCtaScenes.Count * 0.20));
        var futureDominanceViolation = futureHeavyScenes.Count > allowedFutureSceneCount;

        // Critical concept coverage guard:
        // If source contains a core concept cluster, generated scenes must cover it explicitly.
        var shouldCoverOmnimodel = OmnimodelSourceCues.Any(c => sourceFactCorpus.Contains(c, StringComparison.OrdinalIgnoreCase));
        var shouldCoverPhysicalAi = PhysicalAiSourceCues.Any(c => sourceFactCorpus.Contains(c, StringComparison.OrdinalIgnoreCase));
        var shouldCoverWorldModel = WorldModelSourceCues.Any(c => sourceFactCorpus.Contains(c, StringComparison.OrdinalIgnoreCase));
        var shouldCoverOpenEcosystem = OpenEcosystemSourceCues.Any(c => sourceFactCorpus.Contains(c, StringComparison.OrdinalIgnoreCase));

        var hasOmnimodelCoverage = content.SceneBreakdown.Any(s =>
            OmnimodelSceneCues.Any(c => s.Narration.Contains(c, StringComparison.OrdinalIgnoreCase)));
        var hasPhysicalAiCoverage = content.SceneBreakdown.Any(s =>
            PhysicalAiSceneCues.Any(c => s.Narration.Contains(c, StringComparison.OrdinalIgnoreCase)));
        var hasWorldModelCoverage = content.SceneBreakdown.Any(s =>
            WorldModelSceneCues.Any(c => s.Narration.Contains(c, StringComparison.OrdinalIgnoreCase)));
        var hasOpenEcosystemCoverage = content.SceneBreakdown.Any(s =>
            OpenEcosystemSceneCues.Any(c => s.Narration.Contains(c, StringComparison.OrdinalIgnoreCase)));

        var missingCriticalConcepts = new List<string>();
        if (shouldCoverOmnimodel && !hasOmnimodelCoverage) missingCriticalConcepts.Add("OPEN_OMNIMODEL");
        if (shouldCoverPhysicalAi && !hasPhysicalAiCoverage) missingCriticalConcepts.Add("PHYSICAL_AI_LOOP");
        if (shouldCoverWorldModel && !hasWorldModelCoverage) missingCriticalConcepts.Add("WORLD_SIMULATION");
        if (shouldCoverOpenEcosystem && !hasOpenEcosystemCoverage) missingCriticalConcepts.Add("OPEN_ECOSYSTEM_ACCESS");

        var totalExpectedSignals = extracted.Entities.Count + factTokens.Count;
        var matchedSignals = totalExpectedSignals - (missingEntities.Count + missingFactKeywords.Count);
        var groundingScore = totalExpectedSignals == 0 ? 1.0 : Math.Clamp((double)matchedSignals / totalExpectedSignals, 0, 1);

        // Pass when grounding score is strong and drift checks are clean.
        var passed = groundingScore >= 0.80
            && earlySceneGroundingMisses <= 1
            && untraceableScenes.Count == 0
            && overclaimScenes.Count == 0
            && inventedDateScenes.Count == 0
            && unsupportedPlatformScenes.Count == 0
            && unsupportedExternalEntityScenes.Count == 0
            && interpretationWithoutAttributionScenes.Count == 0
            && !futureDominanceViolation
            && missingCriticalConcepts.Count == 0
            && !hasAnalogyDrift;

        if (hasAnalogyDrift)
            missingFactKeywords.Insert(0, "FORBIDDEN_ANALOGY_DRIFT");
        if (earlySceneGroundingMisses > 1)
            missingFactKeywords.Insert(0, "EARLY_SCENE_GROUNDING_WEAK");
        if (untraceableScenes.Count > 0)
            missingFactKeywords.Insert(0, $"UNTRACEABLE_SCENES:{string.Join(",", untraceableScenes)}");
        if (overclaimScenes.Count > 0)
            missingFactKeywords.Insert(0, $"UNSUPPORTED_OVERCLAIM_SCENES:{string.Join(",", overclaimScenes)}");
        if (inventedDateScenes.Count > 0)
            missingFactKeywords.Insert(0, $"INVENTED_DATE_SCENES:{string.Join(",", inventedDateScenes)}");
        if (unsupportedPlatformScenes.Count > 0)
            missingFactKeywords.Insert(0, $"UNSUPPORTED_PLATFORM_SCENES:{string.Join(",", unsupportedPlatformScenes)}");
        if (unsupportedExternalEntityScenes.Count > 0)
            missingFactKeywords.Insert(0, $"UNSUPPORTED_EXTERNAL_ENTITY_SCENES:{string.Join(",", unsupportedExternalEntityScenes)}");
        if (interpretationWithoutAttributionScenes.Count > 0)
            missingFactKeywords.Insert(0, $"INTERPRETATION_WITHOUT_ATTRIBUTION_SCENES:{string.Join(",", interpretationWithoutAttributionScenes)}");
        if (futureDominanceViolation)
            missingFactKeywords.Insert(0, $"FUTURE_DOMINANCE_SCENES:{string.Join(",", futureHeavyScenes)}");
        if (missingCriticalConcepts.Count > 0)
            missingFactKeywords.Insert(0, $"MISSING_CRITICAL_CONCEPTS:{string.Join(",", missingCriticalConcepts)}");

        return new FactVerificationResult(
            passed,
            missingEntities,
            missingFactKeywords,
            GroundingScore: Math.Round(groundingScore, 2),
            TotalExpectedSignals: totalExpectedSignals,
            MatchedSignals: matchedSignals);
    }
}
