using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.YouTube;

/// <summary>
/// Reads channel state from YouTube such as playlists.
/// </summary>
public interface IYouTubeStatusClient
{
    Task<List<YouTubePlaylist>> GetPlaylistsAsync(string accessToken);
}
