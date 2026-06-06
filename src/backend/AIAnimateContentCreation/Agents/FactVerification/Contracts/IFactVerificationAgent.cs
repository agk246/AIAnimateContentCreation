using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;

namespace AIAnimateContentCreation.Agents.FactVerification.Contracts;

public interface IFactVerificationAgent
{
    FactVerificationResult Verify(ContentResponse content, FactExtractionResult extracted);
}

public sealed record FactVerificationResult(
    bool Passed,
    List<string> MissingEntities,
    List<string> MissingFactKeywords,
    double GroundingScore,
    int TotalExpectedSignals,
    int MatchedSignals);
