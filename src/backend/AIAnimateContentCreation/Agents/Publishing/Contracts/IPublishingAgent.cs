using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Publishing.Contracts;

/// <summary>
/// Agent contract for social publishing flows.
/// </summary>
public interface IPublishingAgent
{
    PublishingAuthUrlResponse GetYouTubeAuthUrlDto();
    Task<YouTubeTokens> ConnectYouTubeAsync(PublishingConnectYouTubeRequest request);
    Task<YouTubeUploadResponse> PublishYouTubeAsync(PublishingYouTubeUploadRequest request);

    PublishingAuthUrlResponse GetInstagramAuthUrlDto();
    Task<InstagramTokens> ConnectInstagramAsync(PublishingConnectInstagramRequest request);
    Task<InstagramUploadResponse> PublishInstagramReelAsync(PublishingInstagramUploadRequest request);

    PublishingAuthUrlResponse GetFacebookAuthUrlDto();
    Task<FacebookPageTokens> ConnectFacebookAsync(PublishingConnectFacebookRequest request);
    Task<FacebookUploadResponse> PublishFacebookVideoAsync(PublishingFacebookUploadRequest request);

    Task<List<YouTubePlaylist>> GetYouTubePlaylistsAsync();
    void DisconnectYouTube();
    string GetYouTubeChannelNameOrDefault();

    void DisconnectInstagram();
    string GetInstagramUsernameOrDefault();

    void DisconnectFacebook();
    string GetFacebookPageNameOrDefault();
}
