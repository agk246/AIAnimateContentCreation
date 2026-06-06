using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Services.YouTube;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Thin orchestrator for YouTube workflows. Keeps token persistence and delegates platform operations
/// to focused clients (Auth, Status, Upload).
/// </summary>
public class YouTubeService(
    IYouTubeAuthClient authClient,
    IYouTubeStatusClient statusClient,
    IYouTubeUploadClient uploadClient,
    ISocialTokenStore tokenStore) : IYouTubeService
{
    private const string TokensFileName = "youtube-tokens.json";

    /// <summary>
    /// Returns the Google OAuth URL to connect a YouTube account.
    /// </summary>
    public string GetAuthUrl() => authClient.GetAuthUrl();

    /// <summary>
    /// Exchanges OAuth code for tokens and persists them.
    /// </summary>
    public async Task<YouTubeTokens> ExchangeCodeAsync(string code)
    {
        var tokens = await authClient.ExchangeCodeAsync(code);
        SaveTokens(tokens);
        return tokens;
    }

    /// <summary>
    /// Fetches playlists for the connected channel with a valid token.
    /// </summary>
    public async Task<List<YouTubePlaylist>> GetPlaylistsAsync()
    {
        var accessToken = await GetValidTokenAsync();
        return await statusClient.GetPlaylistsAsync(accessToken);
    }

    /// <summary>
    /// Uploads a generated video and optional metadata (playlist/thumbnail) to YouTube.
    /// </summary>
    public async Task<YouTubeUploadResponse> UploadVideoAsync(
        string videoPath,
        string title,
        string description,
        string[] tags,
        string privacy,
        bool madeForKids,
        string? playlistId = null,
        string? thumbnailPath = null)
    {
        var accessToken = await GetValidTokenAsync();
        return await uploadClient.UploadVideoAsync(
            videoPath,
            accessToken,
            title,
            description,
            tags,
            privacy,
            madeForKids,
            playlistId,
            thumbnailPath);
    }

    /// <summary>
    /// Loads stored YouTube tokens for the current app context.
    /// </summary>
    public YouTubeTokens? LoadTokens()
        => tokenStore.Load<YouTubeTokens>(TokensFileName);

    /// <summary>
    /// Disconnects YouTube by deleting saved token state.
    /// </summary>
    public void Disconnect()
        => tokenStore.Disconnect(TokensFileName);

    private async Task<string> GetValidTokenAsync()
    {
        var tokens = LoadTokens() ?? throw new InvalidOperationException("YouTube account not connected.");
        return DateTime.UtcNow < tokens.ExpiresAt
            ? tokens.AccessToken
            : await RefreshAccessTokenAsync(tokens);
    }

    private async Task<string> RefreshAccessTokenAsync(YouTubeTokens tokens)
    {
        await authClient.RefreshAccessTokenAsync(tokens);
        SaveTokens(tokens);
        return tokens.AccessToken;
    }

    private void SaveTokens(YouTubeTokens tokens)
        => tokenStore.Save(TokensFileName, tokens);
}
