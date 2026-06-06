using System.Net.Http.Headers;
using System.Text.Json;
using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Instagram;

/// <summary>
/// Uploads Instagram reels using Meta's resumable upload and publish flow.
/// </summary>
public class InstagramUploadClient(
    IHttpClientFactory httpClientFactory,
    IMetaVideoTranscodeService metaVideoTranscodeService,
    IInstagramStatusClient instagramStatusClient,
    ILogger<InstagramUploadClient> logger) : IInstagramUploadClient
{
    private const string GraphBase = "https://graph.facebook.com/v25.0";

    public async Task<InstagramUploadResponse> UploadReelAsync(
        string videoPath,
        string caption,
        List<string> hashtags,
        InstagramTokens tokens,
        bool shareToFeed = true)
    {
        var token = tokens.AccessToken;
        var igId = tokens.IgUserId;

        var normalizedTags = NormalizeHashtags(hashtags);
        var missingTags = normalizedTags
            .Where(tag => !caption.Contains(tag, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var fullCaption = caption.Trim() + (missingTags.Any() ? "\n\n" + string.Join(" ", missingTags) : string.Empty);

        var igVideoPath = await TranscodeForInstagramAsync(videoPath);
        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromHours(2);

            var containerParams = new Dictionary<string, string>
            {
                ["media_type"] = "REELS",
                ["upload_type"] = "resumable",
                ["caption"] = fullCaption,
                ["share_to_feed"] = shareToFeed.ToString().ToLowerInvariant(),
                ["access_token"] = token,
            };

            var containerResp = await client.PostAsync(
                $"{GraphBase}/{igId}/media",
                new FormUrlEncodedContent(containerParams));
            var containerBody = await containerResp.Content.ReadAsStringAsync();
            if (!containerResp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Instagram container creation failed ({(int)containerResp.StatusCode}): {containerBody}");
            }

            var containerDoc = JsonDocument.Parse(containerBody).RootElement;
            var containerId = containerDoc.GetProperty("id").GetString()!;
            var uploadUri = containerDoc.GetProperty("uri").GetString()!;

            var duration = await metaVideoTranscodeService.ProbeDurationAsync(igVideoPath);
            if (duration < 3)
            {
                throw new InvalidOperationException(
                    $"Video is too short ({duration:F1}s). Instagram Reels requires at least 3 seconds.");
            }

            var videoBytes = await File.ReadAllBytesAsync(igVideoPath);

            var uploadReq = new HttpRequestMessage(HttpMethod.Post, uploadUri);
            uploadReq.Headers.TryAddWithoutValidation("Authorization", $"OAuth {token.Trim()}");
            uploadReq.Headers.TryAddWithoutValidation("offset", "0");
            uploadReq.Headers.TryAddWithoutValidation("file_size", videoBytes.Length.ToString());
            uploadReq.Content = new ByteArrayContent(videoBytes);
            uploadReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            uploadReq.Content.Headers.ContentLength = videoBytes.Length;

            var uploadResp = await client.SendAsync(uploadReq);
            var uploadBody = await uploadResp.Content.ReadAsStringAsync();
            if (uploadBody.Contains("ProcessingFailedError", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Instagram rejected the uploaded video (ProcessingFailedError).");
            }

            if (!uploadResp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Instagram video upload failed ({(int)uploadResp.StatusCode}): {uploadBody}");
            }

            var finished = false;
            for (var attempt = 0; attempt < 30; attempt++)
            {
                await Task.Delay(TimeSpan.FromSeconds(10));
                var statusCode = await instagramStatusClient.GetContainerStatusCodeAsync(containerId, token);

                if (statusCode == "FINISHED")
                {
                    finished = true;
                    break;
                }

                if (statusCode == "ERROR")
                {
                    throw new InvalidOperationException("Instagram container processing failed.");
                }
            }

            if (!finished)
            {
                throw new InvalidOperationException("Instagram container did not finish processing within the allowed window.");
            }

            var publishResp = await client.PostAsync(
                $"{GraphBase}/{igId}/media_publish?creation_id={Uri.EscapeDataString(containerId)}&access_token={Uri.EscapeDataString(token)}",
                null);
            var publishBody = await publishResp.Content.ReadAsStringAsync();
            if (!publishResp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Instagram publish failed ({(int)publishResp.StatusCode}): {publishBody}");
            }

            var mediaId = JsonDocument.Parse(publishBody).RootElement.GetProperty("id").GetString()!;
            var permalink = await instagramStatusClient.GetMediaPermalinkAsync(mediaId, token);

            return new InstagramUploadResponse { MediaId = mediaId, Permalink = permalink };
        }
        finally
        {
            if (igVideoPath != videoPath && File.Exists(igVideoPath))
            {
                File.Delete(igVideoPath);
            }
        }
    }

    private async Task<string> TranscodeForInstagramAsync(string inputPath)
    {
        var srcDur = await metaVideoTranscodeService.ProbeDurationAsync(inputPath);
        if (srcDur > 90)
        {
            logger.LogWarning("[Instagram] Video is {Secs:F1}s - trimming to 90s for Reels.", srcDur);
        }

        return await metaVideoTranscodeService.TranscodeForInstagramAsync(inputPath);
    }

    private static List<string> NormalizeHashtags(IEnumerable<string> hashtags) =>
        hashtags
            .Select(tag => tag.Trim().ToLowerInvariant())
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.StartsWith('#') ? tag : $"#{tag}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToList();
}
