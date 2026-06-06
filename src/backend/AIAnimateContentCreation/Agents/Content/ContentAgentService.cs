using AIAnimateContentCreation.Agents.Content.Contracts;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Content;

/// <summary>
/// Content agent wrapper over <see cref="ContentAiService"/>.
/// Keeps a stable agent contract while preserving existing service behavior.
/// </summary>
public sealed class ContentAgentService(ContentAiService contentAiService) : IContentAgent
{
    public Task<string> GenerateRawContentAsync(
        string topic,
        string contentTone = "educational",
        string language = "english",
        string? researchContext = null,
        int sceneCount = 0,
        int targetDurationSecs = 180,
        string videoMode = "short")
        => contentAiService.GenerateRawContentAsync(
            topic, contentTone, language, researchContext, sceneCount, targetDurationSecs, videoMode);

    public Task<string> ChatRefineAsync(
        string topic,
        string currentContent,
        List<ChatTurn> history,
        string userMessage)
        => contentAiService.ChatRefineAsync(topic, currentContent, history, userMessage);

    public Task<ContentResponse> GenerateAsync(
        string topic,
        int sceneCount = 0,
        string contentTone = "educational",
        string language = "english",
        string? researchContext = null,
        VerifiedResearchPayload? verifiedPayload = null,
        string imageModel = "unsplash",
        int targetDurationSecs = 180,
        SceneContinuityContext? continuity = null)
        => contentAiService.GenerateAsync(
            topic, sceneCount, contentTone, language, researchContext, verifiedPayload, imageModel, targetDurationSecs, continuity);
}
