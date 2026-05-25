using System.Text.Json.Serialization;

namespace AIAnimateContentCreation.Models;

public class InstagramTokens
{
    public string   AccessToken { get; set; } = string.Empty;
    public string   IgUserId    { get; set; } = string.Empty;
    public string   Username    { get; set; } = string.Empty;
    public DateTime ExpiresAt   { get; set; }
}

public class InstagramStatus
{
    [JsonPropertyName("connected")]
    public bool   Connected { get; set; }

    [JsonPropertyName("username")]
    public string Username  { get; set; } = string.Empty;
}

public class InstagramUploadRequest
{
    [JsonPropertyName("session_id")]
    public string SessionId   { get; set; } = string.Empty;

    [JsonPropertyName("caption")]
    public string Caption     { get; set; } = string.Empty;

    [JsonPropertyName("hashtags")]
    public List<string> Hashtags { get; set; } = [];

    [JsonPropertyName("share_to_feed")]
    public bool ShareToFeed  { get; set; } = true;
}

public class InstagramUploadResponse
{
    [JsonPropertyName("media_id")]
    public string MediaId   { get; set; } = string.Empty;

    [JsonPropertyName("permalink")]
    public string Permalink { get; set; } = string.Empty;
}
