using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Facebook;

/// <summary>
/// Handles Facebook OAuth flow and page-token resolution.
/// </summary>
public interface IFacebookAuthClient
{
    string GetAuthUrl();
    Task<FacebookPageTokens> ExchangeCodeAsync(string code);
}
