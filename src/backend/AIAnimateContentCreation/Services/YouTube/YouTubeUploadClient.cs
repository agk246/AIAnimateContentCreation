using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.YouTube;

/// <summary>
/// Uploads video content and optional attachments to YouTube.
/// </summary>
public class YouTubeUploadClient(
    IHttpClientFactory httpClientFactory,
    ILogger<YouTubeUploadClient> logger) : IYouTubeUploadClient
{
    /// <summary>
    /// Uploads a video, optionally adds it to a playlist, and optionally sets a thumbnail.
    /// </summary>
    public async Task<YouTubeUploadResponse> UploadVideoAsync(
        string videoPath,
        string accessToken,
        string title,
        string description,
        string[] tags,
        string privacy,
        bool madeForKids,
        string? playlistId = null,
        string? thumbnailPath = null)
    {
        var metadata = JsonSerializer.Serialize(new
        {
            snippet = new
            {
                title = title.Length > 100 ? title[..100] : title,
                description = description.Length > 5000 ? description[..5000] : description,
                tags,
                categoryId = "27",
            },
            status = new
            {
                privacyStatus = privacy,
                selfDeclaredMadeForKids = madeForKids,
            }
        });

        var fileInfo = new FileInfo(videoPath);
        var fileLength = fileInfo.Length;

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromHours(2);

        var initReq = new HttpRequestMessage(
            HttpMethod.Post,
            "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status");
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        initReq.Headers.Add("X-Upload-Content-Type", "video/mp4");
        initReq.Headers.Add("X-Upload-Content-Length", fileLength.ToString());
        initReq.Content = new StringContent(metadata, Encoding.UTF8, "application/json");

        var initResp = await client.SendAsync(initReq);
        var initBody = await initResp.Content.ReadAsStringAsync();
        if (!initResp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"YouTube upload initiation failed ({(int)initResp.StatusCode}): {initBody}");
        }

        var uploadUrl = initResp.Headers.Location?.ToString()
            ?? throw new InvalidOperationException("No upload URL returned by YouTube.");

        logger.LogInformation("Uploading {Bytes:N0} bytes to YouTube.", fileLength);

        await using var fileStream = File.OpenRead(videoPath);
        var uploadContent = new StreamContent(fileStream);
        uploadContent.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
        uploadContent.Headers.ContentLength = fileLength;

        var uploadReq = new HttpRequestMessage(HttpMethod.Put, uploadUrl) { Content = uploadContent };
        var uploadResp = await client.SendAsync(uploadReq);
        var uploadBody = await uploadResp.Content.ReadAsStringAsync();

        if (!uploadResp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"YouTube upload failed ({(int)uploadResp.StatusCode}): {uploadBody}");
        }

        var videoId = JsonDocument.Parse(uploadBody).RootElement.GetProperty("id").GetString()
            ?? throw new InvalidOperationException("No video ID in YouTube response.");
        logger.LogInformation("Video uploaded: https://youtube.com/watch?v={Id}", videoId);

        if (!string.IsNullOrWhiteSpace(playlistId))
        {
            await AddVideoToPlaylistAsync(videoId, playlistId, accessToken);
        }

        if (!string.IsNullOrWhiteSpace(thumbnailPath) && File.Exists(thumbnailPath))
        {
            try
            {
                await UploadThumbnailAsync(videoId, thumbnailPath, accessToken);
                logger.LogInformation("Custom thumbnail set for video {Id}", videoId);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Thumbnail upload failed (non-fatal): {Msg}", ex.Message);
            }
        }

        return new YouTubeUploadResponse
        {
            VideoId = videoId,
            VideoUrl = $"https://youtube.com/watch?v={videoId}",
            PlaylistId = playlistId,
        };
    }

    private async Task AddVideoToPlaylistAsync(string videoId, string playlistId, string accessToken)
    {
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var body = JsonSerializer.Serialize(new
        {
            snippet = new
            {
                playlistId,
                resourceId = new { kind = "youtube#video", videoId },
            }
        });

        var resp = await client.PostAsync(
            "https://www.googleapis.com/youtube/v3/playlistItems?part=snippet",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync();
            logger.LogWarning("Failed to add video {VideoId} to playlist {PlaylistId}: {Error}", videoId, playlistId, err);
        }
        else
        {
            logger.LogInformation("Video {VideoId} added to playlist {PlaylistId}", videoId, playlistId);
        }
    }

    private async Task UploadThumbnailAsync(string videoId, string imagePath, string accessToken)
    {
        var imageBytes = await File.ReadAllBytesAsync(imagePath);
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var req = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://www.googleapis.com/upload/youtube/v3/thumbnails/set?videoId={Uri.EscapeDataString(videoId)}");
        req.Content = new ByteArrayContent(imageBytes);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");

        var resp = await client.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"YouTube thumbnails.set failed ({(int)resp.StatusCode}): {err}");
        }
    }
}
