namespace AIAnimateContentCreation.Agents.FactExtraction.Contracts;

public interface IFactExtractionAgent
{
    FactExtractionResult Extract(string topic, string? researchContext);
}

public sealed record FactExtractionResult(
    List<string> KeyFacts,
    List<string> Entities,
    List<string> Statistics,
    List<string> Quotes,
    List<string> Announcements,
    string GroundingBlock,
    VerifiedResearchPayload? VerifiedPayload = null);

public sealed record VerifiedResearchPayload(
    List<string> VerifiedFacts,
    List<string> VerifiedEntities,
    List<string> VerifiedDates,
    List<string> VerifiedQuotes);
