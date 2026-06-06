using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Application-facing YouTube publishing service abstraction.
/// </summary>
public interface IYouTubeService
{
    string GetAuthUrl();
    Task<YouTubeTokens> ExchangeCodeAsync(string code);
    Task<List<YouTubePlaylist>> GetPlaylistsAsync();
    Task<YouTubeUploadResponse> UploadVideoAsync(
        string videoPath,
        string title,
        string description,
        string[] tags,
        string privacy,
        bool madeForKids,
        string? playlistId = null,
        string? thumbnailPath = null);
    YouTubeTokens? LoadTokens();
    void Disconnect();
}
