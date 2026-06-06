using AIAnimateContentCreation.Agents.Content;
using AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;
using AIAnimateContentCreation.Agents.Scene;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimateContentCreation.Controllers;

/// <summary>
/// Health endpoint for prompt-template integrity checks.
/// Verifies required prompt files and placeholders are present.
/// </summary>
[ApiController]
[Route("api/health/prompts")]
public class PromptsHealthController(
    ContentPromptTemplateLoader contentPrompts,
    ScenePromptTemplateLoader scenePrompts,
    NarrationPromptTemplateLoader narrationPrompts) : ControllerBase
{
    /// <summary>
    /// GET /api/health/prompts
    /// Returns prompt validation status for Content, Scene, and Narration prompt sets.
    /// </summary>
    [HttpGet]
    public IActionResult Get()
    {
        var checks = new Dictionary<string, string>();

        try
        {
            contentPrompts.ValidateTemplates();
            checks["content"] = "ok";
        }
        catch (Exception ex)
        {
            checks["content"] = ex.Message;
        }

        try
        {
            scenePrompts.ValidateTemplates();
            checks["scene"] = "ok";
        }
        catch (Exception ex)
        {
            checks["scene"] = ex.Message;
        }

        try
        {
            narrationPrompts.ValidateTemplates();
            checks["narration"] = "ok";
        }
        catch (Exception ex)
        {
            checks["narration"] = ex.Message;
        }

        var allOk = checks.Values.All(v => v == "ok");
        if (allOk)
        {
            return Ok(new { ok = true, checks });
        }

        return StatusCode(StatusCodes.Status503ServiceUnavailable, new { ok = false, checks });
    }
}
