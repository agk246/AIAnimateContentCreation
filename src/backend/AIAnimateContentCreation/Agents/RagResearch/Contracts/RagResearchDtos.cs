namespace AIAnimateContentCreation.Agents.RagResearch.Contracts;

public sealed class ResearchFactDto
{
    public string Fact { get; init; } = string.Empty;
    public string SourceUrl { get; init; } = string.Empty;
    public string SourceTitle { get; init; } = string.Empty;
    public double Confidence { get; init; }
}

public sealed record RagUrlRequest(string Topic, string Url, bool Refresh = false);
public sealed record RagTopicRequest(string Topic, int MaxUrls = 8, bool Refresh = false);

public sealed record RagResearchResponse(
    string Topic,
    List<ResearchFactDto> Facts,
    List<string> Entities,
    string GroundedSummary);
