using System.Net.Http.Headers;
using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.YouTube;

/// <summary>
/// Reads YouTube channel state (currently playlists).
/// </summary>
public class YouTubeStatusClient(IHttpClientFactory httpClientFactory) : IYouTubeStatusClient
{
    /// <summary>
    /// Fetches all playlists available on the authenticated channel.
    /// </summary>
    public async Task<List<YouTubePlaylist>> GetPlaylistsAsync(string accessToken)
    {
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var playlists = new List<YouTubePlaylist>();
        string? pageToken = null;

        do
        {
            var url = "https://www.googleapis.com/youtube/v3/playlists" +
                      "?part=snippet,contentDetails,status&mine=true&maxResults=50" +
                      (pageToken != null ? $"&pageToken={pageToken}" : string.Empty);

            var json = await client.GetStringAsync(url);
            var doc = JsonDocument.Parse(json).RootElement;

            foreach (var item in doc.GetProperty("items").EnumerateArray())
            {
                var snippet = item.GetProperty("snippet");
                var details = item.GetProperty("contentDetails");
                var status = item.GetProperty("status");
                var thumbs = snippet.TryGetProperty("thumbnails", out var t) ? t : default;
                var thumbUrl = thumbs.ValueKind != JsonValueKind.Undefined
                    ? (thumbs.TryGetProperty("medium", out var m) ? m.GetProperty("url").GetString() :
                       thumbs.TryGetProperty("default", out var d) ? d.GetProperty("url").GetString() : null) ?? string.Empty
                    : string.Empty;

                playlists.Add(new YouTubePlaylist
                {
                    Id = item.GetProperty("id").GetString() ?? string.Empty,
                    Title = snippet.GetProperty("title").GetString() ?? string.Empty,
                    VideoCount = details.TryGetProperty("itemCount", out var itemCount) ? itemCount.GetInt32() : 0,
                    ThumbnailUrl = thumbUrl,
                    Privacy = status.TryGetProperty("privacyStatus", out var privacy) ? privacy.GetString() ?? string.Empty : string.Empty,
                });
            }

            pageToken = doc.TryGetProperty("nextPageToken", out var nextToken) ? nextToken.GetString() : null;
        }
        while (pageToken != null);

        return playlists;
    }
}
