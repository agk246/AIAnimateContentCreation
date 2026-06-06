using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.Publishing.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimateContentCreation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class InstagramController(
    IPublishingAgent publishingAgent,
    IWebHostEnvironment env,
    ILogger<InstagramController> logger) : ControllerBase
{
    [HttpGet("auth-url")]
    public IActionResult GetAuthUrl()
    {
        try { return Ok(new { url = publishingAgent.GetInstagramAuthUrlDto().Url }); }
        catch (Exception ex) { return BadRequest(new { error = ex.Message }); }
    }
  [HttpGet("callback")]
  public async Task<IActionResult> Callback(
    [FromQuery] string? code,
    [FromQuery] string? error,
    [FromQuery(Name = "error_reason")] string? errorReason,
    [FromQuery(Name = "error_description")] string? errorDescription)
  {
    string script;

    if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
    {
      var msg = errorDescription ?? errorReason ?? error ?? "No code returned.";

      script = $"window.opener?.postMessage({{instagram:'error',message:{System.Text.Json.JsonSerializer.Serialize(msg)}}}, '*');";

      return Content(
          HtmlPage("Connection failed", $"<p style='color:red'>Error: {msg}</p>", script),
          "text/html");
    }

    try
    {
      logger.LogInformation("Instagram OAuth callback hit. Code exists: {HasCode}", !string.IsNullOrWhiteSpace(code));

      var tokens = await publishingAgent.ConnectInstagramAsync(new PublishingConnectInstagramRequest(code));

      script = $"window.opener?.postMessage({{instagram:'connected',username:{System.Text.Json.JsonSerializer.Serialize(tokens.Username)}}}, '*');";

      return Content(
          HtmlPage("Connected!", $"<p>✅ Connected as <strong>@{tokens.Username}</strong>. This tab will close.</p>", script),
          "text/html");
    }
    catch (Exception ex)
    {
      logger.LogError(ex, "Instagram token exchange failed.");

      script = $"window.opener?.postMessage({{instagram:'error',message:{System.Text.Json.JsonSerializer.Serialize(ex.Message)}}}, '*');";

      return Content(
          HtmlPage("Connection failed", $"<p style='color:red'>{ex.Message}</p>", script),
          "text/html");
    }
  }

  [HttpGet("status")]
    public IActionResult Status()
    {
        var username = publishingAgent.GetInstagramUsernameOrDefault();
        return Ok(new InstagramStatus
        {
            Connected = !string.IsNullOrWhiteSpace(username),
            Username  = username,
        });
    }

    [HttpPost("upload")]
    [RequestSizeLimit(500 * 1024 * 1024)]
    public async Task<IActionResult> Upload([FromBody] InstagramUploadRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId))
            return BadRequest(new { error = "session_id is required." });

        var videoPath = Path.Combine(env.WebRootPath, "generated", request.SessionId, "video.mp4");
        if (!System.IO.File.Exists(videoPath))
            return NotFound(new { error = "Video not found. Assemble the video first." });

        try
        {
            var result = await publishingAgent.PublishInstagramReelAsync(
                new PublishingInstagramUploadRequest(
                    videoPath,
                    request.Caption,
                    request.Hashtags,
                    request.ShareToFeed));

            return Ok(result);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("not connected"))
        {
            return Unauthorized(new { error = "Instagram account not connected. Connect first." });
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("expired"))
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Instagram Reel upload failed.");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPost("disconnect")]
    public IActionResult Disconnect()
    {
        publishingAgent.DisconnectInstagram();
        return Ok(new { disconnected = true });
    }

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
