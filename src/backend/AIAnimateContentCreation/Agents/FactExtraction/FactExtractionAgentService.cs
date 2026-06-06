using System.Text;
using System.Text.RegularExpressions;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;

namespace AIAnimateContentCreation.Agents.FactExtraction;

public sealed class FactExtractionAgentService : IFactExtractionAgent
{
    public FactExtractionResult Extract(string topic, string? researchContext)
    {
        if (string.IsNullOrWhiteSpace(researchContext))
            return new FactExtractionResult([], [], [], [], [], string.Empty, null);

        var lines = researchContext
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 20)
            .Take(24)
            .ToList();

        var keyFacts = lines
            .Where(l =>
                l.Contains("released", StringComparison.OrdinalIgnoreCase)
                || l.Contains("launched", StringComparison.OrdinalIgnoreCase)
                || l.Contains("announced", StringComparison.OrdinalIgnoreCase)
                || Regex.IsMatch(l, @"\b\d+(\.\d+)?\s?(b|m|million|billion|%)\b", RegexOptions.IgnoreCase))
            .Take(8)
            .ToList();
        if (keyFacts.Count == 0) keyFacts = lines.Take(8).ToList();

        var statistics = lines
            .Where(l => Regex.IsMatch(l, @"\b\d+(\.\d+)?\s?(b|m|million|billion|%)\b", RegexOptions.IgnoreCase))
            .Take(8)
            .ToList();

        var quotes = lines
            .Where(l => l.Contains('"') || l.Contains(" said ", StringComparison.OrdinalIgnoreCase))
            .Take(6)
            .ToList();

        var announcements = lines
            .Where(l =>
                l.Contains("released", StringComparison.OrdinalIgnoreCase)
                || l.Contains("announced", StringComparison.OrdinalIgnoreCase)
                || l.Contains("launched", StringComparison.OrdinalIgnoreCase)
                || l.Contains("introduced", StringComparison.OrdinalIgnoreCase))
            .Take(8)
            .ToList();

        var dateRegex = new Regex(@"\b(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\s+\d{1,2},?\s+\d{4}\b|\b\d{4}-\d{2}-\d{2}\b", RegexOptions.IgnoreCase);
        var verifiedDates = lines
            .SelectMany(l => dateRegex.Matches(l).Select(m => m.Value.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();

        var quoteRegex = new Regex("\"([^\"]{12,220})\"", RegexOptions.Compiled);
        var verifiedQuotes = lines
            .SelectMany(l => quoteRegex.Matches(l).Select(m => m.Groups[1].Value.Trim()))
            .Where(q => q.Length > 12)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        var entityRegex = new Regex(@"\b([A-Z][a-zA-Z0-9]+(?:[- ][A-Z0-9][a-zA-Z0-9]+)*)\b", RegexOptions.Compiled);
        var entities = lines
            .SelectMany(l => entityRegex.Matches(l).Select(m => m.Value.Trim()))
            .Where(e => e.Length > 2)
            .Where(e => !new[] { "The", "This", "That", "And", "For", "With", "From", "News" }.Contains(e, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("NEWS FACT GROUNDING (MANDATORY):");
        sb.AppendLine($"Primary Topic: {topic}");
        sb.AppendLine("Use these KEY FACTS explicitly in scene narration:");
        foreach (var fact in keyFacts) sb.AppendLine($"- {fact}");
        sb.AppendLine("Use these ENTITIES explicitly across scenes:");
        foreach (var entity in entities) sb.AppendLine($"- {entity}");
        if (statistics.Count > 0)
        {
            sb.AppendLine("Use these STATISTICS where relevant:");
            foreach (var stat in statistics) sb.AppendLine($"- {stat}");
        }
        if (quotes.Count > 0)
        {
            sb.AppendLine("Use these QUOTES/paraphrased statements where relevant:");
            foreach (var quote in quotes) sb.AppendLine($"- {quote}");
        }
        if (announcements.Count > 0)
        {
            sb.AppendLine("Use these ANNOUNCEMENTS explicitly:");
            foreach (var ann in announcements) sb.AppendLine($"- {ann}");
        }
        sb.AppendLine("STRICT RULES:");
        sb.AppendLine("- Every scene must reference at least one key fact or one named entity from above.");
        sb.AppendLine("- Avoid generic explanations that could apply to any AI topic.");
        sb.AppendLine("- Mention concrete release details: model names, versions, organizations, dates when present.");
        sb.AppendLine("- News balance target: 60% facts, 25% explanation, 15% storytelling.");

        var verifiedPayload = new VerifiedResearchPayload(
            VerifiedFacts: keyFacts,
            VerifiedEntities: entities,
            VerifiedDates: verifiedDates,
            VerifiedQuotes: verifiedQuotes.Count > 0 ? verifiedQuotes : quotes.Take(8).ToList());

        return new FactExtractionResult(keyFacts, entities, statistics, quotes, announcements, sb.ToString(), verifiedPayload);
    }
}
