using System.Text.Json.Serialization;

namespace AIAnimateContentCreation.Models;

public class YouTubeTokens
{
    public string   AccessToken  { get; set; } = string.Empty;
    public string   RefreshToken { get; set; } = string.Empty;
    public DateTime ExpiresAt    { get; set; }
    public string   ChannelName  { get; set; } = string.Empty;
    public string   ChannelId    { get; set; } = string.Empty;
}

public class YouTubeUploadRequest
{
    [JsonPropertyName("session_id")]
    public string   SessionId   { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string   Title       { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string   Description { get; set; } = string.Empty;

    [JsonPropertyName("tags")]
    public string[] Tags        { get; set; } = [];

    [JsonPropertyName("privacy")]
    public string   Privacy     { get; set; } = "private";

    [JsonPropertyName("made_for_kids")]
    public bool     MadeForKids { get; set; } = false;

    [JsonPropertyName("playlist_id")]
    public string?  PlaylistId  { get; set; }

    [JsonPropertyName("thumbnail_scene_idx")]
    public int?     ThumbnailSceneIdx { get; set; }
}

public class YouTubeUploadResponse
{
    [JsonPropertyName("video_id")]
    public string VideoId     { get; set; } = string.Empty;

    [JsonPropertyName("video_url")]
    public string VideoUrl    { get; set; } = string.Empty;

    [JsonPropertyName("playlist_id")]
    public string? PlaylistId { get; set; }
}

public class YouTubePlaylist
{
    [JsonPropertyName("id")]
    public string Id           { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title        { get; set; } = string.Empty;

    [JsonPropertyName("video_count")]
    public int    VideoCount   { get; set; }

    [JsonPropertyName("thumbnail_url")]
    public string ThumbnailUrl { get; set; } = string.Empty;

    [JsonPropertyName("privacy")]
    public string Privacy      { get; set; } = string.Empty;
}
