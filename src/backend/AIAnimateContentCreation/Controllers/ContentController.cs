using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.Content.Contracts;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Agents.Scene.Contracts;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Services;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimateContentCreation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ContentController(
    IContentAgent contentAgent,
    ISceneAgent sceneAgent,
    VisionAiService visionAiService,
    IResearchAgent researchAgent,
    IFactExtractionAgent factExtractionAgent,
    SceneValidationService sceneValidator) : ControllerBase
{
    private IActionResult? ValidateVideoMode(string? videoMode, string? videoRatio, out string normalizedMode)
    {
        if (!VideoFormatProfile.TryResolveMode(videoRatio, videoMode, out normalizedMode))
        {
            return BadRequest(new
            {
                error = $"Unsupported video ratio/mode. video_ratio allowed: {VideoFormatProfile.AllowedRatiosMessage}. video_mode allowed: {VideoFormatProfile.AllowedValuesMessage}."
            });
        }

        return null;
    }

    /// <summary>
    /// Step 1 of the Content Only two-step flow.
    /// Returns plain readable educational prose for user review — no scene breakdown.
    /// The client shows this text and waits for the user to Accept before calling /generate.
    /// </summary>
    [HttpPost("generate-raw")]
    public async Task<IActionResult> GenerateRaw([FromBody] ContentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic))
            return BadRequest(new { error = "Topic is required." });
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out var normalizedVideoMode);
        if (videoModeValidation is not null) return videoModeValidation;

        var rawContent = await contentAgent.GenerateRawContentAsync(
            request.Topic,
            request.ContentTone     ?? "educational",
            request.Language        ?? "english",
            string.IsNullOrWhiteSpace(request.CustomResearchContext) ? null : request.CustomResearchContext,
            request.SceneCount,
            request.TargetDurationSecs,
            normalizedVideoMode);

        return Ok(new { topic = request.Topic, raw_content = rawContent });
    }

    /// <summary>
    /// Conversational refinement of raw educational content.
    /// Accepts the full chat history so every reply is grounded in the whole conversation.
    /// </summary>
    [HttpPost("chat-refine")]
    public async Task<IActionResult> ChatRefine([FromBody] ChatRefineRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic) || string.IsNullOrWhiteSpace(request.UserMessage))
            return BadRequest(new { error = "Topic and user_message are required." });

        var reply = await contentAgent.ChatRefineAsync(
            request.Topic,
            request.CurrentContent,
            request.History,
            request.UserMessage);

        return Ok(new ChatRefineResponse(reply));
    }

    // ── Scene outline flow ────────────────────────────────────────────────────

    [HttpPost("extract-key-points")]
    public async Task<IActionResult> ExtractKeyPoints([FromBody] ExtractKeyPointsRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Content))
            return BadRequest(new { error = "Content is required." });

        var result = await sceneAgent.ExtractKeyPointsAsync(
            new SceneExtractKeyPointsRequest(request.Topic, request.Content));
        return Ok(new ExtractKeyPointsResponse(result.KeyPoints));
    }

    [HttpPost("generate-outline")]
    public async Task<IActionResult> GenerateOutline([FromBody] GenerateOutlineRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic) || string.IsNullOrWhiteSpace(request.Content))
            return BadRequest(new { error = "Topic and content are required." });
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out var normalizedVideoMode);
        if (videoModeValidation is not null) return videoModeValidation;

        var result = await sceneAgent.GenerateOutlineAsync(
            new SceneGenerateOutlineRequest(
                request.Topic,
                request.Content,
                request.SelectedKeyPoints,
                request.Template,
                request.SceneCount,
                request.TargetDurationSecs,
                normalizedVideoMode,
                request.VideoRatio));

        return Ok(new GenerateOutlineResponse(result.Outline));
    }

    /// <summary>
    /// Generates the full scene breakdown from the user-approved outline.
    /// The outline is injected as a REQUIRED SCENE PLAN so the AI follows it exactly.
    /// </summary>
    [HttpPost("generate-from-outline")]
    public async Task<IActionResult> GenerateFromOutline([FromBody] GenerateFromOutlineRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic) || request.Outline.Count == 0)
            return BadRequest(new { error = "Topic and outline are required." });
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out var normalizedVideoMode);
        if (videoModeValidation is not null) return videoModeValidation;

        var scenePlan = new System.Text.StringBuilder();
        scenePlan.AppendLine("REQUIRED SCENE PLAN — follow EXACTLY, one scene per entry:");
        foreach (var s in request.Outline)
            scenePlan.AppendLine($"  Scene {s.SceneNumber} → {s.Role}: {s.Description}");

        scenePlan.AppendLine($"TARGET SCENES: exactly {request.Outline.Count}");
        if (request.TargetDurationSecs > 0)
            scenePlan.AppendLine($"TARGET DURATION: {request.TargetDurationSecs} seconds total; keep narration concise enough to fit.");
        scenePlan.AppendLine($"VIDEO MODE: {normalizedVideoMode}");

        var context =
            $"═══ APPROVED CONTENT ═══\n{request.Content}\n═══ END ═══\n\n" +
            scenePlan.ToString();

        var result = await contentAgent.GenerateAsync(
            request.Topic,
            sceneCount:        request.Outline.Count,
            contentTone:       request.ContentTone,
            language:          request.Language,
            researchContext:   context,
            verifiedPayload:   null,
            imageModel:        request.ImageModel,
            targetDurationSecs: request.TargetDurationSecs);

        return Ok(new ContentOnlyGenerateResponse
        {
            Content            = result,
            ResearchUsed       = false,
            ResearchFactsFound = 0,
            ResearchSources    = [],
            ResearchContext    = string.Empty,
        });
    }

    [HttpPost("refine-scene")]
    public async Task<IActionResult> RefineScene([FromBody] RefineSceneRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.CurrentNarration) || string.IsNullOrWhiteSpace(request.UserMessage))
            return BadRequest(new { error = "current_narration and user_message are required." });

        var result = await sceneAgent.RefineSceneAsync(
            new SceneRefineSceneRequest(
                request.Topic,
                request.Role,
                request.CurrentNarration,
                request.UserMessage));

        return Ok(new RefineSceneResponse(result.Narration, result.VisualDescription));
    }

    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] ContentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic))
            return BadRequest(new { error = "Topic is required." });
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out _);
        if (videoModeValidation is not null) return videoModeValidation;

        var researchContext = string.IsNullOrWhiteSpace(request.CustomResearchContext)
            ? null
            : $"""
              ═══ IMAGE / RESEARCH CONTEXT (treat this as ground truth — script MUST be based on this) ═══
              {request.CustomResearchContext}
              ═══ END CONTEXT ═══
              """;

        var result = await contentAgent.GenerateAsync(
            request.Topic,
            sceneCount: request.SceneCount,
            contentTone: request.ContentTone,
            language: request.Language,
            researchContext: researchContext,
            verifiedPayload: null,
            imageModel: request.ImageModel);
        return Ok(result);
    }

    [HttpPost("generate-with-research")]
    public async Task<IActionResult> GenerateWithResearch([FromBody] ContentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic))
            return BadRequest(new { error = "Topic is required." });
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out _);
        if (videoModeValidation is not null) return videoModeValidation;

        var research = request.UseResearch
            ? await researchAgent.ResearchAsync(request.Topic)
            : ResearchResult.Empty;

        var mergedResearchContext = string.IsNullOrWhiteSpace(request.CustomResearchContext)
            ? research.Context
            : string.IsNullOrWhiteSpace(research.Context)
                ? request.CustomResearchContext
                : $"{request.CustomResearchContext}\n\n{research.Context}";

        var wrappedContext = string.IsNullOrWhiteSpace(mergedResearchContext)
            ? null
            : $"""
              ═══ IMAGE / RESEARCH CONTEXT (treat this as ground truth — script MUST be based on this) ═══
              {mergedResearchContext}
              ═══ END CONTEXT ═══
              """;

        var verifiedPayload = string.Equals(request.ContentTone, "news", StringComparison.OrdinalIgnoreCase)
            ? factExtractionAgent.Extract(request.Topic, wrappedContext).VerifiedPayload
            : null;

        var result = await contentAgent.GenerateAsync(
            request.Topic,
            sceneCount: request.SceneCount,
            contentTone: request.ContentTone,
            language: request.Language,
            researchContext: wrappedContext,
            verifiedPayload: verifiedPayload,
            imageModel: request.ImageModel);

        return Ok(new ContentOnlyGenerateResponse
        {
            Content = result,
            ResearchUsed = request.UseResearch && !string.IsNullOrWhiteSpace(research.Context),
            ResearchFactsFound = research.FactCount,
            ResearchSources = research.Sources,
            ResearchContext = mergedResearchContext ?? string.Empty
        });
    }

    /// <summary>
    /// Upload an image (diagram, slide, screenshot) → vision-analyzes it →
    /// generates a full video script grounded in the image content.
    /// </summary>
    [HttpPost("generate-from-image")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> GenerateFromImage(
        IFormFile image,
        [FromForm] int sceneCount = 8,
        [FromForm] string contentTone = "mentor",
        [FromForm] string language = "english",
        [FromForm] string imageModel = "studio-3d")
    {
        if (image is null || image.Length == 0)
            return BadRequest(new { error = "Image file is required." });

        var allowedTypes = new[] { "image/png", "image/jpeg", "image/webp", "image/gif" };
        if (!allowedTypes.Contains(image.ContentType, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "Unsupported image type. Use PNG, JPEG, WEBP, or GIF." });

        using var ms = new MemoryStream();
        await image.CopyToAsync(ms);
        var bytes = ms.ToArray();

        // Step 1: Vision-analyze the image to extract all text, steps, and diagram flow
        var analysis = await visionAiService.AnalyzeImageAsync(bytes, image.ContentType);

        // Step 2: Build a rich research context from the vision output
        var researchContext = $"""
            ═══ IMAGE / RESEARCH CONTEXT (treat this as ground truth — script MUST teach exactly this) ═══
            Title: {analysis.Title}
            Source: {analysis.Source ?? "Unknown"}
            Topic: {analysis.Topic}

            Summary:
            {analysis.Description}

            Key Concepts: {string.Join(", ", analysis.KeyConcepts)}

            Detailed Explanation (extracted directly from the image — use this as your primary source):
            {analysis.DetailedExplanation}
            ═══ END CONTEXT ═══
            """;

        // Step 3: Generate script grounded in the image context
        var result = await contentAgent.GenerateAsync(
            analysis.Topic,
            sceneCount: sceneCount,
            contentTone: contentTone,
            language: language,
            researchContext: researchContext,
            verifiedPayload: null,
            imageModel: imageModel);

        return Ok(new { analysis, script = result });
    }

    /// <summary>
    /// POST /api/content/validate-scenes
    /// Runs scene validation rules against the supplied ContentResponse.
    /// Returns the same warning structure produced by the pipeline after generation,
    /// allowing clients to re-validate scenes after manual edits without re-running
    /// the full pipeline.
    /// </summary>
    [HttpPost("validate-scenes")]
    public IActionResult ValidateScenes([FromBody] ContentResponse content)
    {
        if (content?.SceneBreakdown == null || content.SceneBreakdown.Count == 0)
            return BadRequest(new { error = "Content with at least one scene is required." });

        var warnings = sceneValidator.Validate(content);
        return Ok(new { warnings });
    }
}
