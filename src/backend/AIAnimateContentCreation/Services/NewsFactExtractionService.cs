using System.Text.RegularExpressions;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Lightweight deterministic extractor for news facts used by content generation.
/// Ensures we pass structured facts (not full article text) into the video pipeline.
/// </summary>
public class NewsFactExtractionService
{
    private static readonly Dictionary<NewsCategory, string[]> CategoryKeywords = new()
    {
        [NewsCategory.BreakingNews]   = ["breaking", "urgent", "just in", "alert"],
        [NewsCategory.AIProductLaunch]= ["launch", "released", "announced", "rollout", "preview", "debut"],
        [NewsCategory.AIResearch]     = ["research", "paper", "study", "benchmark", "model", "arxiv", "findings"],
        [NewsCategory.AIJobs]         = ["hiring", "jobs", "layoff", "talent", "workforce", "recruitment"],
        [NewsCategory.AIRegulation]   = ["regulation", "policy", "compliance", "act", "law", "government", "eu ai act"],
        [NewsCategory.AIInvestment]   = ["funding", "investment", "acquire", "valuation", "raised", "series a", "series b"],
        [NewsCategory.AITools]        = ["tool", "platform", "assistant", "api", "plugin", "workflow", "automation"],
        [NewsCategory.AIEducation]    = ["course", "learn", "education", "training", "tutorial", "curriculum"],
    };

    public string Categorize(NewsItem item)
    {
        var hay = $"{item.Title} {item.Description}".ToLowerInvariant();
        var best = NewsCategory.BreakingNews;
        var bestScore = 0;

        foreach (var (cat, keys) in CategoryKeywords)
        {
            var score = keys.Count(k => hay.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (score > bestScore)
            {
                best = cat;
                bestScore = score;
            }
        }

        if (bestScore == 0)
            return NewsCategory.BreakingNews.ToString();

        return best.ToString();
    }

    public NewsFact ExtractFact(NewsItem item)
    {
        var keyFacts = BuildKeyFacts(item);
        return new NewsFact
        {
            Headline = item.Title,
            Source = item.Source,
            Date = item.Date,
            KeyFacts = keyFacts,
            Impact = BuildImpact(item.Title, item.Description, keyFacts),
        };
    }

    private static List<string> BuildKeyFacts(NewsItem item)
    {
        var text = $"{item.Title}. {item.Description}".Trim();
        var sentences = Regex.Split(text, @"(?<=[.!?])\s+")
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();

        // Prefer concrete fact-like lines with numerics or named entities.
        var scored = sentences
            .Select(s => new
            {
                Text = s,
                Score = (Regex.IsMatch(s, @"\d") ? 2 : 0)
                      + (Regex.IsMatch(s, @"\b(OpenAI|Google|Meta|Microsoft|Anthropic|NVIDIA|Amazon|Tesla|EU|US|China)\b", RegexOptions.IgnoreCase) ? 2 : 0)
                      + Math.Min(2, s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length / 8)
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Text.Length)
            .Take(3)
            .Select(x => x.Text.TrimEnd('.', '!', '?'))
            .ToList();

        if (scored.Count == 0 && !string.IsNullOrWhiteSpace(item.Title))
            scored.Add(item.Title);

        return scored;
    }

    private static string BuildImpact(string title, string description, List<string> keyFacts)
    {
        var hay = $"{title} {description}".ToLowerInvariant();
        if (hay.Contains("regulation") || hay.Contains("policy") || hay.Contains("law"))
            return "Could change compliance requirements, governance timelines, and enterprise adoption strategy.";
        if (hay.Contains("funding") || hay.Contains("investment") || hay.Contains("acquire"))
            return "Signals market momentum and shifts competitive pressure across AI products and startups.";
        if (hay.Contains("launch") || hay.Contains("released") || hay.Contains("api"))
            return "Likely to affect product capabilities, developer workflows, and near-term user expectations.";

        return keyFacts.Count > 0
            ? "Directly affects how teams prioritize AI tooling, risk, and rollout decisions."
            : "Potential impact on AI adoption, execution speed, and competitive positioning.";
    }
}
