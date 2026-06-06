using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Instagram;

/// <summary>
/// Handles Instagram OAuth responsibilities such as authorization URL generation
/// and access-token exchange.
/// </summary>
public interface IInstagramAuthClient
{
    string GetAuthUrl();
    Task<InstagramTokens> ExchangeCodeAsync(string code);
}
