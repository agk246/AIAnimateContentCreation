using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Publishing.Contracts;

/// <summary>
/// Response for OAuth authorization URL lookups.
/// </summary>
public sealed record PublishingAuthUrlResponse(string Url);

/// <summary>
/// Request for exchanging OAuth code with YouTube.
/// </summary>
public sealed record PublishingConnectYouTubeRequest(string Code);

/// <summary>
/// Request for publishing a video to YouTube.
/// </summary>
public sealed record PublishingYouTubeUploadRequest(
    string VideoPath,
    string Title,
    string Description,
    string[] Tags,
    string Privacy,
    bool MadeForKids,
    string? PlaylistId = null,
    string? ThumbnailPath = null);

/// <summary>
/// Request for exchanging OAuth code with Instagram.
/// </summary>
public sealed record PublishingConnectInstagramRequest(string Code);

/// <summary>
/// Request for publishing an Instagram Reel.
/// </summary>
public sealed record PublishingInstagramUploadRequest(
    string VideoPath,
    string Caption,
    List<string> Hashtags,
    bool ShareToFeed = true);

/// <summary>
/// Request for exchanging OAuth code with Facebook.
/// </summary>
public sealed record PublishingConnectFacebookRequest(string Code);

/// <summary>
/// Request for publishing a video to Facebook.
/// </summary>
public sealed record PublishingFacebookUploadRequest(
    string VideoPath,
    string Title,
    string Description,
    List<string> Hashtags);
