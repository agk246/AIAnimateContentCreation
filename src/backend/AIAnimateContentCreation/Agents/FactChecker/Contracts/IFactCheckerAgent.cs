using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.FactChecker.Contracts;

public sealed record SceneClaimCheck(
    int Scene,
    string Claim,
    bool SupportedByResearch,
    bool FoundInResearch,
    double Confidence);

public sealed record FactCheckerResult(
    List<SceneClaimCheck> Checks,
    List<int> UnsupportedScenes);

public interface IFactCheckerAgent
{
    FactCheckerResult Check(ContentResponse content, FactExtractionResult extracted);
}
