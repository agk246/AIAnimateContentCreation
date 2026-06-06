using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Application-facing Facebook publishing service abstraction.
/// </summary>
public interface IFacebookService
{
    string GetAuthUrl();
    Task<FacebookPageTokens> ExchangeCodeAsync(string code);
    Task<FacebookUploadResponse> UploadVideoAsync(string videoPath, string title, string description, List<string> hashtags);
    FacebookPageTokens? LoadTokens();
    void Disconnect();
}
