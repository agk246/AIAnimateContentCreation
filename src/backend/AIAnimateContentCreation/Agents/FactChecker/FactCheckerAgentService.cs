using AIAnimateContentCreation.Agents.FactChecker.Contracts;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.FactChecker;

public sealed class FactCheckerAgentService : IFactCheckerAgent
{
    private static readonly char[] SentenceSplitChars = ['.', '!', '?'];

    public FactCheckerResult Check(ContentResponse content, FactExtractionResult extracted)
    {
        var factTokens = extracted.KeyFacts
            .Concat(extracted.Announcements)
            .SelectMany(f => f.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(t => t.Trim(',', '.', ':', ';', '"', '\''))
            .Where(t => t.Length > 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(36)
            .ToList();

        var checks = new List<SceneClaimCheck>();
        var unsupported = new List<int>();

        foreach (var scene in content.SceneBreakdown.OrderBy(s => s.SceneNumber))
        {
            if (string.Equals(scene.Role, "CTA", StringComparison.OrdinalIgnoreCase))
                continue;

            var claims = scene.Narration
                .Split(SentenceSplitChars, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            if (claims.Count == 0)
                claims.Add(scene.Narration);

            var sceneUnsupported = false;
            foreach (var claim in claims)
            {
                var entityMatches = extracted.Entities.Count(e => claim.Contains(e, StringComparison.OrdinalIgnoreCase));
                var tokenMatches = factTokens.Count(t => claim.Contains(t, StringComparison.OrdinalIgnoreCase));
                var rawScore = (entityMatches * 2.0) + tokenMatches;
                var confidence = Math.Clamp(rawScore / 6.0, 0, 1); // 2 entity hits + 2 token hits ~= high confidence
                var supported = entityMatches > 0 || tokenMatches > 0;

                checks.Add(new SceneClaimCheck(
                    scene.SceneNumber,
                    claim,
                    supported,
                    FoundInResearch: supported,
                    Confidence: Math.Round(confidence, 2)));

                if (!supported || confidence < 0.34)
                    sceneUnsupported = true;
            }

            if (sceneUnsupported)
                unsupported.Add(scene.SceneNumber);
        }

        return new FactCheckerResult(checks, unsupported);
    }
}
