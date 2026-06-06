using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;

namespace AIAnimateContentCreation.Agents.Content.Contracts;

/// <summary>
/// Agent contract for content generation and conversational refinement.
/// </summary>
public interface IContentAgent
{
    Task<string> GenerateRawContentAsync(
        string topic,
        string contentTone = "educational",
        string language = "english",
        string? researchContext = null,
        int sceneCount = 0,
        int targetDurationSecs = 180,
        string videoMode = "short");

    Task<string> ChatRefineAsync(
        string topic,
        string currentContent,
        List<ChatTurn> history,
        string userMessage);

    Task<ContentResponse> GenerateAsync(
        string topic,
        int sceneCount = 0,
        string contentTone = "educational",
        string language = "english",
        string? researchContext = null,
        VerifiedResearchPayload? verifiedPayload = null,
        string imageModel = "unsplash",
        int targetDurationSecs = 180,
        SceneContinuityContext? continuity = null);
}
