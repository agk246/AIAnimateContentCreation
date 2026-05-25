using System.Text.RegularExpressions;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Validates extracted news facts before content generation.
/// Keeps only precise, non-generic, minimally grounded facts and adds confidence.
/// </summary>
public class NewsFactValidationService
{
    private static readonly Dictionary<string, int> SourceReliabilityMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Reuters"] = 98,
        ["Associated Press"] = 97,
        ["AP"] = 97,
        ["BBC"] = 96,
        ["Financial Times"] = 96,
        ["Wall Street Journal"] = 96,
        ["The New York Times"] = 95,
        ["Google Blog"] = 95,
        ["OpenAI Blog"] = 95,
        ["Microsoft Blog"] = 94,
        ["Anthropic"] = 92,
        ["The Verge"] = 86,
        ["TechCrunch"] = 84,
        ["Wired"] = 83,
    };

    private static readonly HashSet<string> GenericPhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "this is important",
        "changes everything",
        "big impact",
        "very significant",
        "people are talking about it"
    };

    public List<ValidatedNewsFact> Validate(IEnumerable<NewsFact> facts)
    {
        var result = new List<ValidatedNewsFact>();
        foreach (var f in facts)
        {
            var warnings = new List<string>();
            var normalizedFacts = f.KeyFacts
                .Select(k => k.Trim())
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Where(k => !GenericPhrases.Contains(k))
                .ToList();

            var duplicateCount = Math.Max(0, normalizedFacts.Count
                - normalizedFacts.Distinct(StringComparer.OrdinalIgnoreCase).Count());

            var cleanedFacts = f.KeyFacts
                .Select(k => k.Trim())
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Where(k => !GenericPhrases.Contains(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(5)
                .ToList();

            if (cleanedFacts.Count == 0)
                warnings.Add("No concrete key facts found after filtering.");

            if (string.IsNullOrWhiteSpace(f.Source))
                warnings.Add("Missing source.");
            if (string.IsNullOrWhiteSpace(f.Date))
                warnings.Add("Missing date.");
            if (string.IsNullOrWhiteSpace(f.Impact))
                warnings.Add("Missing impact summary.");

            var hasNumericEvidence = cleanedFacts.Any(k => Regex.IsMatch(k, @"\d"));
            var hasNamedEntity = cleanedFacts.Any(k => Regex.IsMatch(k, @"\b(OpenAI|Google|Meta|Microsoft|Anthropic|NVIDIA|Amazon|EU|US|China)\b", RegexOptions.IgnoreCase));
            var confidence = 0.45
                + (string.IsNullOrWhiteSpace(f.Source) ? 0 : 0.15)
                + (string.IsNullOrWhiteSpace(f.Date) ? 0 : 0.10)
                + (hasNumericEvidence ? 0.15 : 0)
                + (hasNamedEntity ? 0.10 : 0)
                + (cleanedFacts.Count >= 2 ? 0.10 : 0);

            confidence = Math.Clamp(confidence - (warnings.Count * 0.07), 0.05, 0.99);

            var sourceReliability = ResolveSourceReliability(f.Source);
            var factCountScore = Math.Min(100, cleanedFacts.Count * 20);
            var duplicatePenaltyScore = Math.Max(0, 100 - (duplicateCount * 18));
            var freshness = ComputeFreshnessScore(f.Date);
            var finalScore = (int)Math.Round(
                sourceReliability * 0.40 +
                factCountScore * 0.25 +
                duplicatePenaltyScore * 0.15 +
                freshness * 0.20);

            finalScore = Math.Clamp(finalScore - (warnings.Count * 5), 0, 100);

            result.Add(new ValidatedNewsFact
            {
                Headline = f.Headline,
                Source = f.Source,
                Date = f.Date,
                KeyFacts = cleanedFacts,
                Impact = f.Impact,
                Confidence = Math.Round(confidence, 2),
                Warnings = warnings,
                NewsScore = new NewsScore
                {
                    SourceReliability = sourceReliability,
                    FactCount = cleanedFacts.Count,
                    DuplicateCount = duplicateCount,
                    Freshness = freshness,
                    FinalScore = finalScore
                }
            });
        }

        return result;
    }

    private static int ResolveSourceReliability(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return 20; // Unknown Website baseline

        foreach (var kvp in SourceReliabilityMap)
        {
            if (source.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                return kvp.Value;
        }

        if (source.Contains("blog", StringComparison.OrdinalIgnoreCase))
            return 40; // Random Blog baseline

        return 55; // Known-but-unmapped publication
    }

    private static int ComputeFreshnessScore(string? dateValue)
    {
        if (string.IsNullOrWhiteSpace(dateValue))
            return 45;

        if (!DateTimeOffset.TryParse(dateValue, out var parsed))
            return 45;

        var ageDays = (DateTimeOffset.UtcNow - parsed.ToUniversalTime()).TotalDays;
        if (ageDays <= 1) return 100;
        if (ageDays <= 3) return 95;
        if (ageDays <= 7) return 88;
        if (ageDays <= 14) return 76;
        if (ageDays <= 30) return 62;
        if (ageDays <= 90) return 45;
        return 30;
    }
}
