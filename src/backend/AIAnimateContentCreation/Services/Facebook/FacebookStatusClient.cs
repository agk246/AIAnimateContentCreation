using System.Text.Json;

namespace AIAnimateContentCreation.Services.Facebook;

/// <summary>
/// Queries Facebook video metadata to find the final permalink after publish.
/// </summary>
public class FacebookStatusClient(IHttpClientFactory httpClientFactory) : IFacebookStatusClient
{
    private const string GraphBase = "https://graph.facebook.com/v25.0";

    public async Task<string?> TryGetPermalinkAsync(string videoId, string pageAccessToken)
    {
        var client = httpClientFactory.CreateClient();
        var statusJson = await client.GetStringAsync(
            $"{GraphBase}/{videoId}?fields=status,permalink_url&access_token={Uri.EscapeDataString(pageAccessToken)}");
        using var statusDoc = JsonDocument.Parse(statusJson);

        return statusDoc.RootElement.TryGetProperty("permalink_url", out var pl)
            ? pl.GetString()
            : null;
    }
}
