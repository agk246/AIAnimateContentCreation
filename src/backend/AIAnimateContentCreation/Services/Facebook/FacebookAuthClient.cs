using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Facebook;

/// <summary>
/// Implements Facebook OAuth token exchange and page-access-token selection.
/// </summary>
public class FacebookAuthClient(
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    ILogger<FacebookAuthClient> logger) : IFacebookAuthClient
{
    private const string GraphBase = "https://graph.facebook.com/v25.0";

    private string AppId =>
        config["Instagram:AppId"]
        ?? throw new InvalidOperationException("Instagram:AppId not configured.");

    private string AppSecret =>
        config["Instagram:AppSecret"]
        ?? throw new InvalidOperationException("Instagram:AppSecret not configured.");

    private string RedirectUri =>
        config["Facebook:RedirectUri"]
        ?? throw new InvalidOperationException("Facebook:RedirectUri not configured.");

    public string GetAuthUrl()
    {
        const string scopes =
            "pages_show_list,pages_read_engagement,pages_manage_posts,business_management,instagram_basic,instagram_content_publish";

        logger.LogInformation("[Facebook] GetAuthUrl - AppId: {AppId}, RedirectUri: {Uri}", AppId, RedirectUri);

        return "https://www.facebook.com/v25.0/dialog/oauth"
            + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
            + $"&scope={Uri.EscapeDataString(scopes)}"
            + "&response_type=code"
            + "&auth_type=rerequest";
    }

    public async Task<FacebookPageTokens> ExchangeCodeAsync(string code)
    {
        var client = httpClientFactory.CreateClient();

        var shortUrl = $"{GraphBase}/oauth/access_token"
            + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
            + $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}"
            + $"&code={Uri.EscapeDataString(code.Trim())}";

        using var shortDoc = JsonDocument.Parse(await client.GetStringAsync(shortUrl));
        var shortToken = shortDoc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Short access token missing.");

        var longUrl = $"{GraphBase}/oauth/access_token"
            + "?grant_type=fb_exchange_token"
            + $"&client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}"
            + $"&fb_exchange_token={Uri.EscapeDataString(shortToken)}";

        using var longDoc = JsonDocument.Parse(await client.GetStringAsync(longUrl));
        var longToken = longDoc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Long access token missing.");
        var expiresIn = longDoc.RootElement.TryGetProperty("expires_in", out var ei)
            ? ei.GetInt64()
            : 5_184_000L;

        var pagesUrl = $"{GraphBase}/me/accounts?fields=id,name,access_token&access_token={Uri.EscapeDataString(longToken)}";
        using var pagesDoc = JsonDocument.Parse(await client.GetStringAsync(pagesUrl));
        var pages = pagesDoc.RootElement.GetProperty("data").EnumerateArray().ToList();

        if (pages.Count == 0)
        {
            throw new InvalidOperationException("No Facebook Pages found. Create a page or ensure you manage one.");
        }

        var firstPage = pages[0];
        var pageId = firstPage.GetProperty("id").GetString()!;
        var pageName = firstPage.TryGetProperty("name", out var pn) ? pn.GetString()! : pageId;

        if (!firstPage.TryGetProperty("access_token", out var pageTokenElement))
        {
            throw new InvalidOperationException("Page access token missing. Grant pages_manage_posts permission and retry.");
        }

        return new FacebookPageTokens
        {
            PageId = pageId,
            PageName = pageName,
            PageAccessToken = pageTokenElement.GetString()!,
            ExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn - 3600),
        };
    }
}
