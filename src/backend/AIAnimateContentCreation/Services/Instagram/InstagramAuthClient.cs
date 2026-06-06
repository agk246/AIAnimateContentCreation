using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Instagram;

/// <summary>
/// Meta OAuth client used by the Instagram service to connect an account and resolve
/// the professional IG account mapped to managed Facebook pages.
/// </summary>
public class InstagramAuthClient(
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    ILogger<InstagramAuthClient> logger) : IInstagramAuthClient
{
    private const string GraphBase = "https://graph.facebook.com/v25.0";

    private string AppId =>
        config["Instagram:AppId"]
        ?? throw new InvalidOperationException("Instagram:AppId not configured.");

    private string AppSecret =>
        config["Instagram:AppSecret"]
        ?? throw new InvalidOperationException("Instagram:AppSecret not configured.");

    private string RedirectUri =>
        config["Instagram:RedirectUri"]
        ?? throw new InvalidOperationException("Instagram:RedirectUri not configured.");

    public string GetAuthUrl()
    {
        const string scopes =
            "pages_show_list,pages_read_engagement,instagram_basic,instagram_content_publish,business_management";

        logger.LogInformation("Instagram GetAuthUrl - AppId: {AppId}, RedirectUri: {RedirectUri}", AppId, RedirectUri);

        return "https://www.facebook.com/v25.0/dialog/oauth"
            + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
            + $"&scope={Uri.EscapeDataString(scopes)}"
            + "&response_type=code"
            + "&auth_type=rerequest";
    }

    public async Task<InstagramTokens> ExchangeCodeAsync(string code)
    {
        var client = httpClientFactory.CreateClient();

        var tokenUrl =
            $"{GraphBase}/oauth/access_token"
            + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
            + $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}"
            + $"&code={Uri.EscapeDataString(code.Trim())}";

        var tokenHttpResp = await client.GetAsync(tokenUrl);
        var tokenResp = await tokenHttpResp.Content.ReadAsStringAsync();
        if (!tokenHttpResp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Short token exchange failed: {tokenResp}");
        }

        using var shortDoc = JsonDocument.Parse(tokenResp);
        var shortToken = shortDoc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Short access token missing.");

        var longUrl =
            $"{GraphBase}/oauth/access_token"
            + "?grant_type=fb_exchange_token"
            + $"&client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}"
            + $"&fb_exchange_token={Uri.EscapeDataString(shortToken)}";

        var longHttpResp = await client.GetAsync(longUrl);
        var longResp = await longHttpResp.Content.ReadAsStringAsync();
        if (!longHttpResp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Long token exchange failed: {longResp}");
        }

        using var longDoc = JsonDocument.Parse(longResp);
        var longToken = longDoc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Long access token missing.");

        var expiresIn = longDoc.RootElement.TryGetProperty("expires_in", out var ei)
            ? ei.GetInt64()
            : 5_184_000L;

        var (igUserId, username) = await GetIgAccountAsync(client, longToken);

        return new InstagramTokens
        {
            AccessToken = longToken,
            IgUserId = igUserId,
            Username = username,
            ExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn - 3600)
        };
    }

    private async Task<(string igUserId, string username)> GetIgAccountAsync(HttpClient client, string token)
    {
        var pagesUrl =
            $"{GraphBase}/me/accounts"
            + "?fields=id,name,access_token"
            + $"&access_token={Uri.EscapeDataString(token)}";

        using var pagesDoc = JsonDocument.Parse(await client.GetStringAsync(pagesUrl));
        var pages = pagesDoc.RootElement.GetProperty("data").EnumerateArray().ToList();

        foreach (var page in pages)
        {
            var pageId = page.GetProperty("id").GetString()!;
            if (!page.TryGetProperty("access_token", out var pageTokenElement))
            {
                continue;
            }

            var pageToken = pageTokenElement.GetString()!;
            var igUrl =
                $"{GraphBase}/{pageId}"
                + "?fields=instagram_business_account"
                + $"&access_token={Uri.EscapeDataString(pageToken)}";

            using var igDoc = JsonDocument.Parse(await client.GetStringAsync(igUrl));
            if (!igDoc.RootElement.TryGetProperty("instagram_business_account", out var igAcct))
            {
                continue;
            }

            var igId = igAcct.GetProperty("id").GetString()!;
            var userJson = await client.GetStringAsync(
                $"{GraphBase}/{igId}?fields=username&access_token={Uri.EscapeDataString(pageToken)}");
            using var userDoc = JsonDocument.Parse(userJson);

            var username = userDoc.RootElement.TryGetProperty("username", out var un)
                ? un.GetString()!
                : igId;

            return (igId, username);
        }

        throw new InvalidOperationException(
            "No Instagram Business or Creator account linked to your Facebook pages. " +
            "Connect your Instagram account to a Facebook Page in Meta Business Suite.");
    }
}
