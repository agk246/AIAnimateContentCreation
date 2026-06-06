using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Services.Facebook;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Thin orchestration service for Facebook publishing. Keeps token persistence,
/// and delegates OAuth/upload details to specialized clients.
/// </summary>
public class FacebookService(
    IFacebookAuthClient authClient,
    IFacebookUploadClient uploadClient,
    ISocialTokenStore tokenStore) : IFacebookService
{
    private const string TokensFileName = "facebook-tokens.json";

    /// <summary>
    /// Builds the Meta OAuth URL used to connect a Facebook page.
    /// </summary>
    public string GetAuthUrl() => authClient.GetAuthUrl();

    /// <summary>
    /// Exchanges authorization code for page tokens and persists them.
    /// </summary>
    public async Task<FacebookPageTokens> ExchangeCodeAsync(string code)
    {
        var tokens = await authClient.ExchangeCodeAsync(code);
        SaveTokens(tokens);
        return tokens;
    }

    /// <summary>
    /// Publishes a Facebook page video after validating saved token state.
    /// </summary>
    public async Task<FacebookUploadResponse> UploadVideoAsync(
        string videoPath,
        string title,
        string description,
        List<string> hashtags)
    {
        var tokens = LoadTokens() ?? throw new InvalidOperationException("Facebook page not connected.");
        if (DateTime.UtcNow > tokens.ExpiresAt)
        {
            throw new InvalidOperationException("Facebook token expired. Please reconnect.");
        }

        return await uploadClient.UploadVideoAsync(videoPath, title, description, hashtags, tokens);
    }

    /// <summary>
    /// Loads persisted Facebook page tokens from storage.
    /// </summary>
    public FacebookPageTokens? LoadTokens()
        => tokenStore.Load<FacebookPageTokens>(TokensFileName);

    /// <summary>
    /// Disconnects Facebook by removing persisted page tokens.
    /// </summary>
    public void Disconnect()
        => tokenStore.Disconnect(TokensFileName);

    private void SaveTokens(FacebookPageTokens tokens)
        => tokenStore.Save(TokensFileName, tokens);
}
