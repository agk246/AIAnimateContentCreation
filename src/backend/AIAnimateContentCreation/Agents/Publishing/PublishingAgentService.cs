using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Publishing;

/// <summary>
/// Publishing agent that orchestrates platform-specific publishing services.
/// </summary>
public sealed class PublishingAgentService(
    IYouTubeService youTubeService,
    IInstagramService instagramService,
    IFacebookService facebookService) : IPublishingAgent
{
    public PublishingAuthUrlResponse GetYouTubeAuthUrlDto() => new(youTubeService.GetAuthUrl());
    public Task<YouTubeTokens> ConnectYouTubeAsync(PublishingConnectYouTubeRequest request) => youTubeService.ExchangeCodeAsync(request.Code);
    public Task<YouTubeUploadResponse> PublishYouTubeAsync(PublishingYouTubeUploadRequest request)
        => youTubeService.UploadVideoAsync(
            request.VideoPath,
            request.Title,
            request.Description,
            request.Tags,
            request.Privacy,
            request.MadeForKids,
            request.PlaylistId,
            request.ThumbnailPath);

    public Task<List<YouTubePlaylist>> GetYouTubePlaylistsAsync() => youTubeService.GetPlaylistsAsync();
    public void DisconnectYouTube() => youTubeService.Disconnect();
    public string GetYouTubeChannelNameOrDefault() => youTubeService.LoadTokens()?.ChannelName ?? string.Empty;

    public PublishingAuthUrlResponse GetInstagramAuthUrlDto() => new(instagramService.GetAuthUrl());
    public Task<InstagramTokens> ConnectInstagramAsync(PublishingConnectInstagramRequest request) => instagramService.ExchangeCodeAsync(request.Code);
    public Task<InstagramUploadResponse> PublishInstagramReelAsync(PublishingInstagramUploadRequest request)
        => instagramService.UploadReelAsync(request.VideoPath, request.Caption, request.Hashtags, request.ShareToFeed);

    public void DisconnectInstagram() => instagramService.Disconnect();
    public string GetInstagramUsernameOrDefault() => instagramService.LoadTokens()?.Username ?? string.Empty;

    public PublishingAuthUrlResponse GetFacebookAuthUrlDto() => new(facebookService.GetAuthUrl());
    public Task<FacebookPageTokens> ConnectFacebookAsync(PublishingConnectFacebookRequest request) => facebookService.ExchangeCodeAsync(request.Code);
    public Task<FacebookUploadResponse> PublishFacebookVideoAsync(PublishingFacebookUploadRequest request)
        => facebookService.UploadVideoAsync(request.VideoPath, request.Title, request.Description, request.Hashtags);

    public void DisconnectFacebook() => facebookService.Disconnect();
    public string GetFacebookPageNameOrDefault() => facebookService.LoadTokens()?.PageName ?? string.Empty;
}
