using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Services.Instagram;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Thin orchestration service for Instagram. Delegates OAuth and upload work to
/// focused clients, and keeps token persistence concerns in one place.
/// </summary>
public class InstagramService(
    IInstagramAuthClient authClient,
    IInstagramUploadClient uploadClient,
    ISocialTokenStore tokenStore) : IInstagramService
{
    private const string TokensFileName = "instagram-tokens.json";

    /// <summary>
    /// Builds the Meta OAuth authorization URL for Instagram connect.
    /// </summary>
    public string GetAuthUrl() => authClient.GetAuthUrl();

    /// <summary>
    /// Exchanges authorization code for long-lived Instagram tokens and persists them.
    /// </summary>
    public async Task<InstagramTokens> ExchangeCodeAsync(string code)
    {
        var tokens = await authClient.ExchangeCodeAsync(code);
        SaveTokens(tokens);
        return tokens;
    }

    /// <summary>
    /// Publishes a reel by loading saved tokens, validating token lifetime,
    /// and delegating upload behavior to the upload client.
    /// </summary>
    public async Task<InstagramUploadResponse> UploadReelAsync(
        string videoPath,
        string caption,
        List<string> hashtags,
        bool shareToFeed = true)
    {
        var tokens = LoadTokens() ?? throw new InvalidOperationException("Instagram account not connected.");
        CheckTokenExpiry(tokens);

        return await uploadClient.UploadReelAsync(videoPath, caption, hashtags, tokens, shareToFeed);
    }

    /// <summary>
    /// Loads persisted Instagram tokens from storage.
    /// </summary>
    public InstagramTokens? LoadTokens()
        => tokenStore.Load<InstagramTokens>(TokensFileName);

    /// <summary>
    /// Disconnects Instagram by removing persisted tokens.
    /// </summary>
    public void Disconnect()
        => tokenStore.Disconnect(TokensFileName);

    private void SaveTokens(InstagramTokens tokens)
        => tokenStore.Save(TokensFileName, tokens);

    private static void CheckTokenExpiry(InstagramTokens tokens)
    {
        if (DateTime.UtcNow > tokens.ExpiresAt)
        {
            throw new InvalidOperationException(
                "Instagram token has expired (Meta tokens last ~60 days). Please reconnect.");
        }
    }
}
