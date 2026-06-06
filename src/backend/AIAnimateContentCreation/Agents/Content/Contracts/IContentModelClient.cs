namespace AIAnimateContentCreation.Agents.Content.Contracts;

/// <summary>
/// Shared OpenAI chat transport for content-agent workflows.
/// </summary>
public interface IContentModelClient
{
    Task<string> CompleteChatAsync(
        string model,
        int maxTokens,
        IReadOnlyList<object> messages,
        object? responseFormat = null,
        CancellationToken ct = default);
}
