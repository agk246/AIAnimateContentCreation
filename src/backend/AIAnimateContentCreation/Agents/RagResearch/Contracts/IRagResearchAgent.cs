namespace AIAnimateContentCreation.Agents.RagResearch.Contracts;

public interface IRagResearchAgent
{
    Task<RagResearchResponse> RunUrlRagAsync(RagUrlRequest request, CancellationToken ct = default);
    Task<RagResearchResponse> RunTopicRagAsync(RagTopicRequest request, CancellationToken ct = default);
}

