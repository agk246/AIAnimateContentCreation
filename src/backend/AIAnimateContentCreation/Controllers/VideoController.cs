using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Services;
using AIAnimateContentCreation.Services.Pipeline;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;

namespace AIAnimateContentCreation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class VideoController(
    VisionAiService visionAiService,
    ResearchAgentService researchAgent,
    ImageGenerationService imageService,
    VoiceNarrationService voiceService,
    VideoCreationService videoService,
    ImageSessionStore imageSessionStore,
    VideoPipelineOrchestrator pipeline,
    IWebHostEnvironment env,
    ILogger<VideoController> logger) : ControllerBase
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> AssembleLocks = new();
    private static readonly string[] AllowedImageTypes = ["image/png", "image/jpeg", "image/webp", "image/gif"];
    private static readonly string[] AllowedOutroLogoExtensions = [".png", ".jpg", ".jpeg", ".webp"];
    // ── Token budget helper ───────────────────────────────────────────────────
    /// <summary>Hard-cap a string to <paramref name="maxChars"/> characters.
    /// Appends "…[truncated]" when the text is actually cut.</summary>
    private static string Cap(string? text, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return text.Length <= maxChars ? text : text[..maxChars] + "…[truncated]";
    }

    // ── Step 1: Generate content + download assets ────────────────────────────


    // ── Step 1a: Analyze uploaded image → store analysis → return suggestions ──

    [HttpPost("analyze-image")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> AnalyzeImage(IFormFile image)
    {
        if (image is null || image.Length == 0)
            return BadRequest(new { error = "Image file is required." });

        var allowed = new[] { "image/png", "image/jpeg", "image/webp", "image/gif" };
        if (!allowed.Contains(image.ContentType, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "Unsupported image type. Use PNG, JPEG, WEBP, or GIF." });

        using var ms = new MemoryStream();
        await image.CopyToAsync(ms);
        var analysis = await visionAiService.AnalyzeImageAsync(ms.ToArray(), image.ContentType);

        var stepCount = analysis.KeyConcepts.Count;
        var suggestedScenes = Math.Clamp(stepCount + 2, 5, 18);
        var suggestedDuration = stepCount switch
        {
            <= 4 => 60,
            <= 7 => 120,
            _    => 180
        };

        var entry = new ImageSessionEntry
        {
            Analysis              = analysis,
            SuggestedSceneCount   = suggestedScenes,
            SuggestedDurationSecs = suggestedDuration,
            SuggestedTone         = analysis.SuggestedTone ?? "educational",
        };
        var imageSessionId = imageSessionStore.Save(entry);

        logger.LogInformation(
            "[AnalyzeImage] imageSessionId={Id} steps={Steps} scenes={Scenes} topic={Topic}",
            imageSessionId, stepCount, suggestedScenes, analysis.Topic);

        return Ok(new AnalyzeImageResponse
        {
            ImageSessionId        = imageSessionId,
            Analysis              = analysis,
            SuggestedSceneCount   = suggestedScenes,
            SuggestedDurationSecs = suggestedDuration,
            SuggestedTone         = entry.SuggestedTone,
        });
    }

    // ── Step 1b: User confirms options → generate video from stored analysis ──

    [HttpPost("prepare-from-image-session")]
    public async Task<IActionResult> PrepareFromImageSession([FromBody] PrepareFromImageSessionRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.ImageSessionId))
            return BadRequest(new { error = "image_session_id is required." });

        var entry = imageSessionStore.Get(req.ImageSessionId);
        if (entry is null)
            return NotFound(new { error = "Image session not found or expired. Please re-upload the image." });

        var analysis  = entry.Analysis;
        var stepList  = analysis.KeyConcepts;
        var stepCount = stepList.Count;

        var minimumArchitectureScenes = stepCount + 3; // Hook + Problem + each step + CTA; Overview is injected later
        var derivedScenes = req.SceneCount.HasValue && req.SceneCount.Value > 2
            ? Math.Max(req.SceneCount.Value, minimumArchitectureScenes)
            : Math.Clamp(minimumArchitectureScenes, 6, 20);

        var effectiveTopic = !string.IsNullOrWhiteSpace(req.UserInstruction)
            ? req.UserInstruction.Trim()
            : analysis.Topic;

        // Default: 4 min (240s). If user didn't specify (0), derive from scene count.
        var effectiveDuration = req.TargetDurationSecs > 0
            ? req.TargetDurationSecs
            : Math.Max(240, derivedScenes * 25);

        // ResearchAgent enrichment for extra narration grounding
        var research = await researchAgent.ResearchAsync(effectiveTopic);

        var userPrefix = !string.IsNullOrWhiteSpace(req.UserInstruction)
            ? $"USER INSTRUCTION (highest priority):\n{req.UserInstruction.Trim()}\n\n"
            : string.Empty;

        // Compact context — pipeline's ScenePlannerService owns structure.
        var mergedContext = userPrefix
            + "IMAGE ANALYSIS:\n"
            + $"Title: {analysis.Title}\n"
            + $"Topic: {analysis.Topic}\n"
            + $"Source: {analysis.Source ?? "Uploaded image"}\n\n"
            + $"Summary:\n{Cap(analysis.Description, 300)}\n\n"
            + "Key Concepts (cover these clearly, in this order, grouping related ones when that explains the system better):\n"
            + string.Join("\n", stepList.Select((s, i) => $"  {i + 1}. {s}"))
            + (string.IsNullOrWhiteSpace(research.Context) ? string.Empty
                : "\n\nADDITIONAL RESEARCH (enrich narration):\n" + Cap(research.Context, 600));

        var syntheticRequest = new ContentRequest(
            Topic:                 effectiveTopic,
            ImageModel:            req.ImageModel,
            Voice:                 req.Voice,
            SceneCount:            derivedScenes,
            ContentTone:           req.Tone,
            Language:              req.Language,
            VideoMode:             req.VideoMode,
            TargetDurationSecs:    effectiveDuration,
            UseResearch:           false,
            CustomResearchContext: mergedContext,
            NewsVisualStyle:       "editorial-realistic");

        var enrichedResearch = research with
        {
            Context   = mergedContext,
            FactCount = stepCount + research.FactCount,
            Sources   = new List<string> { analysis.Source ?? "Uploaded image" }.Concat(research.Sources).ToList(),
        };

        logger.LogInformation(
            "[PrepareFromImageSession] imageSessionId={Id} steps={Steps} scenes={Scenes} tone={Tone} lang={Lang} topic={Topic} durationSecs={Dur}",
            req.ImageSessionId, stepCount, derivedScenes, req.Tone, req.Language, effectiveTopic, effectiveDuration);

        return await PrepareInternalAsync(syntheticRequest, enrichedResearch);
    }
    [HttpPost("prepare")]
    public async Task<IActionResult> Prepare([FromBody] ContentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic))
            return BadRequest(new { error = "Topic is required." });

        var research = request.UseResearch
            ? await researchAgent.ResearchAsync(request.Topic)
            : ResearchResult.Empty;

        if (!string.IsNullOrWhiteSpace(request.CustomResearchContext))
            research = research with { Context = request.CustomResearchContext };

        return await PrepareInternalAsync(request, research);
    }

    /// <summary>
    /// Phase 1 of the two-step flow: generate script + scene plan with placeholder images.
    /// The client shows a review screen; the user can upload images before calling generate-assets.
    /// </summary>
    [HttpPost("prepare-script")]
    public async Task<IActionResult> PrepareScript([FromBody] ContentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Topic))
            return BadRequest(new { error = "Topic is required." });

        var research = request.UseResearch
            ? await researchAgent.ResearchAsync(request.Topic)
            : ResearchResult.Empty;

        if (!string.IsNullOrWhiteSpace(request.CustomResearchContext))
            research = research with { Context = request.CustomResearchContext };

        return await PrepareInternalAsync(request, research, referenceImagePath: null, scriptOnly: true);
    }

    /// <summary>
    /// Creates a script-only session from an existing <see cref="ContentResponse"/> —
    /// no LLM call. Used by the outline flow after <c>generate-from-outline</c> returns exact scenes.
    /// Each scene gets a placeholder image; the client then calls generate-assets to produce real images.
    /// </summary>
    [HttpPost("prepare-from-content")]
    public async Task<IActionResult> PrepareFromContent([FromBody] PrepareFromContentRequest request)
    {
        var scenes = request.Content?.SceneBreakdown;
        if (scenes == null || scenes.Count == 0)
            return BadRequest(new { error = "Content with at least one scene is required." });

        var sessionId  = Guid.NewGuid().ToString("N")[..8];
        var sessionDir = Path.Combine(env.WebRootPath, "generated", sessionId);
        Directory.CreateDirectory(Path.Combine(sessionDir, "images"));
        Directory.CreateDirectory(Path.Combine(sessionDir, "audio"));
        Directory.CreateDirectory(Path.Combine(sessionDir, "logos"));

        var sessionScenes = new SessionSceneData[scenes.Count];
        var previews      = new ScenePreviewData[scenes.Count];

        for (var i = 0; i < scenes.Count; i++)
        {
            var scene     = scenes[i];
            var imagePath = Path.Combine(sessionDir, "images", $"scene_{i + 1}.png");
            var audioPath = Path.Combine(sessionDir, "audio",  $"scene_{i + 1}.mp3");

            await videoService.CreatePlaceholderImageAsync(imagePath, i);

            sessionScenes[i] = new SessionSceneData
            {
                SceneIndex       = i,
                Role             = scene.Role,
                Narration        = scene.Narration,
                StockSearchQuery = scene.StockSearchQuery,
                AiImagePrompt    = scene.AiImagePrompt ?? string.Empty,
                ImageModel       = "placeholder",
                SourcePath       = imagePath,
                AudioPath        = audioPath,
                Language         = request.Language,
                IsHook           = i == 0,
                SceneDisplayText = scene.SceneDisplayText,
            };

            previews[i] = new ScenePreviewData
            {
                SceneIndex       = i,
                Role             = scene.Role,
                Narration        = scene.Narration,
                ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                ImageModel       = "placeholder",
                SceneDisplayText = scene.SceneDisplayText,
            };
        }

        var session = new SessionData
        {
            SessionId           = sessionId,
            Voice               = request.Voice,
            Language            = request.Language,
            VideoMode           = request.VideoMode,
            RequestedImageModel = request.ImageModel,
            ContentTone         = request.ContentTone,
            SourceNewsUrl       = request.SourceNewsUrl,
            NewsVisualStyle     = request.NewsVisualStyle,
            WordsPerScene       = 22,
            ViralHook           = request.Content.ViralHook,
            Scenes              = [.. sessionScenes],
            Content             = request.Content,
            ResearchContext     = string.Empty,
            ResearchSources     = [],
            ResearchFactsFound  = 0,
            ResearchUrls        = [],
        };

        await SaveSessionAsync(sessionDir, session);
        try
        {
            var existingVideo = Path.Combine(sessionDir, "video.mp4");
            if (System.IO.File.Exists(existingVideo))
                System.IO.File.Delete(existingVideo);
        }
        catch { }

        return Ok(new PrepareResponse
        {
            SessionId          = sessionId,
            Scenes             = [.. previews],
            Content            = request.Content,
            ResearchUsed       = false,
            ResearchFactsFound = 0,
            ResearchSources    = [],
            ResearchContext    = string.Empty,
        });
    }

    /// <summary>
    /// Phase 2 of the two-step flow: generate AI images + audio for scenes that
    /// don't already have a user-uploaded image, then apply the brand card.
    /// </summary>
    [HttpPost("generate-assets")]
    public async Task<IActionResult> GenerateAssets([FromBody] GenerateAssetsRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId))
            return BadRequest(new { error = "session_id is required." });

        var sessionDir = Path.Combine(env.WebRootPath, "generated", request.SessionId);
        var session    = await LoadSessionAsync(sessionDir);
        if (session == null) return NotFound(new { error = "Session not found." });

        var orderedScenes = session.Scenes.OrderBy(s => s.SceneIndex).ToList();
        var previews      = new ScenePreviewData[orderedScenes.Count];
        var sem           = new SemaphoreSlim(2, 2);

        var assetVersion = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var tasks = orderedScenes.Select(async (s, idx) =>
        {
            await sem.WaitAsync();
            try
            {
                var imagePath = Path.Combine(sessionDir, "images", $"scene_{s.SceneIndex + 1}.png");
                var audioPath = Path.Combine(sessionDir, "audio",  $"scene_{s.SceneIndex + 1}.mp3");

                // ── Image (skip if user already uploaded) ────────────────────────
                if (!s.HasUserUpload)
                {
                    var assetModel = GetAssetModel(s.Role, session.ContentTone, idx, orderedScenes.Count, session.NewsVisualStyle);
                    var query = assetModel.Equals("pexels-video", StringComparison.OrdinalIgnoreCase)
                        ? BuildDiversifiedStockQuery(s.Role, s.StockSearchQuery ?? s.AiImagePrompt)
                        : (!string.IsNullOrWhiteSpace(s.AiImagePrompt) ? s.AiImagePrompt : s.StockSearchQuery);

                    var newSource = await FetchAssetWithFallback(query, imagePath, assetModel, s.SceneIndex, false);
                    s.SourcePath  = newSource;
                    s.ImageModel  = assetModel;

                    if (newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                    {
                        try { await videoService.ExtractThumbnailAsync(newSource, imagePath); }
                        catch { await videoService.CreatePlaceholderImageAsync(imagePath, s.SceneIndex % 5); }
                    }
                    else if (!System.IO.File.Exists(imagePath) && System.IO.File.Exists(newSource))
                    {
                        try { System.IO.File.Copy(newSource, imagePath, overwrite: true); } catch { }
                    }

                }

                // ── Audio (always) ────────────────────────────────────────────────
                await GenerateAudioWithFallback(s.Narration, audioPath, session.Voice, s.Language, s.SceneIndex);
                s.AudioPath = audioPath;

                // Cache-buster forces browser to reload — placeholder and AI image share the same path
                previews[idx] = new ScenePreviewData
                {
                    SceneIndex       = s.SceneIndex,
                    Role             = s.Role,
                    Narration        = s.Narration,
                    ImageUrl         = $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.png?v={assetVersion}",
                    HasDiagram       = s.HasDiagram,
                    IsReferenceImage = false,
                    ImageModel       = s.ImageModel,
                    SceneDisplayText = s.SceneDisplayText,
                };
            }
            finally { sem.Release(); }
        });

        await Task.WhenAll(tasks);

        // Brand card on last scene
        var lastScene = orderedScenes.LastOrDefault();
        if (lastScene != null)
        {
            var brandLogo = PickRandomBrandLogo();
            if (brandLogo != null)
            {
                var lastImagePath = Path.Combine(sessionDir, "images", $"scene_{lastScene.SceneIndex + 1}.png");
                await videoService.CreateBrandCardAsync(lastImagePath, brandLogo);
                lastScene.BrandLogoPath = brandLogo;
                lastScene.SourcePath    = lastImagePath;
                var lastIdx = previews.Length - 1;
                if (previews[lastIdx] != null)
                    previews[lastIdx].ImageUrl = $"/generated/{request.SessionId}/images/scene_{lastScene.SceneIndex + 1}.png?v={assetVersion}";
            }
        }

        await SaveSessionAsync(sessionDir, session);

        return Ok(new PrepareResponse
        {
            SessionId          = request.SessionId,
            Scenes             = [.. previews.OrderBy(p => p.SceneIndex)],
            Content            = session.Content,
            ResearchUsed       = session.ResearchFactsFound > 0,
            ResearchFactsFound = session.ResearchFactsFound,
            ResearchSources    = session.ResearchSources,
            ResearchContext    = session.ResearchContext,
            ResearchUrls       = session.ResearchUrls,
        });
    }

    [HttpPost("generate-reference-image")]
    public async Task<IActionResult> GenerateReferenceImage([FromBody] GenerateReferenceImageRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
            return BadRequest(new { error = "Prompt is required." });

        var dir = Path.Combine(env.WebRootPath, "generated", "_reference-images");
        Directory.CreateDirectory(dir);

        var referenceImageId = Guid.NewGuid().ToString("N")[..12];
        var outputPath = Path.Combine(dir, $"{referenceImageId}.png");

        await imageService.GenerateAndSaveAsync(request.Prompt.Trim(), outputPath, "cinematic");

        return Ok(new ReferenceImageResponse
        {
            ReferenceImageId = referenceImageId,
            ImageUrl = $"/generated/_reference-images/{referenceImageId}.png"
        });
    }

    [HttpPost("prepare-from-reference-image")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> PrepareFromReferenceImage(
        [FromForm] string? topic,
        [FromForm] string contentText,
        [FromForm] string? referenceImageId,
        [FromForm] IFormFile? referenceImage,
        [FromForm] string voice = "echo",
        [FromForm] string language = "english",
        [FromForm] string imageModel = "cinematic",
        [FromForm] string contentTone = "educational",
        [FromForm] string videoMode = "full_explainer",
        [FromForm] int targetDurationSecs = 0,
        [FromForm] int sceneCount = 0,
        [FromForm] bool useResearch = false,
        [FromForm] bool explainContent = false)
    {
        if (string.IsNullOrWhiteSpace(contentText))
            return BadRequest(new { error = "Content text is required." });

        var dir = Path.Combine(env.WebRootPath, "generated", "_reference-images");
        Directory.CreateDirectory(dir);

        string? referenceImagePath = null;

        if (referenceImage is not null && referenceImage.Length > 0)
        {
            if (!AllowedImageTypes.Contains(referenceImage.ContentType, StringComparer.OrdinalIgnoreCase))
                return BadRequest(new { error = "Unsupported image type. Use PNG, JPEG, WEBP, or GIF." });

            var ext = Path.GetExtension(referenceImage.FileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            var tempId = Guid.NewGuid().ToString("N")[..12];
            referenceImagePath = Path.Combine(dir, $"{tempId}{ext}");
            await using var fs = System.IO.File.Create(referenceImagePath);
            await referenceImage.CopyToAsync(fs);
        }
        else if (!string.IsNullOrWhiteSpace(referenceImageId))
        {
            referenceImagePath = Directory
                .EnumerateFiles(dir, $"{referenceImageId}.*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault();

            if (referenceImagePath is null)
                return NotFound(new { error = "Reference image not found. Please generate or upload it again." });
        }

        if (referenceImagePath is null)
            return BadRequest(new { error = "A reference image is required." });

        // Analyze the reference image and generate a contextual analogy
        var imgExt   = Path.GetExtension(referenceImagePath).ToLowerInvariant();
        var mimeType = imgExt switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp"           => "image/webp",
            ".gif"            => "image/gif",
            _                 => "image/png"
        };
        var imageBytes       = await System.IO.File.ReadAllBytesAsync(referenceImagePath);
        var imageAnalysis    = await visionAiService.AnalyzeImageAsync(imageBytes, mimeType);
        var imageAnalogy     = await visionAiService.GenerateAnalogyAsync(imageAnalysis, contentText);
        var imageExplanation = explainContent
            ? await visionAiService.ExplainContentAsync(imageAnalysis, contentText)
            : string.Empty;

        var effectiveTopic = !string.IsNullOrWhiteSpace(topic)
            ? topic.Trim()
            : string.Join(" ", contentText
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Take(10) ?? []);

        if (string.IsNullOrWhiteSpace(effectiveTopic))
            effectiveTopic = "Reference image explainer";

        var mergedContext =
            "PRIMARY CONTENT SOURCE (highest priority — build narration and scene ideas from this text):\n" +
            Cap(contentText.Trim(), 12000) +
            "\n\nVISUAL REFERENCE:\nA user-provided reference image is available. Use it as the opening visual anchor and keep later visuals aligned to the same topic and style. The text remains the source of truth for explanation.\n" +
            (string.IsNullOrWhiteSpace(imageExplanation) ? "" :
            $"\nCONTENT EXPLANATION (weave this naturally into the narration to help viewers understand the topic — do not announce it as a separate section):\n{imageExplanation}\n") +
            (string.IsNullOrWhiteSpace(imageAnalogy) ? "" :
            $"\nREAL-WORLD ANALOGY (weave this naturally into the narration — do not announce it as a separate section):\n{imageAnalogy}\n");

        var research = useResearch
            ? await researchAgent.ResearchAsync(effectiveTopic)
            : ResearchResult.Empty;

        if (!string.IsNullOrWhiteSpace(research.Context))
            mergedContext += "\nADDITIONAL RESEARCH:\n" + Cap(research.Context, 2000);

        research = research with { Context = mergedContext };

        var request = new ContentRequest(
            Topic: effectiveTopic,
            ImageModel: imageModel,
            Voice: voice,
            SceneCount: sceneCount,
            ContentTone: contentTone,
            Language: language,
            VideoMode: videoMode,
            TargetDurationSecs: targetDurationSecs,
            UseResearch: false,
            CustomResearchContext: mergedContext,
            NewsVisualStyle: string.Equals(contentTone, "news", StringComparison.OrdinalIgnoreCase)
                ? "editorial-realistic"
                : "");

        return await PrepareInternalAsync(request, research, referenceImagePath: referenceImagePath);
    }

    // Shared pipeline used by Prepare and PrepareFromImageSession
    private async Task<IActionResult> PrepareInternalAsync(
        ContentRequest request,
        ResearchResult research,
        string? referenceImagePath = null,
        bool scriptOnly = false)
    {
        var sessionId  = Guid.NewGuid().ToString("N")[..8];
        var sessionDir = Path.Combine(env.WebRootPath, "generated", sessionId);
        Directory.CreateDirectory(Path.Combine(sessionDir, "images"));
        Directory.CreateDirectory(Path.Combine(sessionDir, "audio"));
        Directory.CreateDirectory(Path.Combine(sessionDir, "logos"));

        logger.LogInformation(
            "[PrepareInternal] sessionId={SessionId} topic={Topic} tone={Tone} scenes={Scenes} contextLen={CtxLen}",
            sessionId, request.Topic, request.ContentTone, request.SceneCount,
            research.Context?.Length ?? 0);

        // ── Enterprise pipeline ───────────────────────────────────────────────
        var pipelineCtx = await pipeline.RunAsync(request, research, SceneContinuityContext.Empty);
        var content     = pipelineCtx.FinalContent
            ?? throw new InvalidOperationException("Pipeline produced no content.");

        var validationWarnings = pipelineCtx.ValidationWarnings;
        if (validationWarnings.Count > 0)
            logger.LogWarning(
                "[PrepareInternal] {Count} validation warning(s) for sessionId={SessionId}",
                validationWarnings.Count, sessionId);

        // 150 wpm — natural spoken English pace; 160 for other languages (slightly faster TTS)
        var wordsPerMinute = request.Language.Equals("english", StringComparison.OrdinalIgnoreCase) ? 150 : 160;

        var requestedSecs = request.TargetDurationSecs > 0 ? request.TargetDurationSecs : 240;
        var baseSceneCount = content.SceneBreakdown.Count;
        var effectiveSecs  = Math.Max(requestedSecs, baseSceneCount * 20);
        var secsPerScene   = effectiveSecs / Math.Max(1, baseSceneCount);
        var wordsPerScene  = (int)(secsPerScene / 60.0 * wordsPerMinute);

        // Remove duplicates before expansion so repeated beats are not rendered twice.
        var dedupedSceneBreakdown = RemoveDuplicateScenes(content.SceneBreakdown);
        if (dedupedSceneBreakdown.Count != content.SceneBreakdown.Count)
        {
            logger.LogInformation(
                "[PrepareInternal] removed {Removed} duplicate scene(s) before rendering",
                content.SceneBreakdown.Count - dedupedSceneBreakdown.Count);
            content.SceneBreakdown = dedupedSceneBreakdown;
        }

        // Auto-expand: split any scene whose narration is >1.5× the per-scene word budget
        // into two sub-scenes so no content is dropped.
        var scenes = ExpandLongScenes(content.SceneBreakdown, wordsPerScene);
        var sceneCount = scenes.Count;

        var sessionScenes  = new SessionSceneData[sceneCount];
        var previews       = new ScenePreviewData[sceneCount];

        var sceneTasks = scenes.Select(async (scene, i) =>
        {
            var assetModel = GetAssetModel(scene.Role, request.ContentTone, i, sceneCount, request.NewsVisualStyle);
            var imagePath  = Path.Combine(sessionDir, "images", $"scene_{i + 1}.png");
            var audioPath  = Path.Combine(sessionDir, "audio",  $"scene_{i + 1}.mp3");

            var isAiGenerated = assetModel is "studio-3d" or "cinematic" or "cinematic-fast";
            var query = assetModel.Equals("pexels-video", StringComparison.OrdinalIgnoreCase)
                ? BuildDiversifiedStockQuery(scene.Role, scene.StockSearchQuery ?? scene.AiImagePrompt)
                : isAiGenerated
                ? (string.IsNullOrWhiteSpace(scene.AiImagePrompt) ? scene.StockSearchQuery : scene.AiImagePrompt)
                : BuildDiversifiedStockQuery(scene.Role, scene.StockSearchQuery ?? scene.AiImagePrompt);

            // ── SCRIPT-ONLY MODE: placeholder image, skip all API calls ─────────
            if (scriptOnly)
            {
                var nr = scene.Narration;
                await videoService.CreatePlaceholderImageAsync(imagePath, i);

                sessionScenes[i] = new SessionSceneData
                {
                    SceneIndex       = i,
                    Role             = scene.Role,
                    Narration        = nr,
                    StockSearchQuery = query,
                    AiImagePrompt    = scene.AiImagePrompt ?? string.Empty,
                    ImageModel       = "placeholder",
                    SourcePath       = imagePath,
                    AudioPath        = Path.Combine(sessionDir, "audio", $"scene_{i + 1}.mp3"),
                    Language         = request.Language,
                    IsHook           = i == 0,
                    SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                };

                previews[i] = new ScenePreviewData
                {
                    SceneIndex       = i,
                    Role             = scene.Role,
                    Narration        = nr,
                    ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                    ImageModel       = "placeholder",
                    SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                };
                return;
            }

            var shouldReuseReferenceImage =
                !string.IsNullOrWhiteSpace(referenceImagePath)
                && System.IO.File.Exists(referenceImagePath)
                && i == 0;

            // For news content with a source URL, use the article's OG image for the Hook scene.
            // This gives viewers a real editorial photo tied to the actual news event.
            if (i == 0
                && !string.IsNullOrWhiteSpace(request.SourceNewsUrl)
                && string.Equals(request.ContentTone, "news", StringComparison.OrdinalIgnoreCase))
            {
                var ogFetched = await researchAgent.FetchOgImageAsync(request.SourceNewsUrl, imagePath);
                if (ogFetched)
                {
                    var narrationOg = scene.Narration;
                    await GenerateAudioWithFallback(narrationOg, audioPath, request.Voice, request.Language, i);
                    sessionScenes[i] = new SessionSceneData
                    {
                        SceneIndex       = i,
                        Role             = scene.Role,
                        Narration        = narrationOg,
                        StockSearchQuery = query,
                        AiImagePrompt    = scene.AiImagePrompt ?? string.Empty,
                        ImageModel       = "og-image",
                        SourcePath       = imagePath,
                        AudioPath        = audioPath,
                        Language         = request.Language,
                        IsHook           = true,
                        SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                    };
                    previews[i] = new ScenePreviewData
                    {
                        SceneIndex       = i,
                        Role             = scene.Role,
                        Narration        = narrationOg,
                        ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                        ImageModel       = "og-image",
                        SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                    };
                    return;
                }
            }

            Task<string> assetTask;
            if (shouldReuseReferenceImage)
            {
                try
                {
                    System.IO.File.Copy(referenceImagePath!, imagePath, overwrite: true);
                    assetTask = Task.FromResult(imagePath);
                }
                catch
                {
                    assetTask = FetchAssetWithFallback(query, imagePath, assetModel, i);
                }
            }
            else
            {
                assetTask = FetchAssetWithFallback(query, imagePath, assetModel, i);
            }

            var narration  = scene.Narration;
            var audioTask  = GenerateAudioWithFallback(narration, audioPath, request.Voice, request.Language, i);

            await Task.WhenAll(assetTask, audioTask);
            var sourcePath = await assetTask;

            if (sourcePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                try { await videoService.ExtractThumbnailAsync(sourcePath, imagePath); }
                catch
                {
                    // Thumbnail extraction failed — coloured placeholder so review grid is never dark
                    try { await videoService.CreatePlaceholderImageAsync(imagePath, i); }
                    catch { /* truly optional */ }
                }
            }

            // Non-video source saved to a different path (e.g. .jpg) — copy to the .png slot
            if (!sourcePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
                && !System.IO.File.Exists(imagePath)
                && System.IO.File.Exists(sourcePath))
            {
                try { System.IO.File.Copy(sourcePath, imagePath, overwrite: true); }
                catch { /* optional */ }
            }

            sessionScenes[i] = new SessionSceneData
            {
                SceneIndex       = i,
                Role             = scene.Role,
                Narration        = narration,
                StockSearchQuery = query,
                AiImagePrompt    = scene.AiImagePrompt,
                ImageModel       = shouldReuseReferenceImage ? "reference-image" : assetModel,
                SourcePath       = sourcePath,
                AudioPath        = audioPath,
                Language         = request.Language,
                IsHook           = i == 0,
                HasDiagram       = false,
                SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
            };

            previews[i] = new ScenePreviewData
            {
                SceneIndex       = i,
                Role             = scene.Role,
                Narration        = narration,
                ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                HasDiagram       = false,
                IsReferenceImage = shouldReuseReferenceImage,
                ImageModel       = shouldReuseReferenceImage ? "reference-image" : assetModel,
                SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
            };
        });

        await Task.WhenAll(sceneTasks);

        // Brand card only in full-prepare mode — GenerateAssets applies it after images are ready
        if (!scriptOnly)
        {
            var lastScene = sessionScenes.LastOrDefault();
            if (lastScene != null)
            {
                var brandLogo = PickRandomBrandLogo();
                if (brandLogo != null)
                {
                    var lastImagePath = Path.Combine(sessionDir, "images", $"scene_{lastScene.SceneIndex + 1}.png");
                    await videoService.CreateBrandCardAsync(lastImagePath, brandLogo);
                    lastScene.BrandLogoPath = brandLogo;
                    lastScene.SourcePath   = lastImagePath;
                    logger.LogInformation("[BrandCard] Applied logo {Logo} as last scene {Index}",
                        Path.GetFileName(brandLogo), lastScene.SceneIndex);
                }
            }
        }

        var session = new SessionData
        {
            SessionId     = sessionId,
            Voice         = request.Voice,
            Language      = request.Language,
            VideoMode     = request.VideoMode,
            RequestedImageModel = request.ImageModel,
            ContentTone         = request.ContentTone,
            SourceNewsUrl       = request.SourceNewsUrl,
            NewsVisualStyle     = request.NewsVisualStyle,
            WordsPerScene = wordsPerScene,
            ViralHook     = content.ViralHook,
            Scenes        = [.. sessionScenes],
            Content       = content,
            ResearchContext      = research.Context ?? string.Empty,
            ResearchSources      = research.Sources,
            ResearchFactsFound   = research.FactCount,
            ResearchUrls         = research.Urls,
            PipelineLog          = [.. pipelineCtx.StageLog],
        };

        await SaveSessionAsync(sessionDir, session);

        return Ok(new PrepareResponse
        {
            SessionId            = sessionId,
            Scenes               = [.. previews],
            Content              = content,
            ValidationWarnings   = validationWarnings,
            SceneAccuracyChecks  = pipelineCtx.SceneAccuracyChecks,
            QualityScore         = pipelineCtx.Quality?.OverallScore,
            QualityPassed        = pipelineCtx.Quality?.PassesThreshold,
            PipelineLog          = pipelineCtx.StageLog,
            ResearchUsed         = request.UseResearch && research.FactCount > 0,
            ResearchFactsFound   = research.FactCount,
            ResearchSources      = research.Sources,
            ResearchContext      = research.Context ?? string.Empty,
            ResearchUrls         = research.Urls,
        });
    }

    // Step 1b: Upload image -> analyze -> full video pipeline
    [HttpPost("prepare-from-image")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> PrepareFromImage(
        IFormFile image,
        [FromForm] string voice = "echo",
        [FromForm] string language = "english",
        [FromForm] string imageModel = "studio-3d",
        [FromForm] string contentTone = "mentor",
        [FromForm] int targetDurationSecs = 0,
        [FromForm] int sceneCount = 0,
        [FromForm] string? userInstruction = null)
    {
        if (image is null || image.Length == 0)
            return BadRequest(new { error = "Image file is required." });

        var allowedTypes = new[] { "image/png", "image/jpeg", "image/webp", "image/gif" };
        if (!allowedTypes.Contains(image.ContentType, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "Unsupported image type. Use PNG, JPEG, WEBP, or GIF." });

        using var ms = new MemoryStream();
        await image.CopyToAsync(ms);
        var analysis = await visionAiService.AnalyzeImageAsync(ms.ToArray(), image.ContentType);

        // User instruction overrides the AI-generated topic and becomes the primary directive
        var effectiveTopic = !string.IsNullOrWhiteSpace(userInstruction)
            ? userInstruction.Trim()
            : analysis.Topic;

        var stepList  = analysis.KeyConcepts;
        var stepCount = stepList.Count > 0 ? stepList.Count : (sceneCount > 0 ? sceneCount : 8);
        // Hook + one scene per step + CTA — no hard cap so complex topics get full coverage
        var minimumArchitectureScenes = stepCount + 3; // Hook + Problem + each step + CTA; Overview is injected later
        var derivedScenes = sceneCount > 0 ? Math.Max(sceneCount, minimumArchitectureScenes) : Math.Clamp(minimumArchitectureScenes, 6, 20);

        // Default: 4 min (240s). If user didn't specify, derive from scene count (25s/scene, min 240s)
        var effectiveDuration = targetDurationSecs > 0
            ? targetDurationSecs
            : Math.Max(240, derivedScenes * 25);

        // If the user gave an explicit instruction, put it first so GPT cannot miss it
        var userInstructionPrefix = !string.IsNullOrWhiteSpace(userInstruction)
            ? $"USER INSTRUCTION (highest priority — shape the entire video around this):\n{userInstruction.Trim()}\n\n"
            : string.Empty;

        // Clean, compact context — pipeline stages read up to 600 chars of this for narration grounding.
        // No manual scene plan here: the pipeline's ScenePlannerService owns scene structure.
        var researchContext = userInstructionPrefix +
            "IMAGE ANALYSIS:\n" +
            "Title: "  + analysis.Title + "\n" +
            "Topic: "  + analysis.Topic + "\n" +
            "Source: " + (analysis.Source ?? "Uploaded image") + "\n\n" +
            "Summary:\n" + Cap(analysis.Description, 300) + "\n\n" +
            "Key Concepts (teach each one in its own scene, in this order):\n" +
            string.Join("\n", stepList.Select((c, i) => $"  {i + 1}. {c}"));

        var resolvedTone = (!string.IsNullOrWhiteSpace(analysis.SuggestedTone)
                            && contentTone.Equals("mentor", StringComparison.OrdinalIgnoreCase))
            ? analysis.SuggestedTone : contentTone;

        var syntheticRequest = new ContentRequest(
            Topic:                effectiveTopic,
            ImageModel:           imageModel,
            Voice:                voice,
            SceneCount:           derivedScenes,
            ContentTone:          resolvedTone,
            Language:             language,
            TargetDurationSecs:   effectiveDuration,
            UseResearch:          false,
            CustomResearchContext: researchContext,
            NewsVisualStyle: string.Equals(resolvedTone, "news", StringComparison.OrdinalIgnoreCase)
                ? "editorial-realistic"
                : "");

        var research = new ResearchResult(
            Context:   researchContext,
            FactCount: analysis.KeyConcepts.Count,
            Sources:   [analysis.Source ?? "Uploaded image"],
            Urls:      []);

        return await PrepareInternalAsync(syntheticRequest, research);
    }
    [HttpPost("regenerate-image")]
    public async Task<IActionResult> RegenerateImage([FromBody] RegenerateImageRequest request)
    {
        var sessionDir = Path.Combine(env.WebRootPath, "generated", request.SessionId);
        var session    = await LoadSessionAsync(sessionDir);
        if (session == null) return NotFound(new { error = "Session not found." });

        var s = session.Scenes.FirstOrDefault(x => x.SceneIndex == request.SceneIndex);
        if (s == null) return NotFound(new { error = "Scene not found." });

        s.RegenerationCount++;

        var imagePath = Path.Combine(sessionDir, "images", $"scene_{s.SceneIndex + 1}.png");

        // Use a unique cache variant so we always get a fresh image
        var cacheVariant = s.SceneIndex * 100 + s.RegenerationCount;
        var regenerateModel = ResolveRegenerationModel(session, s);
        var newSource = await FetchAssetWithFallback(
            !string.IsNullOrWhiteSpace(s.AiImagePrompt) ? s.AiImagePrompt : s.StockSearchQuery,
            imagePath, regenerateModel, cacheVariant, false);

        // If the scene was a placeholder, record the real model so future regenerations work
        if (string.Equals(s.ImageModel, "placeholder", StringComparison.OrdinalIgnoreCase))
            s.ImageModel = regenerateModel;

        if (newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            try { await videoService.ExtractThumbnailAsync(newSource, imagePath); }
            catch { /* optional */ }
        }

        // Ensure imagePath exists (non-video source may have saved to a different extension)
        if (!newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
            && !System.IO.File.Exists(imagePath)
            && System.IO.File.Exists(newSource))
        {
            try { System.IO.File.Copy(newSource, imagePath, overwrite: true); }
            catch { /* optional */ }
        }

        s.SourcePath = newSource;
        await SaveSessionAsync(sessionDir, session);

        return Ok(new RegenerateImageResponse
        {
            ImageUrl = $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.png?v={s.RegenerationCount}"
        });
    }

    // ── Step 3: Encode clips + assemble final video ───────────────────────────

    [HttpPost("assemble")]
    public async Task<IActionResult> Assemble([FromBody] AssembleRequest request)
    {
        var sessionLock = AssembleLocks.GetOrAdd(request.SessionId, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync();
        try
        {
        var sessionDir = Path.Combine(env.WebRootPath, "generated", request.SessionId);
        var session    = await LoadSessionAsync(sessionDir);
        if (session == null) return NotFound(new { error = "Session not found." });
        var videoPath = Path.Combine(sessionDir, "video.mp4");

        // Force re-assembly: delete the existing video so the idempotency guard below is skipped.
        if (request.Force && System.IO.File.Exists(videoPath))
        {
            try { System.IO.File.Delete(videoPath); }
            catch (Exception ex)
            {
                logger.LogWarning("[Assemble] Could not delete existing video for force re-assembly: {Msg}", ex.Message);
            }
        }

        // Idempotency guard: reuse only when video is not stale.
        if (System.IO.File.Exists(videoPath) && !IsAssembledVideoStale(sessionDir, session, videoPath))
        {
            var sceneImageUrlsExisting = session.Scenes
                .OrderBy(s => s.SceneIndex)
                .Select(s => $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.png")
                .ToList();

            logger.LogInformation("[Assemble] Reusing existing video for sessionId={SessionId}", request.SessionId);
            return Ok(new VideoResponse
            {
                VideoUrl = $"/generated/{request.SessionId}/video.mp4",
                SceneImageUrls = sceneImageUrlsExisting,
                Content = session.Content,
            });
        }

        var scenesToAssemble = request.KeepSceneIndices is { Count: > 0 }
            ? session.Scenes.Where(s => request.KeepSceneIndices.Contains(s.SceneIndex))
            : session.Scenes;

        // Safety net: script-only sessions have no audio yet — generate it now
        var missingSoundScenes = scenesToAssemble.Where(s => !System.IO.File.Exists(s.AudioPath)).ToList();
        if (missingSoundScenes.Count > 0)
        {
            logger.LogWarning("[Assemble] {Count} scene(s) missing audio — generating before assembly.", missingSoundScenes.Count);
            var audioSem = new SemaphoreSlim(2, 2);
            await Task.WhenAll(missingSoundScenes.Select(async s =>
            {
                await audioSem.WaitAsync();
                try { await GenerateAudioWithFallback(s.Narration, s.AudioPath, session.Voice, s.Language, s.SceneIndex); }
                finally { audioSem.Release(); }
            }));
        }

        // Also ensure every scene image exists (replace missing with a coloured placeholder)
        foreach (var s in scenesToAssemble)
        {
            if (!System.IO.File.Exists(s.SourcePath))
            {
                logger.LogWarning("[Assemble] Missing image for scene {Index}, creating placeholder.", s.SceneIndex);
                try { await videoService.CreatePlaceholderImageAsync(s.SourcePath, s.SceneIndex % 5); } catch { }
            }
        }

        var clips = scenesToAssemble
            .OrderBy(s => s.SceneIndex)
            .Select(s =>
            {
                // Prefer a generated per-scene motion clip when available (scene_N.mp4),
                // otherwise fall back to the scene image.
                var sceneVideoPath = Path.Combine(sessionDir, "images", $"scene_{s.SceneIndex + 1}.mp4");
                var sourcePath = System.IO.File.Exists(sceneVideoPath) ? sceneVideoPath : s.SourcePath;

                return new SceneClipData(
                    SourcePath: sourcePath,
                    AudioPath: s.AudioPath,
                    SubtitleText: ResolveSubtitleText(s),
                    HookText: s.IsHook ? session.ViralHook : "",
                    Language: s.Language,
                    IsDiagram: s.HasDiagram,
                    PreserveFrame: s.HasDiagram
                        || string.Equals(s.ImageModel, "reference-image", StringComparison.OrdinalIgnoreCase));
            })
            .ToList();

        await videoService.CreateAsync(clips, videoPath, session.VideoMode);

        var sceneImageUrls = session.Scenes
            .OrderBy(s => s.SceneIndex)
            .Select(s => $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.png")
            .ToList();

        return Ok(new VideoResponse
        {
            VideoUrl      = $"/generated/{request.SessionId}/video.mp4",
            SceneImageUrls = sceneImageUrls,
            Content       = session.Content,
        });
        }
        finally
        {
            sessionLock.Release();
        }
    }

    // ── Session persistence ───────────────────────────────────────────────────

    private static readonly JsonSerializerOptions JsonOpts =
        new() { WriteIndented = false, PropertyNameCaseInsensitive = true };

    private static async Task SaveSessionAsync(string sessionDir, SessionData session)
    {
        var path = Path.Combine(sessionDir, "session.json");
        await System.IO.File.WriteAllTextAsync(path, JsonSerializer.Serialize(session, JsonOpts));
    }

    private static async Task<SessionData?> LoadSessionAsync(string sessionDir)
    {
        var path = Path.Combine(sessionDir, "session.json");
        if (!System.IO.File.Exists(path)) return null;
        return JsonSerializer.Deserialize<SessionData>(await System.IO.File.ReadAllTextAsync(path), JsonOpts);
    }

    // ── Upload a custom image for one scene ───────────────────────────────────

    [HttpPost("upload-image")]
    [RequestSizeLimit(50 * 1024 * 1024)]  // 50 MB
    public async Task<IActionResult> UploadImage(
        [FromForm] string sessionId,
        [FromForm] int sceneIndex,
        IFormFile file)
    {
        if (file.Length == 0) return BadRequest(new { error = "Empty file." });

        var sessionDir = Path.Combine(env.WebRootPath, "generated", sessionId);
        var session    = await LoadSessionAsync(sessionDir);
        if (session == null) return NotFound(new { error = "Session not found." });

        var scene = session.Scenes.FirstOrDefault(s => s.SceneIndex == sceneIndex);
        if (scene == null) return NotFound(new { error = "Scene not found." });

        // Save as scene_N.png so the existing thumbnail URL stays valid
        var imagePath = Path.Combine(sessionDir, "images", $"scene_{sceneIndex + 1}.png");
        await using (var fs = System.IO.File.Create(imagePath))
            await file.CopyToAsync(fs);

        var (fitW, fitH) = session.VideoMode == "full_explainer" ? (1920, 1080) : (1080, 1920);
        // contain=true: diagrams/infographics show in full — dark padding fills the rest of the frame
        await videoService.FitToSceneAsync(imagePath, fitW, fitH, contain: true);

        scene.SourcePath    = imagePath;
        scene.HasUserUpload = true;
        scene.ImageModel    = "user-upload";
        await SaveSessionAsync(sessionDir, session);

        return Ok(new RegenerateImageResponse
        {
            ImageUrl = $"/generated/{sessionId}/images/scene_{sceneIndex + 1}.png?v={DateTime.UtcNow.Ticks}"
        });
    }

    // ── Add a new custom scene ────────────────────────────────────────────────

    [HttpPost("add-scene")]
    [RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<IActionResult> AddScene(
        [FromForm] string sessionId,
        [FromForm] string narration,
        IFormFile? file)
    {
        if (string.IsNullOrWhiteSpace(narration)) return BadRequest(new { error = "Narration is required." });

        var sessionDir = Path.Combine(env.WebRootPath, "generated", sessionId);
        var session    = await LoadSessionAsync(sessionDir);
        if (session == null) return NotFound(new { error = "Session not found." });

        var newIndex  = session.Scenes.Count;
        var imagePath = Path.Combine(sessionDir, "images", $"scene_{newIndex + 1}.png");
        var audioPath = Path.Combine(sessionDir, "audio",  $"scene_{newIndex + 1}.mp3");

        // Image: use uploaded file or a placeholder
        string sourcePath;
        if (file is { Length: > 0 })
        {
            await using (var fs = System.IO.File.Create(imagePath))
                await file.CopyToAsync(fs);
            var (addW, addH) = session.VideoMode == "full_explainer" ? (1920, 1080) : (1080, 1920);
            await videoService.FitToSceneAsync(imagePath, addW, addH);
            sourcePath = imagePath;
        }
        else
        {
            await videoService.CreatePlaceholderImageAsync(imagePath, newIndex);
            sourcePath = imagePath;
        }

        // Audio
        await GenerateAudioWithFallback(narration, audioPath, session.Voice, session.Language, newIndex);

        session.Scenes.Add(new SessionSceneData
        {
            SceneIndex   = newIndex,
            Role         = "Custom",
            Narration    = narration,
            SourcePath   = sourcePath,
            AudioPath    = audioPath,
            Language     = session.Language,
            ImageModel   = file is { Length: > 0 }
                ? GetAssetModel("Custom", session.ContentTone, newIndex, session.Scenes.Count + 1, session.NewsVisualStyle)
                : "placeholder",
        });

        await SaveSessionAsync(sessionDir, session);

        return Ok(new ScenePreviewData
        {
            SceneIndex = newIndex,
            Role       = "Custom",
            Narration  = narration,
            ImageUrl   = $"/generated/{sessionId}/images/scene_{newIndex + 1}.png",
            HasDiagram = false,
            ImageModel = file is { Length: > 0 }
                ? GetAssetModel("Custom", session.ContentTone, newIndex, session.Scenes.Count + 1, session.NewsVisualStyle)
                : "placeholder",
        });
    }

    // ── Download all scene images as a ZIP ────────────────────────────────────

    [HttpGet("download-images/{sessionId}")]
    public IActionResult DownloadImages(string sessionId)
    {
        var imagesDir = Path.Combine(env.WebRootPath, "generated", sessionId, "images");
        if (!Directory.Exists(imagesDir)) return NotFound(new { error = "Session images not found." });

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.GetFiles(imagesDir).OrderBy(f => f))
            {
                var entry = zip.CreateEntry(Path.GetFileName(file), CompressionLevel.Optimal);
                using var es = entry.Open();
                using var fs = System.IO.File.OpenRead(file);
                fs.CopyTo(es);
            }
        }
        ms.Seek(0, SeekOrigin.Begin);
        return File(ms, "application/zip", $"scenes_{sessionId}.zip");
    }

    [HttpGet("latest-session")]
    public async Task<IActionResult> LatestSession()
    {
        var generatedDir = Path.Combine(env.WebRootPath, "generated");
        if (!Directory.Exists(generatedDir))
            return NotFound(new { error = "No generated sessions found." });

        var latestSessionJson = Directory
            .EnumerateFiles(generatedDir, "session.json", SearchOption.AllDirectories)
            .OrderByDescending(System.IO.File.GetLastWriteTimeUtc)
            .FirstOrDefault();

        if (latestSessionJson == null)
            return NotFound(new { error = "No generated sessions found." });

        var sessionDir = Path.GetDirectoryName(latestSessionJson);
        if (string.IsNullOrWhiteSpace(sessionDir))
            return NotFound(new { error = "Latest session path is invalid." });

        var session = await LoadSessionAsync(sessionDir);
        if (session == null)
            return NotFound(new { error = "Could not read latest generated session." });

        var sessionId = session.SessionId;
        var orderedScenes = session.Scenes.OrderBy(s => s.SceneIndex).ToList();
        var scenes = orderedScenes.Select(s => new ScenePreviewData
        {
            SceneIndex       = s.SceneIndex,
            Role             = s.Role,
            Narration        = s.Narration,
            ImageUrl         = $"/generated/{sessionId}/images/scene_{s.SceneIndex + 1}.png",
            HasDiagram       = false,
            IsReferenceImage = string.Equals(s.ImageModel, "reference-image", StringComparison.OrdinalIgnoreCase),
            ImageModel       = s.ImageModel,
            SceneDisplayText = s.SceneDisplayText,
        }).ToList();

        var videoPath = Path.Combine(sessionDir, "video.mp4");
        var sceneImageUrls = orderedScenes
            .Select(s => $"/generated/{sessionId}/images/scene_{s.SceneIndex + 1}.png")
            .ToList();

        return Ok(new LatestSessionResponse
        {
            SessionId          = sessionId,
            Content            = session.Content,
            Scenes             = scenes,
            VideoUrl           = System.IO.File.Exists(videoPath) ? $"/generated/{sessionId}/video.mp4" : null,
            SceneImageUrls     = sceneImageUrls,
            ResearchContext    = session.ResearchContext,
            ResearchSources    = session.ResearchSources,
            ResearchFactsFound = session.ResearchFactsFound,
            ResearchUrls       = session.ResearchUrls,
        });
    }

    // ── Asset model selection ─────────────────────────────────────────────────

    private static string GetAssetModel(string role, string? contentTone = null, int sceneIndex = -1, int sceneCount = 0, string? newsVisualStyle = null)
    {
        var r        = role.Trim().ToLowerInvariant();
        var isNews   = string.Equals(contentTone, "news", StringComparison.OrdinalIgnoreCase);
        var isStudioExplainerNews = isNews && string.Equals(newsVisualStyle, "studio-explainer", StringComparison.OrdinalIgnoreCase);
        var isEdgeScene = sceneIndex <= 0 || (sceneCount > 0 && sceneIndex >= sceneCount - 1);
        var avoidVideoRole = r is "hook" or "cta" or "takeaways" or "next step" or "overview" or "analogy";
        var canUseVideo = !isEdgeScene && !avoidVideoRole && sceneCount >= 5;

        // News studio-explainer mode: keep cinematic-forward look similar to non-editorial explainers.
        if (isStudioExplainerNews)
            return canUseVideo && sceneIndex % 3 == 1 ? "pexels-video" : "cinematic";

        // News uses role-specific real media to feel like editorial coverage, not synthetic posters.
        if (isNews)
            return r switch
            {
                "hook" => "unsplash", // OG image override still applies when source URL is present.
                "what happened" => "pexels-video",
                "key facts" => "openverse",
                "why it matters" => "pexels-video",
                "potential impact" => "pexels-video",
                "concerns / limitations" => "openverse",
                "cta" => "unsplash",
                _ => canUseVideo && sceneIndex % 2 == 1 ? "pexels-video" : "openverse"
            };

        // Non-news: cinematic hook + mixed real motion in middle scenes.
        if (r is "hook") return "cinematic";
        if (canUseVideo && (sceneIndex % 3 == 1 || r is "mechanics" or "examples" or "deep dive" or "real story" or "impact"))
            return "pexels-video";
        return "pexels";
    }

    private static readonly HashSet<string> PollinationsModels =
        new(StringComparer.OrdinalIgnoreCase) { "studio-3d", "pixar-3d", "cinematic", "cinematic-fast" };

    // Auto-regeneration never uses Pollinations — it's slow and unreliable for repeat calls.
    // Swap to pexels (fast stock photo) so the Auto button always responds in seconds.
    private static string ResolveRegenerationModel(SessionData session, SessionSceneData scene)
    {
        var model = GetAssetModel(scene.Role, session.ContentTone, scene.SceneIndex, session.Scenes.Count, session.NewsVisualStyle);
        return PollinationsModels.Contains(model) ? "pexels" : model;
    }

    // Role → visual keywords that steer Pexels away from generic code screenshots
    private static readonly Dictionary<string, string> RoleStockKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Problem"]       = "challenge difficulty frustration",
        ["Overview"]      = "big picture map overview",
        ["Context"]       = "background setting environment",
        ["Concept"]       = "lightbulb idea innovation",
        ["Analogy"]       = "comparison bridge metaphor",
        ["Mechanics"]     = "gears process mechanism",
        ["Deep Dive"]     = "research analysis discovery",
        ["Architecture"]  = "structure blueprint design",
        ["Examples"]      = "demonstration hands-on practice",
        ["Impact"]        = "success achievement transformation",
        ["Takeaways"]     = "notes summary lesson whiteboard",
        ["Real Story"]    = "person journey storytelling",
        ["What's Next"]   = "future horizon technology",
        ["Next Step"]     = "path forward direction",
        ["CTA"]           = "call action community",
        ["Mistakes"]      = "error warning caution",
    };

    private static string BuildDiversifiedStockQuery(string role, string? baseQuery)
    {
        var keyword = RoleStockKeywords.TryGetValue(role.Trim(), out var kw) ? kw : role;
        var baseWords = string.Join(" ",
            (baseQuery ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4));
        return $"{keyword} {baseWords}".Trim();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task<string> FetchAssetWithFallback(string prompt, string path, string model, int cacheVariant, bool _unused = false)
    {
        try { return await imageService.GenerateAndSaveAsync(prompt, path, model, cacheVariant); }
        catch (Exception ex1)
        {
            logger.LogWarning("Asset attempt 1 [{M}] scene {V}: {E}", model, cacheVariant, ex1.Message);
        }

        // Fallback: always cross provider so one timeout doesn't cascade into another.
        // AI models (Pollinations) → pexels stock  (fast, different provider)
        // pexels → unsplash         (different stock service)
        // unsplash → pexels
        var fallbackModel  = model.StartsWith("pexels")                                           ? "unsplash"
                           : model is "studio-3d" or "cinematic" or "cinematic-fast" or "pixar-3d" ? "pexels"
                           : model.StartsWith("unsplash")                                          ? "pexels"
                           : "pexels";
        var fallbackPrompt = model is "studio-3d" or "cinematic" or "cinematic-fast" or "pixar-3d"
            ? ExtractFallbackQuery(prompt)   // AI prompts are too verbose for stock search
            : ExtractFallbackQuery(prompt);

        try { return await imageService.GenerateAndSaveAsync(fallbackPrompt, path, fallbackModel, cacheVariant + 1); }
        catch (Exception ex2)
        {
            logger.LogWarning("Asset attempt 2 scene {V}: {E}. Using placeholder.", cacheVariant, ex2.Message);
            await videoService.CreatePlaceholderImageAsync(path, cacheVariant % 5);
            return path;
        }
    }


    private async Task GenerateAudioWithFallback(string narration, string path, string voice, string language, int index)
    {
        try { await voiceService.GenerateAndSaveAsync(narration, path, voice, language); }
        catch (Exception ex)
        {
            logger.LogWarning("TTS failed scene {N}: {E}. Using silent audio.", index + 1, ex.Message);
            await videoService.CreateSilentAudioAsync(path);
        }
    }

    private static readonly HashSet<string> QueryStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a","an","the","of","in","on","at","to","for","with","by","from","and","or","but",
        "this","that","these","those","is","are","was","were","be","been","being",
        "showing","depicting","illustrating","featuring","scene","image","photo"
    };

    private static string ExtractFallbackQuery(string prompt)
    {
        var keywords = prompt
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !QueryStopWords.Contains(w) && w.Length > 2)
            .Take(3);
        var result = string.Join(" ", keywords);
        return string.IsNullOrWhiteSpace(result) ? prompt.Split(' ').First() : result;
    }

    // Removes only strict duplicates. This intentionally avoids collapsing
    // distinct early scenes that share the same topic vocabulary.
    private static List<Scene> RemoveDuplicateScenes(IEnumerable<Scene> scenes)
    {
        var input = scenes.ToList();
        if (input.Count <= 1) return input;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var deduped = new List<Scene>(input.Count);

        foreach (var scene in input)
        {
            var signature = BuildSceneSignature(scene);
            if (seen.Add(signature))
                deduped.Add(scene);
        }

        for (var i = 0; i < deduped.Count; i++)
            deduped[i].SceneNumber = i + 1;

        return deduped;
    }

    private static string BuildSceneSignature(Scene scene)
    {
        static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var lower = text.ToLowerInvariant();
            var chars = lower.Where(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c)).ToArray();
            return string.Join(' ', new string(chars)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        // Strict signature: role + full normalized narration + full normalized visual.
        // We intentionally do NOT use stock query or AI prompt here because those can
        // be templated and accidentally match across valid scenes.
        return string.Join("|",
            Normalize(scene.Role),
            Normalize(scene.Narration),
            Normalize(scene.VisualDescription));
    }

    private static string ResolveSubtitleText(SessionSceneData scene)
    {
        if (!string.IsNullOrWhiteSpace(scene.Narration))
            return scene.Narration;
        if (!string.IsNullOrWhiteSpace(scene.SceneDisplayText))
            return scene.SceneDisplayText;
        return scene.Role;
    }

    private static bool IsAssembledVideoStale(string sessionDir, SessionData session, string videoPath)
    {
        try
        {
            var videoTime = System.IO.File.GetLastWriteTimeUtc(videoPath);
            var sessionJson = Path.Combine(sessionDir, "session.json");
            if (System.IO.File.Exists(sessionJson) && System.IO.File.GetLastWriteTimeUtc(sessionJson) > videoTime)
                return true;

            foreach (var s in session.Scenes)
            {
                if (System.IO.File.Exists(s.SourcePath) && System.IO.File.GetLastWriteTimeUtc(s.SourcePath) > videoTime)
                    return true;
                if (System.IO.File.Exists(s.AudioPath) && System.IO.File.GetLastWriteTimeUtc(s.AudioPath) > videoTime)
                    return true;
            }
        }
        catch
        {
            return true;
        }

        return false;
    }

    // Splits a scene whose narration exceeds 1.5× the per-scene word budget into two
    // sub-scenes so no content is silently dropped.
    private static List<Scene> ExpandLongScenes(IEnumerable<Scene> scenes, int wordsPerScene)
    {
        var threshold = Math.Max(40, (int)(wordsPerScene * 1.5));
        var result    = new List<Scene>();

        foreach (var scene in scenes)
        {
            var words = scene.Narration.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length <= threshold) { result.Add(scene); continue; }

            // Find sentence boundary (. ! ?) closest to the midpoint
            var mid     = words.Length / 2;
            var splitAt = mid;
            for (int offset = 0; offset <= 15; offset++)
            {
                var upper = mid + offset;
                var lower = mid - offset;
                if (upper < words.Length && (words[upper].EndsWith('.') || words[upper].EndsWith('!') || words[upper].EndsWith('?')))
                    { splitAt = upper + 1; break; }
                if (lower >= 0 && (words[lower].EndsWith('.') || words[lower].EndsWith('!') || words[lower].EndsWith('?')))
                    { splitAt = lower + 1; break; }
            }

            Scene Clone(string narration) => new()
            {
                SceneNumber       = scene.SceneNumber,
                Role              = scene.Role,
                Duration          = scene.Duration,
                Narration         = narration,
                VisualDescription = scene.VisualDescription,
                StockSearchQuery  = scene.StockSearchQuery,
                AiImagePrompt     = scene.AiImagePrompt,
                DiagramType       = scene.DiagramType,
                DiagramCode       = scene.DiagramCode,
                ViewerEmotion     = scene.ViewerEmotion,
            };

            result.Add(Clone(string.Join(' ', words[..splitAt])));
            result.Add(Clone(string.Join(' ', words[splitAt..])));
        }

        return result;
    }

    /// <summary>
    /// Picks a random logo from wwwroot/brands/logos (or wwwroot/brand/logos as fallback).
    /// Returns the absolute file path, or null if no logos are found.
    /// </summary>
    private string? PickRandomBrandLogo()
    {
        var dirs = new[]
        {
            Path.Combine(env.WebRootPath, "brands", "logos"),
            Path.Combine(env.WebRootPath, "brand",  "logos"),
        };
        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            var logos = Directory
                .EnumerateFiles(dir)
                .Where(p => AllowedOutroLogoExtensions.Contains(
                    Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                .ToArray();
            if (logos.Length > 0)
                return logos[Random.Shared.Next(logos.Length)];
        }
        return null;
    }
}
