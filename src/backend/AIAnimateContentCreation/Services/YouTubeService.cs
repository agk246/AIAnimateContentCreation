using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

public class YouTubeService(
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IWebHostEnvironment env,
    ILogger<YouTubeService> logger)
{
    private string TokensPath  => Path.Combine(env.ContentRootPath, "youtube-tokens.json");
    private string ClientId    => config["YouTube:ClientId"]     ?? throw new InvalidOperationException("YouTube:ClientId not configured in appsettings.json.");
    private string ClientSecret=> config["YouTube:ClientSecret"] ?? throw new InvalidOperationException("YouTube:ClientSecret not configured in appsettings.json.");
    private string RedirectUri => config["YouTube:RedirectUri"]  ?? "http://localhost:5001/api/youtube/callback";

    private const string Scope =
        "https://www.googleapis.com/auth/youtube.upload " +
        "https://www.googleapis.com/auth/youtube.readonly " +
        "https://www.googleapis.com/auth/youtube";

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    // ── OAuth2 ────────────────────────────────────────────────────────────────

    public string GetAuthUrl()
        => "https://accounts.google.com/o/oauth2/v2/auth" +
           $"?client_id={Uri.EscapeDataString(ClientId)}" +
           $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
           $"&response_type=code" +
           $"&scope={Uri.EscapeDataString(Scope)}" +
           $"&access_type=offline" +
           $"&prompt=consent";

    public async Task<YouTubeTokens> ExchangeCodeAsync(string code)
    {
        var client = httpClientFactory.CreateClient();
        var resp = await client.PostAsync("https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"]          = code,
                ["client_id"]     = ClientId,
                ["client_secret"] = ClientSecret,
                ["redirect_uri"]  = RedirectUri,
                ["grant_type"]    = "authorization_code",
            }));

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Token exchange failed ({(int)resp.StatusCode}): {body}");

        var doc = JsonDocument.Parse(body).RootElement;
        var accessToken  = doc.GetProperty("access_token").GetString()!;
        var refreshToken = doc.TryGetProperty("refresh_token", out var rt) ? rt.GetString()! : "";
        var expiresIn    = doc.GetProperty("expires_in").GetInt32();

        var (channelName, channelId) = await GetChannelInfoAsync(accessToken);

        var tokens = new YouTubeTokens
        {
            AccessToken  = accessToken,
            RefreshToken = refreshToken,
            ExpiresAt    = DateTime.UtcNow.AddSeconds(expiresIn - 60),
            ChannelName  = channelName,
            ChannelId    = channelId,
        };
        SaveTokens(tokens);
        return tokens;
    }

    private async Task<string> RefreshAccessTokenAsync(YouTubeTokens tokens)
    {
        var client = httpClientFactory.CreateClient();
        var resp = await client.PostAsync("https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["refresh_token"] = tokens.RefreshToken,
                ["client_id"]     = ClientId,
                ["client_secret"] = ClientSecret,
                ["grant_type"]    = "refresh_token",
            }));

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Token refresh failed: {body}");

        var doc = JsonDocument.Parse(body).RootElement;
        tokens.AccessToken = doc.GetProperty("access_token").GetString()!;
        tokens.ExpiresAt   = DateTime.UtcNow.AddSeconds(doc.GetProperty("expires_in").GetInt32() - 60);
        SaveTokens(tokens);
        return tokens.AccessToken;
    }

    private async Task<string> GetValidTokenAsync()
    {
        var tokens = LoadTokens() ?? throw new InvalidOperationException("YouTube account not connected.");
        return DateTime.UtcNow < tokens.ExpiresAt
            ? tokens.AccessToken
            : await RefreshAccessTokenAsync(tokens);
    }

    private async Task<(string name, string id)> GetChannelInfoAsync(string accessToken)
    {
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var json = await client.GetStringAsync(
            "https://www.googleapis.com/youtube/v3/channels?part=snippet&mine=true");
        var items = JsonDocument.Parse(json).RootElement.GetProperty("items");
        if (items.GetArrayLength() == 0) return ("My Channel", "");
        var ch = items[0];
        return (
            ch.GetProperty("snippet").GetProperty("title").GetString() ?? "My Channel",
            ch.GetProperty("id").GetString() ?? ""
        );
    }

    // ── Playlists ─────────────────────────────────────────────────────────────

    public async Task<List<YouTubePlaylist>> GetPlaylistsAsync()
    {
        var accessToken = await GetValidTokenAsync();
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var playlists = new List<YouTubePlaylist>();
        string? pageToken = null;

        do
        {
            var url = "https://www.googleapis.com/youtube/v3/playlists" +
                      "?part=snippet,contentDetails,status&mine=true&maxResults=50" +
                      (pageToken != null ? $"&pageToken={pageToken}" : "");

            var json = await client.GetStringAsync(url);
            var doc  = JsonDocument.Parse(json).RootElement;

            foreach (var item in doc.GetProperty("items").EnumerateArray())
            {
                var snippet  = item.GetProperty("snippet");
                var details  = item.GetProperty("contentDetails");
                var status   = item.GetProperty("status");
                var thumbs   = snippet.TryGetProperty("thumbnails", out var t) ? t : default;
                var thumbUrl = thumbs.ValueKind != JsonValueKind.Undefined
                    ? (thumbs.TryGetProperty("medium",  out var m) ? m.GetProperty("url").GetString() :
                       thumbs.TryGetProperty("default", out var d) ? d.GetProperty("url").GetString() : null) ?? ""
                    : "";

                playlists.Add(new YouTubePlaylist
                {
                    Id           = item.GetProperty("id").GetString() ?? "",
                    Title        = snippet.GetProperty("title").GetString() ?? "",
                    VideoCount   = details.TryGetProperty("itemCount", out var ic) ? ic.GetInt32() : 0,
                    ThumbnailUrl = thumbUrl,
                    Privacy      = status.TryGetProperty("privacyStatus", out var ps) ? ps.GetString() ?? "" : "",
                });
            }

            pageToken = doc.TryGetProperty("nextPageToken", out var npt) ? npt.GetString() : null;
        }
        while (pageToken != null);

        return playlists;
    }

    private async Task AddVideoToPlaylistAsync(string videoId, string playlistId, string accessToken)
    {
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var body = JsonSerializer.Serialize(new
        {
            snippet = new
            {
                playlistId,
                resourceId = new { kind = "youtube#video", videoId },
            }
        });

        var resp = await client.PostAsync(
            "https://www.googleapis.com/youtube/v3/playlistItems?part=snippet",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync();
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning("Failed to add video {V} to playlist {P}: {E}", videoId, playlistId, err);
        }
        else
        {
            logger.LogInformation("Video {V} added to playlist {P}", videoId, playlistId);
        }
    }

    // ── Upload ────────────────────────────────────────────────────────────────

    public async Task<YouTubeUploadResponse> UploadVideoAsync(
        string videoPath, string title, string description,
        string[] tags, string privacy, bool madeForKids,
        string? playlistId = null, string? thumbnailPath = null)
    {
        var accessToken = await GetValidTokenAsync();

        var metadata = JsonSerializer.Serialize(new
        {
            snippet = new
            {
                title       = title.Length > 100 ? title[..100] : title,
                description = description.Length > 5000 ? description[..5000] : description,
                tags,
                categoryId  = "27",  // Education
            },
            status = new
            {
                privacyStatus = privacy,
                selfDeclaredMadeForKids = madeForKids,
            }
        });

        var fileInfo   = new FileInfo(videoPath);
        var fileLength = fileInfo.Length;

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromHours(2);

        // ── Step 1: initiate resumable upload session ─────────────────────────
        var initReq = new HttpRequestMessage(HttpMethod.Post,
            "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status");
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        initReq.Headers.Add("X-Upload-Content-Type",   "video/mp4");
        initReq.Headers.Add("X-Upload-Content-Length", fileLength.ToString());
        initReq.Content = new StringContent(metadata, Encoding.UTF8, "application/json");

        var initResp = await client.SendAsync(initReq);
        var initBody = await initResp.Content.ReadAsStringAsync();
        if (!initResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"YouTube upload initiation failed ({(int)initResp.StatusCode}): {initBody}");

        var uploadUrl = initResp.Headers.Location?.ToString()
            ?? throw new InvalidOperationException("No upload URL returned by YouTube.");

        // ── Step 2: upload the file ───────────────────────────────────────────
        logger.LogInformation("Uploading {Bytes:N0} bytes to YouTube…", fileLength);

        await using var fileStream = File.OpenRead(videoPath);
        var uploadContent = new StreamContent(fileStream);
        uploadContent.Headers.ContentType   = new MediaTypeHeaderValue("video/mp4");
        uploadContent.Headers.ContentLength = fileLength;

        var uploadReq  = new HttpRequestMessage(HttpMethod.Put, uploadUrl) { Content = uploadContent };
        var uploadResp = await client.SendAsync(uploadReq);
        var uploadBody = await uploadResp.Content.ReadAsStringAsync();

        if (!uploadResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"YouTube upload failed ({(int)uploadResp.StatusCode}): {uploadBody}");

        var videoId = JsonDocument.Parse(uploadBody).RootElement.GetProperty("id").GetString()
            ?? throw new InvalidOperationException("No video ID in YouTube response.");

        logger.LogInformation("Video uploaded: https://youtube.com/watch?v={Id}", videoId);

        // ── Step 3: add to playlist (optional) ───────────────────────────────
        if (!string.IsNullOrWhiteSpace(playlistId))
            await AddVideoToPlaylistAsync(videoId, playlistId, accessToken);

        // ── Step 4: set custom thumbnail (optional, non-fatal) ────────────────
        if (!string.IsNullOrEmpty(thumbnailPath) && File.Exists(thumbnailPath))
        {
            try
            {
                await UploadThumbnailAsync(videoId, thumbnailPath, accessToken);
                logger.LogInformation("Custom thumbnail set for video {Id}", videoId);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Thumbnail upload failed (non-fatal): {Msg}", ex.Message);
            }
        }

        return new YouTubeUploadResponse
        {
            VideoId    = videoId,
            VideoUrl   = $"https://youtube.com/watch?v={videoId}",
            PlaylistId = playlistId,
        };
    }

    private async Task UploadThumbnailAsync(string videoId, string imagePath, string accessToken)
    {
        var imageBytes = await File.ReadAllBytesAsync(imagePath);
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var req = new HttpRequestMessage(HttpMethod.Post,
            $"https://www.googleapis.com/upload/youtube/v3/thumbnails/set?videoId={Uri.EscapeDataString(videoId)}");
        req.Content = new ByteArrayContent(imageBytes);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");

        var resp = await client.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"YouTube thumbnails.set failed ({(int)resp.StatusCode}): {err}");
        }
    }

    // ── Token persistence ─────────────────────────────────────────────────────

    public YouTubeTokens? LoadTokens()
    {
        if (!File.Exists(TokensPath)) return null;
        try { return JsonSerializer.Deserialize<YouTubeTokens>(File.ReadAllText(TokensPath), JsonOpts); }
        catch { return null; }
    }

    public void Disconnect()
    {
        if (File.Exists(TokensPath)) File.Delete(TokensPath);
    }

    private void SaveTokens(YouTubeTokens tokens)
        => File.WriteAllText(TokensPath,
            JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true }));
}
