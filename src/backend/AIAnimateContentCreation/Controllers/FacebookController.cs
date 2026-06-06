using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.Publishing.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimateContentCreation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class FacebookController(
    IPublishingAgent publishingAgent,
    IWebHostEnvironment env,
    ILogger<FacebookController> logger) : ControllerBase
{
    [HttpGet("auth-url")]
    public IActionResult GetAuthUrl()
    {
        try { return Ok(new { url = publishingAgent.GetFacebookAuthUrlDto().Url }); }
        catch (Exception ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet("callback")]
    public async Task<IActionResult> Callback(
        [FromQuery] string? code,
        [FromQuery] string? error,
        [FromQuery(Name = "error_reason")]      string? errorReason,
        [FromQuery(Name = "error_description")] string? errorDescription)
    {
        string script;

        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
        {
            var msg = errorDescription ?? errorReason ?? error ?? "No code returned.";
            script = $"window.opener?.postMessage({{facebook:'error',message:{System.Text.Json.JsonSerializer.Serialize(msg)}}}, '*');";
            return Content(HtmlPage("Connection failed",
                $"<p style='color:red'>Error: {msg}</p>", script), "text/html");
        }

        try
        {
            logger.LogInformation("[Facebook] OAuth callback — exchanging code.");
            var tokens = await publishingAgent.ConnectFacebookAsync(new PublishingConnectFacebookRequest(code));
            script = $"window.opener?.postMessage({{facebook:'connected',pageName:{System.Text.Json.JsonSerializer.Serialize(tokens.PageName)}}}, '*');";
            return Content(HtmlPage("Connected!",
                $"<p>✅ Connected to <strong>{tokens.PageName}</strong>. This tab will close.</p>",
                script), "text/html");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "[Facebook] Token exchange failed.");
            script = $"window.opener?.postMessage({{facebook:'error',message:{System.Text.Json.JsonSerializer.Serialize(ex.Message)}}}, '*');";
            return Content(HtmlPage("Connection failed",
                $"<p style='color:red'>{ex.Message}</p>", script), "text/html");
        }
    }

    [HttpGet("status")]
    public IActionResult Status()
    {
        var pageName = publishingAgent.GetFacebookPageNameOrDefault();
        return Ok(new FacebookStatus
        {
            Connected = !string.IsNullOrWhiteSpace(pageName),
            PageName  = pageName,
        });
    }

    [HttpPost("upload")]
    [RequestSizeLimit(2L * 1024 * 1024 * 1024)] // 2 GB
    public async Task<IActionResult> Upload([FromBody] FacebookUploadRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId))
            return BadRequest(new { error = "session_id is required." });

        var videoPath = Path.Combine(env.WebRootPath, "generated", request.SessionId, "video.mp4");
        if (!System.IO.File.Exists(videoPath))
            return NotFound(new { error = "Video not found. Assemble the video first." });

        try
        {
            var result = await publishingAgent.PublishFacebookVideoAsync(
                new PublishingFacebookUploadRequest(
                    videoPath,
                    request.Title,
                    request.Description,
                    request.Hashtags));

            return Ok(result);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("not connected"))
        {
            return Unauthorized(new { error = "Facebook page not connected. Connect first." });
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("expired"))
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "[Facebook] Video upload failed.");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPost("disconnect")]
    public IActionResult Disconnect()
    {
        publishingAgent.DisconnectFacebook();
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
