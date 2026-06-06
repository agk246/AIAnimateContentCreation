using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Application-facing Instagram publishing service abstraction.
/// </summary>
public interface IInstagramService
{
    string GetAuthUrl();
    Task<InstagramTokens> ExchangeCodeAsync(string code);
    Task<InstagramUploadResponse> UploadReelAsync(string videoPath, string caption, List<string> hashtags, bool shareToFeed = true);
    InstagramTokens? LoadTokens();
    void Disconnect();
}
