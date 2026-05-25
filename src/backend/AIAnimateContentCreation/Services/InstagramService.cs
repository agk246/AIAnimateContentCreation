using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Instagram Reels publishing via the Meta Graph API.
///
/// Prerequisites (one-time setup in Meta Developer Console):
///   1. Create a Meta App (Business type)
///   2. Add "Instagram Graph API" product
///   3. Add permissions: instagram_basic, instagram_content_publish,
///      pages_show_list, pages_read_engagement
///   4. Set redirect URI to match Instagram:RedirectUri in appsettings.json
///   5. The Instagram account must be a Professional account (Creator or Business)
///      linked to a Facebook Page
/// </summary>
public class InstagramService(
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IWebHostEnvironment env,
    ILogger<InstagramService> logger)
{
    private const string GraphBase = "https://graph.facebook.com/v25.0";

  private string TokensPath => Path.Combine(env.ContentRootPath, "instagram-tokens.json");

  private string AppId =>
      config["Instagram:AppId"]
      ?? throw new InvalidOperationException("Instagram:AppId not configured.");

  private string AppSecret =>
      config["Instagram:AppSecret"]
      ?? throw new InvalidOperationException("Instagram:AppSecret not configured.");

  private string RedirectUri =>
      config["Instagram:RedirectUri"]
      ?? throw new InvalidOperationException("Instagram:RedirectUri not configured.");



    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

  // ── OAuth ─────────────────────────────────────────────────────────────────

 
  public string GetAuthUrl()
  {
    var scopes =
        "pages_show_list,pages_read_engagement,instagram_basic,instagram_content_publish,business_management";

    logger.LogInformation("Instagram GetAuthUrl — AppId: {AppId}, RedirectUri: {RedirectUri}", AppId, RedirectUri);

    return "https://www.facebook.com/v25.0/dialog/oauth"
        + $"?client_id={Uri.EscapeDataString(AppId.Trim())}"
        + $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}"
        + $"&scope={Uri.EscapeDataString(scopes)}"
        + "&response_type=code"
        + "&auth_type=rerequest";
  }



  public async Task<InstagramTokens> ExchangeCodeAsync(string code)
  {
    var client = httpClientFactory.CreateClient();

    logger.LogInformation("[Instagram] Starting code exchange...");

    var tokenUrl =
        $"{GraphBase}/oauth/access_token" +
        $"?client_id={Uri.EscapeDataString(AppId.Trim())}" +
        $"&redirect_uri={Uri.EscapeDataString(RedirectUri.Trim())}" +
        $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}" +
        $"&code={Uri.EscapeDataString(code.Trim())}";

    var tokenHttpResp = await client.GetAsync(tokenUrl);
    var tokenResp = await tokenHttpResp.Content.ReadAsStringAsync();

    if (!tokenHttpResp.IsSuccessStatusCode)
    {
      logger.LogError("[Instagram] Short token exchange failed: {Response}", tokenResp);
      throw new InvalidOperationException($"Short token exchange failed: {tokenResp}");
    }

    using var shortDoc = JsonDocument.Parse(tokenResp);
    var shortToken = shortDoc.RootElement.GetProperty("access_token").GetString()
        ?? throw new InvalidOperationException("Short access token missing.");

    logger.LogInformation("[Instagram] Short token received.");

    var longUrl =
        $"{GraphBase}/oauth/access_token" +
        $"?grant_type=fb_exchange_token" +
        $"&client_id={Uri.EscapeDataString(AppId.Trim())}" +
        $"&client_secret={Uri.EscapeDataString(AppSecret.Trim())}" +
        $"&fb_exchange_token={Uri.EscapeDataString(shortToken)}";

    var longHttpResp = await client.GetAsync(longUrl);
    var longResp = await longHttpResp.Content.ReadAsStringAsync();

    if (!longHttpResp.IsSuccessStatusCode)
    {
      logger.LogError("[Instagram] Long token exchange failed: {Response}", longResp);
      throw new InvalidOperationException($"Long token exchange failed: {longResp}");
    }

    using var longDoc = JsonDocument.Parse(longResp);
    var longToken = longDoc.RootElement.GetProperty("access_token").GetString()
        ?? throw new InvalidOperationException("Long access token missing.");

    var expiresIn = longDoc.RootElement.TryGetProperty("expires_in", out var ei)
        ? ei.GetInt64()
        : 5_184_000L;

    logger.LogInformation("[Instagram] Long token received.");

    var (igUserId, username) = await GetIgAccountAsync(client, longToken);

    var tokens = new InstagramTokens
    {
      AccessToken = longToken,
      IgUserId = igUserId,
      Username = username,
      ExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn - 3600)
    };

    SaveTokens(tokens);

    logger.LogInformation("[Instagram] Connected as @{Username} ig_user_id={Id}", username, igUserId);

    return tokens;
  }
  private async Task<(string igUserId, string username)> GetIgAccountAsync(HttpClient client, string token)
  {
    // Important: request access_token also
    var pagesUrl =
        $"{GraphBase}/me/accounts" +
        $"?fields=id,name,access_token" +
        $"&access_token={Uri.EscapeDataString(token)}";

    var pagesJson = await client.GetStringAsync(pagesUrl);
    logger.LogInformation("[Instagram] Pages JSON: {Json}", pagesJson);

    using var pagesDoc = JsonDocument.Parse(pagesJson);

    var pages = pagesDoc.RootElement
        .GetProperty("data")
        .EnumerateArray()
        .ToList();

    foreach (var page in pages)
    {
      var pageId = page.GetProperty("id").GetString()!;
      var pageName = page.GetProperty("name").GetString() ?? pageId;

      if (!page.TryGetProperty("access_token", out var pageTokenElement))
      {
        logger.LogWarning("[Instagram] Page token missing for page {PageName}", pageName);
        continue;
      }

      var pageToken = pageTokenElement.GetString()!;

      logger.LogInformation("[Instagram] Checking page {PageName} - {PageId}", pageName, pageId);

      var igUrl =
          $"{GraphBase}/{pageId}" +
          $"?fields=instagram_business_account" +
          $"&access_token={Uri.EscapeDataString(pageToken)}";

      var igJson = await client.GetStringAsync(igUrl);
      logger.LogInformation("[Instagram] IG JSON for page {PageName}: {Json}", pageName, igJson);

      using var igDoc = JsonDocument.Parse(igJson);

      if (!igDoc.RootElement.TryGetProperty("instagram_business_account", out var igAcct))
        continue;

      var igId = igAcct.GetProperty("id").GetString()!;

      var userJson = await client.GetStringAsync(
          $"{GraphBase}/{igId}" +
          $"?fields=username" +
          $"&access_token={Uri.EscapeDataString(pageToken)}");

      logger.LogInformation("[Instagram] IG User JSON: {Json}", userJson);

      using var userDoc = JsonDocument.Parse(userJson);

      var username = userDoc.RootElement.TryGetProperty("username", out var un)
          ? un.GetString()!
          : igId;

      return (igId, username);
    }

    throw new InvalidOperationException(
        "No Instagram Business or Creator account linked to your Facebook pages. " +
        "Connect your Instagram account to a Facebook Page in Meta Business Suite.");
  }

  // ── Upload Reel ───────────────────────────────────────────────────────────

  public async Task<InstagramUploadResponse> UploadReelAsync(
        string videoPath, string caption, List<string> hashtags, bool shareToFeed = true)
    {
        var tokens = LoadTokens() ?? throw new InvalidOperationException("Instagram account not connected.");
        CheckTokenExpiry(tokens);

        var token   = tokens.AccessToken;
        var igId    = tokens.IgUserId;

        // Keep the app resilient even if the client sends raw or duplicated tags.
        var normalizedTags = NormalizeHashtags(hashtags);
        var missingTags = normalizedTags
            .Where(tag => !caption.Contains(tag, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var cleanCaption = caption.Trim();
        var hashtagLine = missingTags.Any()
            ? "\n\n" + string.Join(" ", missingTags)
            : "";
        var fullCaption = cleanCaption + hashtagLine;

        // Re-encode to Instagram Reels spec: H.264 main/4.0, yuv420p, 1080×1920, 30fps, AAC 48kHz stereo.
        var igVideoPath = await TranscodeForInstagramAsync(videoPath);
        try
        {

        var fileInfo = new FileInfo(igVideoPath);
        var client   = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromHours(2);

        // ── Step 1: create resumable upload container ─────────────────────────
        logger.LogInformation("[Instagram] Creating Reel container for {User}…", tokens.Username);

        // Send parameters as POST body — avoids URL-length limits with long captions.
        var containerParams = new Dictionary<string, string>
        {
            ["media_type"]    = "REELS",
            ["upload_type"]   = "resumable",
            ["caption"]       = fullCaption,
            ["share_to_feed"] = shareToFeed.ToString().ToLower(),
            ["access_token"]  = token,
        };
        var containerResp = await client.PostAsync(
            $"{GraphBase}/{igId}/media",
            new FormUrlEncodedContent(containerParams));

        var containerBody = await containerResp.Content.ReadAsStringAsync();
        logger.LogWarning("[Instagram] Container response ({Status}): {Body}",
            (int)containerResp.StatusCode, containerBody);

        if (!containerResp.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Instagram container creation failed ({(int)containerResp.StatusCode}): {containerBody}");

        var containerDoc = JsonDocument.Parse(containerBody).RootElement;

        if (containerDoc.TryGetProperty("error", out var apiErr))
        {
            var apiMsg = apiErr.TryGetProperty("message", out var m) ? m.GetString() : containerBody;
            throw new InvalidOperationException($"Instagram container API error: {apiMsg}");
        }

        var containerId = containerDoc.GetProperty("id").GetString()!;
        var uploadUri   = containerDoc.GetProperty("uri").GetString()!;

        // ── Step 2: upload video bytes ────────────────────────────────────────
        // ByteArrayContent guarantees a fixed Content-Length with no chunked-encoding fallback.
        // Token is appended to the upload URI — rupload.facebook.com ignores the Authorization
        // Validate duration: Instagram Reels requires 3–90 seconds.
        var duration = await ProbeDurationAsync(igVideoPath);
        logger.LogInformation("[Instagram] Transcoded video duration: {Secs:F1}s", duration);
        if (duration < 3)
            throw new InvalidOperationException(
                $"Video is too short ({duration:F1}s). Instagram Reels requires at least 3 seconds.");

        var videoBytes = await File.ReadAllBytesAsync(igVideoPath);

        logger.LogWarning("[Instagram] Uploading {Bytes:N0} bytes ({Secs:F1}s). ContainerId={Id}",
            videoBytes.Length, duration, containerId);

        // rupload.facebook.com requires Authorization: OAuth header.
        var uploadReq = new HttpRequestMessage(HttpMethod.Post, uploadUri);
        uploadReq.Headers.TryAddWithoutValidation("Authorization", $"OAuth {token.Trim()}");
        uploadReq.Headers.TryAddWithoutValidation("offset",    "0");
        uploadReq.Headers.TryAddWithoutValidation("file_size", videoBytes.Length.ToString());
        uploadReq.Content = new ByteArrayContent(videoBytes);
        uploadReq.Content.Headers.ContentType   = new MediaTypeHeaderValue("application/octet-stream");
        uploadReq.Content.Headers.ContentLength = videoBytes.Length;

        var uploadResp = await client.SendAsync(uploadReq);
        var uploadBody = await uploadResp.Content.ReadAsStringAsync();
        logger.LogWarning("[Instagram] Upload response ({Status}): {Body}",
            (int)uploadResp.StatusCode, uploadBody);

        // Meta returns ProcessingFailedError in the body, sometimes with a 2xx status.
        if (uploadBody.Contains("ProcessingFailedError", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Instagram rejected the video (ProcessingFailedError). " +
                "Requirements: H.264 video + AAC audio, 9:16 aspect ratio, 1080×1920 px, 3–90 seconds, under 1 GB. " +
                $"Raw: {uploadBody}");

        if (!uploadResp.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Instagram video upload failed ({(int)uploadResp.StatusCode}): {uploadBody}");

        // ── Step 3: poll until container is FINISHED ──────────────────────────
        logger.LogInformation("[Instagram] Waiting for container {Id} to finish processing…", containerId);

        var finished = false;
        for (int attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(10));

            var statusRaw  = await client.GetStringAsync(
                $"{GraphBase}/{containerId}?fields=status_code,status&access_token={Uri.EscapeDataString(token)}");
            var statusDoc  = JsonDocument.Parse(statusRaw).RootElement;
            var statusCode = statusDoc.TryGetProperty("status_code", out var sc) ? sc.GetString() : "";

            logger.LogInformation("[Instagram] Container status attempt {Attempt}: {Status}", attempt + 1, statusCode);

            if (statusCode == "FINISHED") { finished = true; break; }
            if (statusCode == "ERROR")
            {
                var detail = statusDoc.TryGetProperty("status", out var st) ? st.GetString() : "no detail";
                throw new InvalidOperationException(
                    $"Instagram container processing failed. status={detail}. " +
                    "Check that the video is H.264/AAC, 9:16, 1080p, 3–90 seconds.");
            }
        }

        if (!finished)
            throw new InvalidOperationException(
                "Instagram container did not finish processing after 5 minutes. " +
                "The video may be too large or in an unsupported format.");

        // ── Step 4: publish ───────────────────────────────────────────────────
        var publishResp = await client.PostAsync(
            $"{GraphBase}/{igId}/media_publish" +
            $"?creation_id={Uri.EscapeDataString(containerId)}" +
            $"&access_token={Uri.EscapeDataString(token)}",
            null);

        var publishBody = await publishResp.Content.ReadAsStringAsync();
        if (!publishResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Instagram publish failed ({(int)publishResp.StatusCode}): {publishBody}");

        var mediaId = JsonDocument.Parse(publishBody).RootElement.GetProperty("id").GetString()!;

        // Fetch permalink
        var permalinkResp = await client.GetStringAsync(
            $"{GraphBase}/{mediaId}?fields=permalink&access_token={Uri.EscapeDataString(token)}");
        var permalink = JsonDocument.Parse(permalinkResp).RootElement
            .TryGetProperty("permalink", out var pl) ? pl.GetString()! : $"https://www.instagram.com/p/{mediaId}/";

        logger.LogInformation("[Instagram] Reel published: {Url}", permalink);
        return new InstagramUploadResponse { MediaId = mediaId, Permalink = permalink };
        }
        finally
        {
            if (igVideoPath != videoPath && File.Exists(igVideoPath))
                File.Delete(igVideoPath);
        }
    }

    // ── Token helpers ─────────────────────────────────────────────────────────

    public InstagramTokens? LoadTokens()
    {
        if (!File.Exists(TokensPath)) return null;
        try { return JsonSerializer.Deserialize<InstagramTokens>(File.ReadAllText(TokensPath), JsonOpts); }
        catch { return null; }
    }

    public void Disconnect()
    {
        if (File.Exists(TokensPath)) File.Delete(TokensPath);
    }

    private void SaveTokens(InstagramTokens tokens)
        => File.WriteAllText(TokensPath,
            JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true }));

    private static void CheckTokenExpiry(InstagramTokens tokens)
    {
        if (DateTime.UtcNow > tokens.ExpiresAt)
            throw new InvalidOperationException(
                "Instagram token has expired (Meta tokens last ~60 days). Please reconnect.");
    }

    private static List<string> NormalizeHashtags(IEnumerable<string> hashtags) =>
        hashtags
            .Select(tag => tag.Trim().ToLowerInvariant())
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.StartsWith('#') ? tag : $"#{tag}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToList();

    // ── FFmpeg transcode ──────────────────────────────────────────────────────

    // Re-encodes to Instagram Reels spec so Meta's rupload never rejects the bytes.
    // Spec: H.264 main/4.0, yuv420p, 1080×1920 (letterboxed), 30 fps, AAC 48 kHz stereo,
    // movflags faststart (moov atom at start), guaranteed audio track (silent fallback).
    private async Task<string> TranscodeForInstagramAsync(string inputPath)
    {
        var outputPath = Path.Combine(
            Path.GetDirectoryName(inputPath)!,
            Path.GetFileNameWithoutExtension(inputPath) + "_ig.mp4");

        var ffmpeg    = ResolveFfmpegPath();
        var hasAudio  = await ProbeHasAudioAsync(inputPath);
        var srcDur    = await ProbeDurationAsync(inputPath);
        var trimArg   = srcDur > 90 ? "-t 90 " : "";
        if (srcDur > 90)
            logger.LogWarning("[Instagram] Video is {Secs:F1}s — trimming to 90s for Reels.", srcDur);

        // Use direct audio map to avoid amix introducing artefacts.
        // If no audio track exists, inject a silent track from anullsrc.
        string args;
        if (hasAudio)
        {
            args =
                $"-y -i \"{inputPath}\" " +
                "-filter_complex \"[0:v]scale=1080:1920:force_original_aspect_ratio=decrease," +
                    "pad=1080:1920:(ow-iw)/2:(oh-ih)/2:color=black,fps=30,format=yuv420p[vout]\" " +
                "-map \"[vout]\" -map 0:a:0 " +
                "-c:v libx264 -profile:v main -level:v 4.0 -preset veryfast " +
                "-b:v 3500k -maxrate 5000k -bufsize 5000k " +
                "-c:a aac -ar 48000 -ac 2 -b:a 128k " +
                $"-movflags +faststart {trimArg}" +
                $"\"{outputPath}\"";
        }
        else
        {
            args =
                $"-y -i \"{inputPath}\" -f lavfi -i \"anullsrc=r=48000:cl=stereo\" " +
                "-filter_complex \"[0:v]scale=1080:1920:force_original_aspect_ratio=decrease," +
                    "pad=1080:1920:(ow-iw)/2:(oh-ih)/2:color=black,fps=30,format=yuv420p[vout]\" " +
                "-map \"[vout]\" -map 1:a " +
                "-c:v libx264 -profile:v main -level:v 4.0 -preset veryfast " +
                "-b:v 3500k -maxrate 5000k -bufsize 5000k " +
                "-c:a aac -ar 48000 -ac 2 -b:a 128k " +
                $"-shortest -movflags +faststart {trimArg}" +
                $"\"{outputPath}\"";
        }

        logger.LogInformation("[Instagram] Transcoding for Reels (hasAudio={HasAudio}): {File}",
            hasAudio, Path.GetFileName(inputPath));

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
            throw new InvalidOperationException($"FFmpeg transcode for Instagram failed: {stderr}");

        return outputPath;
    }

    private async Task<double> ProbeDurationAsync(string videoPath)
    {
        try
        {
            var ffprobePath = ResolveFfprobePath();
            if (ffprobePath == null) return 30;

            var psi = new ProcessStartInfo
            {
                FileName               = ffprobePath,
                Arguments              = $"-v error -show_entries format=duration -of csv=p=0 \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                UseShellExecute        = false,
                CreateNoWindow         = true,
            };
            using var proc = Process.Start(psi)!;
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return double.TryParse(output.Trim(), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 30;
        }
        catch { return 30; }
    }

    private async Task<bool> ProbeHasAudioAsync(string videoPath)
    {
        try
        {
            var ffprobePath = ResolveFfprobePath();
            if (ffprobePath == null) return true;

            var psi = new ProcessStartInfo
            {
                FileName               = ffprobePath,
                Arguments              = $"-v error -select_streams a:0 -show_entries stream=codec_type -of csv=p=0 \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                UseShellExecute        = false,
                CreateNoWindow         = true,
            };
            using var proc = Process.Start(psi)!;
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return output.Trim().Equals("audio", StringComparison.OrdinalIgnoreCase);
        }
        catch { return true; }
    }

    private string? ResolveFfprobePath()
    {
        try
        {
            var adjacent = Path.Combine(Path.GetDirectoryName(ResolveFfmpegPath())!, "ffprobe.exe");
            if (File.Exists(adjacent)) return adjacent;
        }
        catch { }
        return null;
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
}
