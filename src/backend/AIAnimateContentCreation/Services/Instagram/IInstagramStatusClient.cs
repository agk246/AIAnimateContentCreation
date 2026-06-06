namespace AIAnimateContentCreation.Services.Instagram;

/// <summary>
/// Handles Instagram status lookups (container/media status, permalink retrieval).
/// </summary>
public interface IInstagramStatusClient
{
    Task<string> GetContainerStatusCodeAsync(string containerId, string accessToken);
    Task<string> GetMediaPermalinkAsync(string mediaId, string accessToken);
}
