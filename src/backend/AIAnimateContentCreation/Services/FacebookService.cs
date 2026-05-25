using System.Diagnostics;
using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Facebook Page video publishing via the Meta Graph API.
///
/// Prerequisites (same Meta App used for Instagram):
///   1. Add redirect URI http://localhost:5001/api/facebook/callback in Meta Developer Console
///   2. Request permissions: pages_show_list, pages_manage_posts, pages_read_engagement
///   3. The Facebook account must manage at least one Facebook Page
/// </summary>
public class FacebookService(
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IWebHostEnvironment env,
    ILogger<FacebookService> logger)
{
    private const string GraphBase      = "https://graph.facebook.com/v25.0";
    private const string GraphVideoBase = "https://graph-video.facebook.com/v25.0";

    private string TokensPath => Path.Combine(env.ContentRootPath, "facebook-tokens.json");

    // Reuses the same Meta app as Instagram
    private string AppId =>
        config["Instagram:AppId"]
        ?? throw new InvalidOperationException("Instagram:AppId not configured.");

    private string AppSecret =>
        config["Instagram:AppSecret"]
        ?? throw new InvalidOperationException("Instagram:AppSecret not configured.");

    private string RedirectUri =>
        config["Facebook:RedirectUri"]
        ?? throw new InvalidOperationException("Facebook:RedirectUri not configured.");

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

  // ── OAuth ─────────────────────────────────────────────────────────────────

  //public string GetAuthUrl()
  //{
  //    var scopes = "pages_show_list,pages_read_engagement,pages_manage_posts,business_management";
  //    logger.LogInformation("[Facebook] GetAuthUrl — AppId: {AppId}, RedirectUri: {Uri}", AppId, RedirectUri);
  //    return "https://www.facebook.com/v25.0/dialog/oauth"
  //        + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
  //        + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
  //        + $"&scope={Uri.EscapeDataString(scopes)}"
  //        + "&response_type=code"
  //        + "&auth_type=rerequest";
  //}


  public string GetAuthUrl()
  {
    var scopes =
        "pages_show_list,pages_read_engagement,pages_manage_posts,business_management,instagram_basic,instagram_content_publish";

    logger.LogInformation("[Facebook] GetAuthUrl — AppId: {AppId}, RedirectUri: {Uri}", AppId, RedirectUri);

    return "https://www.facebook.com/v25.0/dialog/oauth"
        + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
        + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
        + $"&scope={Uri.EscapeDataString(scopes)}"
        + "&response_type=code"
        + "&auth_type=rerequest";
  }

  public async Task<FacebookPageTokens> ExchangeCodeAsync(string code)
    {
        var client = httpClientFactory.CreateClient();

        // Short-lived token
        var shortUrl = $"{GraphBase}/oauth/access_token"
            + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
            + $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}"
            + $"&code={Uri.EscapeDataString(code.Trim())}";

        var shortResp = await client.GetStringAsync(shortUrl);
        using var shortDoc = JsonDocument.Parse(shortResp);
        var shortToken = shortDoc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Short access token missing.");

        // Long-lived token
        var longUrl = $"{GraphBase}/oauth/access_token"
            + $"?grant_type=fb_exchange_token"
            + $"&client_id={Uri.EscapeDataString(AppId.Trim())}"
            + $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}"
            + $"&fb_exchange_token={Uri.EscapeDataString(shortToken)}";

        var longResp = await client.GetStringAsync(longUrl);
        using var longDoc = JsonDocument.Parse(longResp);
        var longToken = longDoc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Long access token missing.");
        var expiresIn = longDoc.RootElement.TryGetProperty("expires_in", out var ei)
            ? ei.GetInt64() : 5_184_000L;

        // Get page list with page access tokens
        var pagesUrl = $"{GraphBase}/me/accounts"
            + $"?fields=id,name,access_token"
            + $"&access_token={Uri.EscapeDataString(longToken)}";
        var pagesJson = await client.GetStringAsync(pagesUrl);
        logger.LogInformation("[Facebook] Pages: {Json}", pagesJson);

        using var pagesDoc = JsonDocument.Parse(pagesJson);
        var pages = pagesDoc.RootElement.GetProperty("data").EnumerateArray().ToList();

        if (pages.Count == 0)
            throw new InvalidOperationException(
                "No Facebook Pages found. Create a Facebook Page or ensure you manage one.");

        var firstPage = pages[0];
        var pageId    = firstPage.GetProperty("id").GetString()!;
        var pageName  = firstPage.TryGetProperty("name", out var pn) ? pn.GetString()! : pageId;

        if (!firstPage.TryGetProperty("access_token", out var ptEl))
            throw new InvalidOperationException(
                "Page access token missing. Grant 'pages_manage_posts' permission and try again.");

        var tokens = new FacebookPageTokens
        {
            PageId          = pageId,
            PageName        = pageName,
            PageAccessToken = ptEl.GetString()!,
            ExpiresAt       = DateTime.UtcNow.AddSeconds(expiresIn - 3600),
        };

        SaveTokens(tokens);
        logger.LogInformation("[Facebook] Connected page: {Name} ({Id})", pageName, pageId);
        return tokens;
    }

    // ── Upload video to Facebook Page ─────────────────────────────────────────

    public async Task<FacebookUploadResponse> UploadVideoAsync(
        string videoPath, string title, string description, List<string> hashtags)
    {
        var tokens = LoadTokens() ?? throw new InvalidOperationException("Facebook page not connected.");
        if (DateTime.UtcNow > tokens.ExpiresAt)
            throw new InvalidOperationException("Facebook token expired. Please reconnect.");

        var hashtagLine = hashtags.Any()
            ? "\n\n" + string.Join(" ", hashtags.Select(t => t.StartsWith('#') ? t : $"#{t}").Take(30))
            : "";
        var fullDescription = description.Trim() + hashtagLine;

        // Transcode to 1080×1920 portrait (H.264 baseline / AAC) for proper mobile display.
        var fbVideoPath = await TranscodeForFacebookAsync(videoPath);
        try
        {

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromHours(2);

        var fileSize = new FileInfo(fbVideoPath).Length;
        logger.LogInformation("[Facebook] Starting resumable upload to page {Page} ({Bytes:N0} bytes)",
            tokens.PageName, fileSize);

        // ── Phase 1: start ────────────────────────────────────────────────────
        var startResp = await client.PostAsync(
            $"{GraphVideoBase}/{tokens.PageId}/videos",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["upload_phase"]  = "start",
                ["file_size"]     = fileSize.ToString(), // fbVideoPath size
                ["title"]         = title,
                ["description"]   = fullDescription,
                ["access_token"]  = tokens.PageAccessToken,
            }));

        var startBody = await startResp.Content.ReadAsStringAsync();
        logger.LogInformation("[Facebook] Start response: {Body}", startBody);
        if (!startResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Facebook upload start failed: {startBody}");

        using var startDoc  = JsonDocument.Parse(startBody);
        var sessionId       = startDoc.RootElement.GetProperty("upload_session_id").GetString()!;
        var videoId         = startDoc.RootElement.GetProperty("video_id").GetString()!;
        var startOffset     = long.Parse(startDoc.RootElement.GetProperty("start_offset").GetString()!);
        var endOffset       = long.Parse(startDoc.RootElement.GetProperty("end_offset").GetString()!);

        // ── Phase 2: transfer chunks ──────────────────────────────────────────
        using var file = new FileStream(fbVideoPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        while (startOffset < fileSize)
        {
            var chunkSize = (int)(endOffset - startOffset);
            var chunk = new byte[chunkSize];
            file.Seek(startOffset, SeekOrigin.Begin);
            await file.ReadExactlyAsync(chunk);

            var multipart = new MultipartFormDataContent();
            multipart.Add(new StringContent(tokens.PageAccessToken), "access_token");
            multipart.Add(new StringContent("transfer"),             "upload_phase");
            multipart.Add(new StringContent(sessionId),             "upload_session_id");
            multipart.Add(new StringContent(startOffset.ToString()), "start_offset");
            var chunkContent = new ByteArrayContent(chunk);
            chunkContent.Headers.ContentType = new("application/octet-stream");
            multipart.Add(chunkContent, "video_file_chunk", "chunk.mp4");

            var transferResp = await client.PostAsync($"{GraphVideoBase}/{tokens.PageId}/videos", multipart);
            var transferBody = await transferResp.Content.ReadAsStringAsync();
            if (!transferResp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Facebook chunk transfer failed: {transferBody}");

            using var tDoc = JsonDocument.Parse(transferBody);
            startOffset = long.Parse(tDoc.RootElement.GetProperty("start_offset").GetString()!);
            endOffset   = long.Parse(tDoc.RootElement.GetProperty("end_offset").GetString()!);
        }

        // ── Phase 3: finish ───────────────────────────────────────────────────
        var finishResp = await client.PostAsync(
            $"{GraphVideoBase}/{tokens.PageId}/videos",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["upload_phase"]      = "finish",
                ["upload_session_id"] = sessionId,
                ["title"]             = title,
                ["description"]       = fullDescription,
                ["access_token"]      = tokens.PageAccessToken,
            }));

        var finishBody = await finishResp.Content.ReadAsStringAsync();
        logger.LogInformation("[Facebook] Finish response: {Body}", finishBody);
        if (!finishResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Facebook upload finish failed: {finishBody}");

        // ── Poll for permalink ────────────────────────────────────────────────
        var permalink = $"https://www.facebook.com/{tokens.PageId}/videos/{videoId}/";
        for (int i = 0; i < 24; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            var statusJson = await client.GetStringAsync(
                $"{GraphBase}/{videoId}?fields=status,permalink_url&access_token={Uri.EscapeDataString(tokens.PageAccessToken)}");
            using var statusDoc = JsonDocument.Parse(statusJson);

            if (statusDoc.RootElement.TryGetProperty("permalink_url", out var pl)
                && !string.IsNullOrEmpty(pl.GetString()))
            {
                permalink = pl.GetString()!;
                break;
            }
        }

        logger.LogInformation("[Facebook] Video published: {Url}", permalink);
        return new FacebookUploadResponse { VideoId = videoId, Permalink = permalink };
        }
        finally
        {
            if (fbVideoPath != videoPath && File.Exists(fbVideoPath))
                File.Delete(fbVideoPath);
        }
    }

    // ── FFmpeg transcode ──────────────────────────────────────────────────────

    // Ensures portrait 1080×1920, H.264 baseline/4.0, AAC 48kHz, faststart for mobile.
    // No duration trim — Facebook allows full-length videos.
    private async Task<string> TranscodeForFacebookAsync(string inputPath)
    {
        var outputPath = Path.Combine(
            Path.GetDirectoryName(inputPath)!,
            Path.GetFileNameWithoutExtension(inputPath) + "_fb.mp4");

        var ffmpeg = ResolveFfmpegPath();

        var args =
            $"-y -i \"{inputPath}\" " +
            "-filter_complex \"[0:v]scale=1080:1920:force_original_aspect_ratio=decrease," +
                "pad=1080:1920:(ow-iw)/2:(oh-ih)/2:color=black,fps=30,format=yuv420p[vout]\" " +
            "-map \"[vout]\" -map 0:a:0 " +
            "-c:v libx264 -profile:v baseline -level:v 4.0 -preset veryfast " +
            "-c:a aac -ar 48000 -ac 2 -b:a 128k " +
            "-movflags +faststart " +
            $"\"{outputPath}\"";

        logger.LogInformation("[Facebook] Transcoding for mobile: {File}", Path.GetFileName(inputPath));

        var psi = new ProcessStartInfo
        {
            FileName               = ffmpeg,
            Arguments              = args,
            RedirectStandardError  = true,
            RedirectStandardOutput = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
        };

        using var process = Process.Start(psi)!;
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg transcode for Facebook failed: {stderr}");

        return outputPath;
    }

    private string ResolveFfmpegPath()
    {
        var configPath = config["FFmpeg:Path"];
        if (!string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath))
            return configPath;

        var machinePath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        var userPath    = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)    ?? "";
        foreach (var dir in (machinePath + ";" + userPath).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var localAppData   = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetPackages))
        {
            var match = Directory.GetFiles(wingetPackages, "ffmpeg.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (match != null) return match;
        }

        throw new InvalidOperationException("FFmpeg not found. Set 'FFmpeg:Path' in appsettings.json.");
    }

    // ── Token helpers ─────────────────────────────────────────────────────────

    public FacebookPageTokens? LoadTokens()
    {
        if (!File.Exists(TokensPath)) return null;
        try { return JsonSerializer.Deserialize<FacebookPageTokens>(File.ReadAllText(TokensPath), JsonOpts); }
        catch { return null; }
    }

    public void Disconnect()
    {
        if (File.Exists(TokensPath)) File.Delete(TokensPath);
    }

    private void SaveTokens(FacebookPageTokens tokens)
        => File.WriteAllText(TokensPath,
            JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true }));
}
