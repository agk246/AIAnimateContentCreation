using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Instagram;

/// <summary>
/// Handles Instagram media upload lifecycle (container creation, binary upload, publish).
/// </summary>
public interface IInstagramUploadClient
{
    Task<InstagramUploadResponse> UploadReelAsync(
        string videoPath,
        string caption,
        List<string> hashtags,
        InstagramTokens tokens,
        bool shareToFeed = true);
}
