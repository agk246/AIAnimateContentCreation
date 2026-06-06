using System.Text.Json;

namespace AIAnimateContentCreation.Services.Instagram;

/// <summary>
/// Reads Instagram processing status and media permalink from Graph API.
/// </summary>
public class InstagramStatusClient(IHttpClientFactory httpClientFactory) : IInstagramStatusClient
{
    private const string GraphBase = "https://graph.facebook.com/v25.0";

    public async Task<string> GetContainerStatusCodeAsync(string containerId, string accessToken)
    {
        var client = httpClientFactory.CreateClient();
        var raw = await client.GetStringAsync(
            $"{GraphBase}/{containerId}?fields=status_code,status&access_token={Uri.EscapeDataString(accessToken)}");

        using var statusDoc = JsonDocument.Parse(raw);
        return statusDoc.RootElement.TryGetProperty("status_code", out var sc)
            ? sc.GetString() ?? string.Empty
            : string.Empty;
    }

    public async Task<string> GetMediaPermalinkAsync(string mediaId, string accessToken)
    {
        var client = httpClientFactory.CreateClient();
        var raw = await client.GetStringAsync(
            $"{GraphBase}/{mediaId}?fields=permalink&access_token={Uri.EscapeDataString(accessToken)}");

        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.TryGetProperty("permalink", out var pl)
            ? pl.GetString() ?? $"https://www.instagram.com/p/{mediaId}/"
            : $"https://www.instagram.com/p/{mediaId}/";
    }
}
