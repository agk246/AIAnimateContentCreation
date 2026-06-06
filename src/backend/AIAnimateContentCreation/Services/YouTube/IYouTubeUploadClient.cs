using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.YouTube;

/// <summary>
/// Handles YouTube upload operations (resumable upload, playlist attach, thumbnail upload).
/// </summary>
public interface IYouTubeUploadClient
{
    Task<YouTubeUploadResponse> UploadVideoAsync(
        string videoPath,
        string accessToken,
        string title,
        string description,
        string[] tags,
        string privacy,
        bool madeForKids,
        string? playlistId = null,
        string? thumbnailPath = null);
}
