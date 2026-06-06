namespace AIAnimateContentCreation.Services.Facebook;

/// <summary>
/// Handles Facebook upload status and permalink lookup.
/// </summary>
public interface IFacebookStatusClient
{
    Task<string?> TryGetPermalinkAsync(string videoId, string pageAccessToken);
}
