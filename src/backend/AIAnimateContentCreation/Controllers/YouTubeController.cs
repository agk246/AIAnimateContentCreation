using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.Publishing.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimateContentCreation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class YouTubeController(
    IPublishingAgent publishingAgent,
    IWebHostEnvironment env,
    ILogger<YouTubeController> logger) : ControllerBase
{
    // ── Step 1: get the Google consent URL ───────────────────────────────────

    [HttpGet("auth-url")]
    public IActionResult GetAuthUrl()
    {
        try { return Ok(new { url = publishingAgent.GetYouTubeAuthUrlDto().Url }); }
        catch (Exception ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ── Step 2: Google redirects here after consent ───────────────────────────

    [HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? error)
    {
        // Return a tiny self-closing page that posts a message back to the opener
        string script;
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
        {
            var msg = error ?? "No code returned.";
            script = $"window.opener?.postMessage({{youtube:'error',message:{System.Text.Json.JsonSerializer.Serialize(msg)}}}, '*');";
            return Content(HtmlPage("Connection failed", $"<p style='color:red'>Error: {msg}</p>", script), "text/html");
        }

        try
        {
            var tokens = await publishingAgent.ConnectYouTubeAsync(new PublishingConnectYouTubeRequest(code));
            script = $"window.opener?.postMessage({{youtube:'connected',channel:{System.Text.Json.JsonSerializer.Serialize(tokens.ChannelName)}}}, '*');";
            return Content(HtmlPage("Connected!", $"<p>✅ Connected to <strong>{tokens.ChannelName}</strong>. This tab will close.</p>", script), "text/html");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "YouTube token exchange failed.");
            script = $"window.opener?.postMessage({{youtube:'error',message:{System.Text.Json.JsonSerializer.Serialize(ex.Message)}}}, '*');";
            return Content(HtmlPage("Connection failed", $"<p style='color:red'>{ex.Message}</p>", script), "text/html");
        }
    }

    // ── Status: is the user connected? ───────────────────────────────────────

    [HttpGet("status")]
    public IActionResult Status()
    {
        var channelName = publishingAgent.GetYouTubeChannelNameOrDefault();
        return Ok(new
        {
            connected    = !string.IsNullOrWhiteSpace(channelName),
            channel_name = channelName,
        });
    }

    // ── List channel playlists ────────────────────────────────────────────────

    [HttpGet("playlists")]
    public async Task<IActionResult> GetPlaylists()
    {
        try
        {
            var playlists = await publishingAgent.GetYouTubePlaylistsAsync();
            return Ok(new { playlists });
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("not connected"))
        {
            return Unauthorized(new { error = "YouTube account not connected." });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch YouTube playlists.");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    // ── Upload the generated video ────────────────────────────────────────────

    [HttpPost("upload")]
    [RequestSizeLimit(500 * 1024 * 1024)]
    public async Task<IActionResult> Upload([FromBody] YouTubeUploadRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId))
            return BadRequest(new { error = "session_id is required." });

        var videoPath = Path.Combine(env.WebRootPath, "generated", request.SessionId, "video.mp4");
        if (!System.IO.File.Exists(videoPath))
            return NotFound(new { error = "Video not found. Assemble the video first." });

        string? thumbnailPath = null;
        if (request.ThumbnailSceneIdx.HasValue)
        {
            var candidate = Path.Combine(env.WebRootPath, "generated", request.SessionId,
                "images", $"scene_{request.ThumbnailSceneIdx.Value + 1}.png");
            if (System.IO.File.Exists(candidate))
                thumbnailPath = candidate;
            else
                logger.LogWarning("Thumbnail scene image not found: {Path}", candidate);
        }

        try
        {
            var result = await publishingAgent.PublishYouTubeAsync(
                new PublishingYouTubeUploadRequest(
                    videoPath,
                    request.Title,
                    request.Description,
                    request.Tags,
                    request.Privacy,
                    request.MadeForKids,
                    request.PlaylistId,
                    thumbnailPath));

            return Ok(result);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("not connected"))
        {
            return Unauthorized(new { error = "YouTube account not connected. Connect first." });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "YouTube upload failed.");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    // ── Disconnect ────────────────────────────────────────────────────────────

    [HttpPost("disconnect")]
    public IActionResult Disconnect()
    {
        publishingAgent.DisconnectYouTube();
        return Ok(new { disconnected = true });
    }

    // ── Helper ────────────────────────────────────────────────────────────────

    private static string HtmlPage(string title, string body, string script) => $$"""
        <!DOCTYPE html>
        <html><head><meta charset="utf-8">
        <title>{{title}}</title>
        <style>
          body{font-family:sans-serif;display:flex;align-items:center;justify-content:center;
               height:100vh;margin:0;background:#0f172a;color:#e2e8f0}
          .box{text-align:center;padding:2rem}
        </style>
        </head>
        <body><div class="box">
          <h2>{{title}}</h2>
          {{body}}
          <p style="color:#64748b;font-size:.85rem">You can close this tab.</p>
        </div>
        <script>
          {{script}}
          setTimeout(() => window.close(), 1500);
        </script>
        </body></html>
        """;
}
