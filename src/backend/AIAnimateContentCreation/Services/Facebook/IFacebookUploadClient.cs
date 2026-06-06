using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services.Facebook;

/// <summary>
/// Handles Facebook page video upload lifecycle.
/// </summary>
public interface IFacebookUploadClient
{
    Task<FacebookUploadResponse> UploadVideoAsync(
        string videoPath,
        string title,
        string description,
        List<string> hashtags,
        FacebookPageTokens tokens);
}
