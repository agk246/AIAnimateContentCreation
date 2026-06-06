namespace AIAnimateContentCreation.Agents.Scene.Contracts;

/// <summary>
/// Transport contract for Scene agent model calls.
/// </summary>
public interface ISceneModelClient
{
    /// <summary>
    /// Sends a single chat-completions request and returns assistant text content.
    /// </summary>
    Task<string> CompleteChatAsync(
        string model,
        int maxTokens,
        IReadOnlyList<object> messages,
        CancellationToken ct = default);
}
