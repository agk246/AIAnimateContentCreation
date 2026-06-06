using System.Text.Json;
using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Facebook;

/// <summary>
/// Uploads videos to Facebook pages using the start/transfer/finish resumable API.
/// </summary>
public class FacebookUploadClient(
    IHttpClientFactory httpClientFactory,
    IMetaVideoTranscodeService metaVideoTranscodeService,
    IFacebookStatusClient facebookStatusClient,
    ILogger<FacebookUploadClient> logger) : IFacebookUploadClient
{
    private const string GraphVideoBase = "https://graph-video.facebook.com/v25.0";

    public async Task<FacebookUploadResponse> UploadVideoAsync(
        string videoPath,
        string title,
        string description,
        List<string> hashtags,
        FacebookPageTokens tokens)
    {
        var hashtagLine = hashtags.Any()
            ? "\n\n" + string.Join(" ", hashtags.Select(t => t.StartsWith('#') ? t : $"#{t}").Take(30))
            : string.Empty;
        var fullDescription = description.Trim() + hashtagLine;

        var fbVideoPath = await metaVideoTranscodeService.TranscodeForFacebookAsync(videoPath);
        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromHours(2);

            var fileSize = new FileInfo(fbVideoPath).Length;
            logger.LogInformation("[Facebook] Starting resumable upload to page {Page} ({Bytes:N0} bytes)",
                tokens.PageName, fileSize);

            var startResp = await client.PostAsync(
                $"{GraphVideoBase}/{tokens.PageId}/videos",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["upload_phase"] = "start",
                    ["file_size"] = fileSize.ToString(),
                    ["title"] = title,
                    ["description"] = fullDescription,
                    ["access_token"] = tokens.PageAccessToken,
                }));

            var startBody = await startResp.Content.ReadAsStringAsync();
            if (!startResp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Facebook upload start failed: {startBody}");
            }

            using var startDoc = JsonDocument.Parse(startBody);
            var sessionId = startDoc.RootElement.GetProperty("upload_session_id").GetString()!;
            var videoId = startDoc.RootElement.GetProperty("video_id").GetString()!;
            var startOffset = long.Parse(startDoc.RootElement.GetProperty("start_offset").GetString()!);
            var endOffset = long.Parse(startDoc.RootElement.GetProperty("end_offset").GetString()!);

            using var file = new FileStream(fbVideoPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            while (startOffset < fileSize)
            {
                var chunkSize = (int)(endOffset - startOffset);
                var chunk = new byte[chunkSize];
                file.Seek(startOffset, SeekOrigin.Begin);
                await file.ReadExactlyAsync(chunk);

                var multipart = new MultipartFormDataContent
                {
                    { new StringContent(tokens.PageAccessToken), "access_token" },
                    { new StringContent("transfer"), "upload_phase" },
                    { new StringContent(sessionId), "upload_session_id" },
                    { new StringContent(startOffset.ToString()), "start_offset" }
                };

                var chunkContent = new ByteArrayContent(chunk);
                chunkContent.Headers.ContentType = new("application/octet-stream");
                multipart.Add(chunkContent, "video_file_chunk", "chunk.mp4");

                var transferResp = await client.PostAsync($"{GraphVideoBase}/{tokens.PageId}/videos", multipart);
                var transferBody = await transferResp.Content.ReadAsStringAsync();
                if (!transferResp.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"Facebook chunk transfer failed: {transferBody}");
                }

                using var transferDoc = JsonDocument.Parse(transferBody);
                startOffset = long.Parse(transferDoc.RootElement.GetProperty("start_offset").GetString()!);
                endOffset = long.Parse(transferDoc.RootElement.GetProperty("end_offset").GetString()!);
            }

            var finishResp = await client.PostAsync(
                $"{GraphVideoBase}/{tokens.PageId}/videos",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["upload_phase"] = "finish",
                    ["upload_session_id"] = sessionId,
                    ["title"] = title,
                    ["description"] = fullDescription,
                    ["access_token"] = tokens.PageAccessToken,
                }));

            var finishBody = await finishResp.Content.ReadAsStringAsync();
            if (!finishResp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Facebook upload finish failed: {finishBody}");
            }

            var permalink = $"https://www.facebook.com/{tokens.PageId}/videos/{videoId}/";
            for (var i = 0; i < 24; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                var maybePermalink = await facebookStatusClient.TryGetPermalinkAsync(videoId, tokens.PageAccessToken);
                if (!string.IsNullOrWhiteSpace(maybePermalink))
                {
                    permalink = maybePermalink;
                    break;
                }
            }

            return new FacebookUploadResponse { VideoId = videoId, Permalink = permalink };
        }
        finally
        {
            if (fbVideoPath != videoPath && File.Exists(fbVideoPath))
            {
                File.Delete(fbVideoPath);
            }
        }
    }
}
