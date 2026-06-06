using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.YouTube;

/// <summary>
/// Handles YouTube OAuth concerns (auth URL, code exchange, refresh, channel profile lookup).
/// </summary>
public interface IYouTubeAuthClient
{
    string GetAuthUrl();
    Task<YouTubeTokens> ExchangeCodeAsync(string code);
    Task<string> RefreshAccessTokenAsync(YouTubeTokens tokens);
}
