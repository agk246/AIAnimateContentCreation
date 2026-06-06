using System.Net.Http.Headers;
using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.YouTube;

/// <summary>
/// Concrete OAuth client for Google/YouTube authentication flows.
/// </summary>
public class YouTubeAuthClient(
    IConfiguration config,
    IHttpClientFactory httpClientFactory) : IYouTubeAuthClient
{
    private string ClientId => config["YouTube:ClientId"] ?? throw new InvalidOperationException("YouTube:ClientId not configured in appsettings.json.");
    private string ClientSecret => config["YouTube:ClientSecret"] ?? throw new InvalidOperationException("YouTube:ClientSecret not configured in appsettings.json.");
    private string RedirectUri => config["YouTube:RedirectUri"] ?? "http://localhost:5001/api/youtube/callback";

    private const string Scope =
        "https://www.googleapis.com/auth/youtube.upload " +
        "https://www.googleapis.com/auth/youtube.readonly " +
        "https://www.googleapis.com/auth/youtube";

    /// <summary>
    /// Builds the Google consent URL used to connect a YouTube account.
    /// </summary>
    public string GetAuthUrl()
        => "https://accounts.google.com/o/oauth2/v2/auth" +
           $"?client_id={Uri.EscapeDataString(ClientId)}" +
           $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
           $"&response_type=code" +
           $"&scope={Uri.EscapeDataString(Scope)}" +
           $"&access_type=offline" +
           $"&prompt=consent";

    /// <summary>
    /// Exchanges the OAuth authorization code for access and refresh tokens.
    /// </summary>
    public async Task<YouTubeTokens> ExchangeCodeAsync(string code)
    {
        var client = httpClientFactory.CreateClient();
        var resp = await client.PostAsync("https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = ClientId,
                ["client_secret"] = ClientSecret,
                ["redirect_uri"] = RedirectUri,
                ["grant_type"] = "authorization_code",
            }));

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Token exchange failed ({(int)resp.StatusCode}): {body}");
        }

        var doc = JsonDocument.Parse(body).RootElement;
        var accessToken = doc.GetProperty("access_token").GetString()!;
        var refreshToken = doc.TryGetProperty("refresh_token", out var rt) ? rt.GetString()! : string.Empty;
        var expiresIn = doc.GetProperty("expires_in").GetInt32();
        var (channelName, channelId) = await GetChannelInfoAsync(accessToken);

        return new YouTubeTokens
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn - 60),
            ChannelName = channelName,
            ChannelId = channelId,
        };
    }

    /// <summary>
    /// Refreshes an expired access token by using the stored refresh token.
    /// </summary>
    public async Task<string> RefreshAccessTokenAsync(YouTubeTokens tokens)
    {
        var client = httpClientFactory.CreateClient();
        var resp = await client.PostAsync("https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["refresh_token"] = tokens.RefreshToken,
                ["client_id"] = ClientId,
                ["client_secret"] = ClientSecret,
                ["grant_type"] = "refresh_token",
            }));

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Token refresh failed: {body}");
        }

        var doc = JsonDocument.Parse(body).RootElement;
        tokens.AccessToken = doc.GetProperty("access_token").GetString()!;
        tokens.ExpiresAt = DateTime.UtcNow.AddSeconds(doc.GetProperty("expires_in").GetInt32() - 60);
        return tokens.AccessToken;
    }

    private async Task<(string name, string id)> GetChannelInfoAsync(string accessToken)
    {
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var json = await client.GetStringAsync("https://www.googleapis.com/youtube/v3/channels?part=snippet&mine=true");
        var items = JsonDocument.Parse(json).RootElement.GetProperty("items");
        if (items.GetArrayLength() == 0)
        {
            return ("My Channel", string.Empty);
        }

        var channel = items[0];
        return (
            channel.GetProperty("snippet").GetProperty("title").GetString() ?? "My Channel",
            channel.GetProperty("id").GetString() ?? string.Empty
        );
    }
}
