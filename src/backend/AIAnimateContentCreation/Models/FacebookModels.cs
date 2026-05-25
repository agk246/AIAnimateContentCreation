using System.Text.Json.Serialization;

namespace AIAnimateContentCreation.Models;

public class FacebookPageTokens
{
    public string   PageId          { get; set; } = string.Empty;
    public string   PageName        { get; set; } = string.Empty;
    public string   PageAccessToken { get; set; } = string.Empty;
    public DateTime ExpiresAt       { get; set; }
}

public class FacebookStatus
{
    [JsonPropertyName("connected")]
    public bool   Connected { get; set; }

    [JsonPropertyName("page_name")]
    public string PageName  { get; set; } = string.Empty;
}

public class FacebookUploadRequest
{
    [JsonPropertyName("session_id")]
    public string SessionId   { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title       { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("hashtags")]
    public List<string> Hashtags { get; set; } = [];
}

public class FacebookUploadResponse
{
    [JsonPropertyName("video_id")]
    public string VideoId   { get; set; } = string.Empty;

    [JsonPropertyName("permalink")]
    public string Permalink { get; set; } = string.Empty;
}
