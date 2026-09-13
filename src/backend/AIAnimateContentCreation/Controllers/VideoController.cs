using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Agents.Image.Contracts;
using AIAnimateContentCreation.Agents.Narration.Contracts;
using AIAnimateContentCreation.Agents.Pipeline.Contracts;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Agents.Video.Contracts;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.StockQuery;
using AIAnimateContentCreation.Agents.VisualStoryboard.Contracts;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Agents.FactVerification.Contracts;
using AIAnimateContentCreation.Agents.FactChecker.Contracts;
using AIAnimateContentCreation.Agents.Scene.Contracts;
using AIAnimateContentCreation.Services;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIAnimateContentCreation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class VideoController(
    VisionAiService visionAiService,
    IResearchAgent researchAgent,
    INarrationAgent narrationAgent,
    IImageAgent imageService,
    IVisualStoryboardAgent visualStoryboardAgent,
    IStockQueryAgent stockQueryAgent,
    IFactExtractionAgent factExtractionAgent,
    IFactVerificationAgent factVerificationAgent,
    IFactCheckerAgent factCheckerAgent,
    ISceneAgent sceneAgent,
    VideoAssetGenerationService videoAssetService,
    IVideoAgent videoService,
    ImageSessionStore imageSessionStore,
    IPipelineAgent pipeline,
    IWebHostEnvironment env,
    ILogger<VideoController> logger) : ControllerBase
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> AssembleLocks = new();
    private static readonly string[] AllowedImageTypes = ["image/png", "image/jpeg", "image/webp", "image/gif"];
    private static readonly string[] AllowedOutroLogoExtensions = [".png", ".jpg", ".jpeg", ".webp"];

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
        var videoModeValidation = ValidateVideoMode(req.VideoMode, req.VideoRatio, out var normalizedVideoMode);
        if (videoModeValidation is not null) return videoModeValidation;

        var entry = imageSessionStore.Get(req.ImageSessionId);
        if (entry is null)
            return NotFound(new { error = "Image session not found or expired. Please re-upload the image." });

        var analysis  = entry.Analysis;
        var stepList  = analysis.KeyConcepts;
        var stepCount = stepList.Count;

        var minimumArchitectureScenes = stepCount + 3; // Hook + Problem + each step + CTA; Overview is injected later
        var derivedScenes = req.SceneCount.HasValue && req.SceneCount.Value > 0
            ? req.SceneCount.Value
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
            VideoMode:             normalizedVideoMode,
            TargetDurationSecs:    effectiveDuration,
            UseResearch:           false,
            CustomResearchContext: mergedContext,
            NewsVisualStyle:       "editorial-realistic",
            VideoRatio:            req.VideoRatio);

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
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out _);
        if (videoModeValidation is not null) return videoModeValidation;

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
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out _);
        if (videoModeValidation is not null) return videoModeValidation;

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
        var content = request.Content;
        if (content is null || content.SceneBreakdown is null || content.SceneBreakdown.Count == 0)
            return BadRequest(new { error = "Content with at least one scene is required." });
        var videoModeValidation = ValidateVideoMode(request.VideoMode, request.VideoRatio, out var normalizedVideoMode);
        if (videoModeValidation is not null) return videoModeValidation;

        var scenes = content.SceneBreakdown;
        var storyboard = await visualStoryboardAgent.CreateAsync(
            new VisualStoryboardRequest(
                content,
                request.Topic,
                request.ContentTone,
                ResearchContext: string.Empty,
                ResearchSources: []));
        var storyboardByScene = storyboard.Scenes.ToDictionary(s => s.SceneNumber, s => s);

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

            var (placeholderWidth, placeholderHeight) = VideoFormatProfile.GetCanvas(request.VideoMode);
            await videoService.CreatePlaceholderImageAsync(
                new VideoCreatePlaceholderImageRequest(imagePath, i, placeholderWidth, placeholderHeight));

            sessionScenes[i] = new SessionSceneData
            {
                SceneIndex       = i,
                Role             = scene.Role ?? string.Empty,
                Narration        = scene.Narration,
                StockSearchQuery = scene.StockSearchQuery,
                AiImagePrompt    = scene.AiImagePrompt ?? string.Empty,
                ImageModel       = "placeholder",
                SourcePath       = imagePath,
                AudioPath        = audioPath,
                Language         = request.Language,
                IsHook           = i == 0,
                SceneDisplayText = scene.SceneDisplayText,
                VisualType       = storyboardByScene.GetValueOrDefault(scene.SceneNumber)?.VisualType ?? string.Empty,
                VisualIntent     = storyboardByScene.GetValueOrDefault(scene.SceneNumber)?.VisualIntent ?? scene.VisualDescription,
                ScreenText       = storyboardByScene.GetValueOrDefault(scene.SceneNumber)?.ScreenText ?? scene.SceneDisplayText,
                Motion           = storyboardByScene.GetValueOrDefault(scene.SceneNumber)?.Motion ?? string.Empty,
                Transition       = storyboardByScene.GetValueOrDefault(scene.SceneNumber)?.Transition ?? string.Empty,
            };

            previews[i] = new ScenePreviewData
            {
                SceneIndex       = i,
                Role             = scene.Role ?? string.Empty,
                Narration        = scene.Narration,
                ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                SceneVideoUrl    = null,
                ImageModel       = "placeholder",
                SceneDisplayText = scene.SceneDisplayText,
                StockSearchQuery = scene.StockSearchQuery ?? string.Empty,
                SceneCategory    = stockQueryAgent.ResolveSceneCategory(request.Topic, scene.Narration, scene.StockSearchQuery, scene.Role),
                VisibleObjectCount = stockQueryAgent.ResolveQueryQuality(scene.StockSearchQuery).VisibleObjectCount,
                AbstractWordCount = stockQueryAgent.ResolveQueryQuality(scene.StockSearchQuery).AbstractWordCount,
                IsSearchable = stockQueryAgent.ResolveQueryQuality(scene.StockSearchQuery).IsSearchable,
            };
        }

        var session = new SessionData
        {
            SessionId           = sessionId,
            Topic               = request.Topic,
            Voice               = request.Voice,
            Language            = request.Language,
            VideoMode           = normalizedVideoMode,
            VideoRatio          = string.IsNullOrWhiteSpace(request.VideoRatio)
                ? VideoFormatProfile.GetRatioLabel(normalizedVideoMode)
                : request.VideoRatio.Trim(),
            RequestedImageModel = request.ImageModel,
            ContentTone         = request.ContentTone,
            SourceNewsUrl       = request.SourceNewsUrl,
            NewsVisualStyle     = request.NewsVisualStyle,
            WordsPerScene       = 22,
            ViralHook           = content.ViralHook,
            Scenes              = [.. sessionScenes],
            Content             = content,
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
            Content            = content,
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
        var usedVideoFingerprints = new ConcurrentDictionary<string, byte>();

        var assetVersion = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var tasks = orderedScenes.Select(async (s, idx) =>
        {
            await sem.WaitAsync();
            try
            {
                var topicHint = !string.IsNullOrWhiteSpace(session.Topic)
                    ? session.Topic
                    : session.Content?.ThumbnailText;
                var imagePath = Path.Combine(sessionDir, "images", $"scene_{s.SceneIndex + 1}.png");
                var sceneVideoPath = Path.Combine(sessionDir, "images", $"scene_{s.SceneIndex + 1}.mp4");
                var audioPath = Path.Combine(sessionDir, "audio",  $"scene_{s.SceneIndex + 1}.mp3");

                // ── Image (skip if user already uploaded) ────────────────────────
                if (!s.HasUserUpload)
                {
                    // News = information-first; analogy framing is for educational content only.
                    // Treat analogy-role scenes as concept scenes so the asset model allows
                    // real footage and the query builder suppresses simile vehicles.
                    var isNewsSession = (session.ContentTone ?? string.Empty).Equals("news", StringComparison.OrdinalIgnoreCase);
                    var effectiveRole = isNewsSession && (s.Role ?? string.Empty).Equals("analogy", StringComparison.OrdinalIgnoreCase)
                        ? "concept" : s.Role ?? string.Empty;

                    var baseModel = GetAssetModel(effectiveRole, session.ContentTone, idx, orderedScenes.Count, session.NewsVisualStyle);
                    var assetModel = ResolveStoryboardAssetModel(baseModel, s.VisualType, topicHint, s.Narration, s.StockSearchQuery);
                    // pexels/unsplash/openverse/pixabay are stock-image models too — not just
                    // pexels-video — so branch on IsStockLikeModel rather than a single literal.
                    var isStockModel = stockQueryAgent.IsStockLikeModel(assetModel);
                    var query = isStockModel
                        ? stockQueryAgent.Build(topicHint, effectiveRole, s.VisualIntent, s.StockSearchQuery, s.Narration, s.AiImagePrompt)
                        : stockQueryAgent.BuildImagePrompt(topicHint, effectiveRole, s.AiImagePrompt, s.StockSearchQuery, s.Narration);
                    query = stockQueryAgent.TuneAndLogSceneQuery("generate-assets", s.SceneIndex, effectiveRole, assetModel, topicHint, s.VisualIntent, s.Narration, s.AiImagePrompt, query);
                    logger.LogInformation(
                        "[SceneQuery] phase=generate-assets scene={SceneIndex} role={Role} model={Model} topic={Topic} query={Query} narration={Narration}",
                        s.SceneIndex,
                        s.Role,
                        assetModel,
                        Cap(topicHint, 80),
                        Cap(query, 180),
                        Cap(s.Narration, 180));
                    logger.LogInformation(
                        "[AssetQuery] scene={Index}, role={Role}, model={Model}, query={Query}",
                        s.SceneIndex, s.Role, assetModel, Cap(query, 180));

                    // Swap in the tuned query as the primary candidate — TuneAndLogSceneQuery may have
                    // rebuilt/strengthened it (weak-match correction), and that work was otherwise
                    // discarded in favor of BuildVariants' independently-rebuilt (untuned) primary.
                    var variants = stockQueryAgent.BuildVariants(topicHint, effectiveRole, s.VisualIntent, s.StockSearchQuery, s.Narration, s.AiImagePrompt)
                        with { PrimaryQuery = query };

                    // Persist the tuned query onto the scene so the preview built below — and any
                    // later read of s.StockSearchQuery — reflects what was actually searched, not
                    // the pre-tuning value the UI would otherwise keep showing as "weak". `query`
                    // is a stock search query for stock-like models and an AI image prompt for
                    // generated-image models — route each to its own field so the UI never labels
                    // an AI prompt as a "Stock Query" (the bug behind the screenshot).
                    if (isStockModel)
                        s.StockSearchQuery = query;
                    else
                        s.AiImagePrompt = query;
                    logger.LogInformation(
                        "[AssetQueryVariants] scene={Index} primary={Primary} fallback={Fallback} alternative={Alternative}",
                        s.SceneIndex, Cap(variants.PrimaryQuery, 120), Cap(variants.FallbackQuery, 120), Cap(variants.AlternativeQuery, 120));
                    var newSource = isStockModel
                        ? await FetchAssetWithQueryVariants(variants, imagePath, assetModel, s.SceneIndex, session.VideoMode)
                        : await FetchAssetWithFallback(query, imagePath, assetModel, s.SceneIndex, session.VideoMode);
                    if (assetModel.Equals("pexels-video", StringComparison.OrdinalIgnoreCase)
                        && newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                    {
                        var attempts = 0;
                        var retryQueries = new[] { variants.FallbackQuery, variants.AlternativeQuery };
                        while (attempts < retryQueries.Length)
                        {
                            var fp = GetVideoFingerprint(newSource);
                            if (!string.IsNullOrWhiteSpace(fp) && usedVideoFingerprints.TryAdd(fp, 0))
                                break;

                            // Retry with the pre-built fallback/alternative variant queries — real
                            // category + scene keywords, unlike the old "{query} {role} alt{N}" nudge
                            // whose "alt1"/"alt2" suffixes carried no visual meaning for Pexels search.
                            var variedQuery = retryQueries[attempts];
                            attempts++;
                            newSource = await FetchAssetWithFallback(variedQuery, imagePath, assetModel, s.SceneIndex + attempts * 37, session.VideoMode);
                            if (!newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                                break;
                        }
                    }
                    s.SourcePath  = newSource;
                    s.ImageModel  = assetModel;

                    if (newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                    {
                        try { await videoService.ExtractThumbnailAsync(new VideoExtractThumbnailRequest(newSource, imagePath)); }
                        catch
                        {
                            var (thumbWidth, thumbHeight) = VideoFormatProfile.GetCanvas(session.VideoMode);
                            await videoService.CreatePlaceholderImageAsync(
                                new VideoCreatePlaceholderImageRequest(imagePath, s.SceneIndex % 5, thumbWidth, thumbHeight));
                        }
                        try { await videoService.NormalizeSceneVideoAsync(new VideoNormalizeSceneRequest(newSource, sceneVideoPath, session.VideoMode)); }
                        catch
                        {
                            try { System.IO.File.Copy(newSource, sceneVideoPath, overwrite: true); } catch { }
                        }
                    }
                    else if (!System.IO.File.Exists(imagePath) && System.IO.File.Exists(newSource))
                    {
                        try { System.IO.File.Copy(newSource, imagePath, overwrite: true); } catch { }
                    }

                }

                await EnsureScenePreviewVideoAsync(imagePath, sceneVideoPath, session.VideoMode, s.SceneIndex);

                // ── Audio (always) ────────────────────────────────────────────────
                await GenerateAudioWithFallback(s.Narration, audioPath, session.Voice, s.Language, s.SceneIndex);
                s.AudioPath = audioPath;

                // Cache-buster forces browser to reload — placeholder and AI image share the same path
                var queryQuality = stockQueryAgent.ResolveQueryQuality(s.StockSearchQuery);
                previews[idx] = new ScenePreviewData
                {
                    SceneIndex       = s.SceneIndex,
                    Role             = s.Role ?? string.Empty,
                    Narration        = s.Narration,
                    ImageUrl         = $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.png?v={assetVersion}",
                    SceneVideoUrl    = System.IO.File.Exists(sceneVideoPath)
                        ? $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.mp4?v={assetVersion}"
                        : null,
                    HasDiagram       = s.HasDiagram,
                    IsReferenceImage = false,
                    ImageModel       = s.ImageModel,
                    SceneDisplayText = s.SceneDisplayText,
                    StockSearchQuery = s.StockSearchQuery,
                    SceneCategory    = stockQueryAgent.ResolveSceneCategory(session.Topic, s.Narration, s.StockSearchQuery, s.Role),
                    VisibleObjectCount = queryQuality.VisibleObjectCount,
                    AbstractWordCount = queryQuality.AbstractWordCount,
                    IsSearchable = queryQuality.IsSearchable,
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
                var lastVideoPath = Path.Combine(sessionDir, "images", $"scene_{lastScene.SceneIndex + 1}.mp4");
                await videoService.CreateBrandCardAsync(new VideoCreateBrandCardRequest(lastImagePath, brandLogo));
                await EnsureScenePreviewVideoAsync(lastImagePath, lastVideoPath, session.VideoMode, lastScene.SceneIndex, overwrite: true);
                lastScene.BrandLogoPath = brandLogo;
                lastScene.SourcePath    = lastImagePath;
                var lastIdx = previews.Length - 1;
                if (previews[lastIdx] != null)
                {
                    previews[lastIdx].ImageUrl = $"/generated/{request.SessionId}/images/scene_{lastScene.SceneIndex + 1}.png?v={assetVersion}";
                    previews[lastIdx].SceneVideoUrl = System.IO.File.Exists(lastVideoPath)
                        ? $"/generated/{request.SessionId}/images/scene_{lastScene.SceneIndex + 1}.mp4?v={assetVersion}"
                        : null;
                }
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
        [FromForm] string? videoRatio = null,
        [FromForm] int targetDurationSecs = 0,
        [FromForm] int sceneCount = 0,
        [FromForm] bool useResearch = false,
        [FromForm] bool explainContent = false)
    {
        if (string.IsNullOrWhiteSpace(contentText))
            return BadRequest(new { error = "Content text is required." });
        var videoModeValidation = ValidateVideoMode(videoMode, videoRatio, out var normalizedVideoMode);
        if (videoModeValidation is not null) return videoModeValidation;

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
            VideoMode: normalizedVideoMode,
            TargetDurationSecs: targetDurationSecs,
            UseResearch: false,
            CustomResearchContext: mergedContext,
            NewsVisualStyle: string.Equals(contentTone, "news", StringComparison.OrdinalIgnoreCase)
                ? "editorial-realistic"
                : "",
            VideoRatio: videoRatio ?? string.Empty);

        return await PrepareInternalAsync(request, research, referenceImagePath: referenceImagePath);
    }

    // Shared pipeline used by Prepare and PrepareFromImageSession
    private async Task<IActionResult> PrepareInternalAsync(
        ContentRequest request,
        ResearchResult research,
        string? referenceImagePath = null,
        bool scriptOnly = false)
    {
        // Normalize once so all downstream pipeline and rendering stages use a canonical mode.
        request = request with { VideoMode = VideoFormatProfile.Normalize(request.VideoMode) };
        var effectiveRatio = string.IsNullOrWhiteSpace(request.VideoRatio)
            ? VideoFormatProfile.GetRatioLabel(request.VideoMode)
            : request.VideoRatio.Trim();

        var sessionId  = Guid.NewGuid().ToString("N")[..8];
        var sessionDir = Path.Combine(env.WebRootPath, "generated", sessionId);
        Directory.CreateDirectory(Path.Combine(sessionDir, "images"));
        Directory.CreateDirectory(Path.Combine(sessionDir, "audio"));
        Directory.CreateDirectory(Path.Combine(sessionDir, "logos"));

        logger.LogInformation(
            "[PrepareInternal] sessionId={SessionId} topic={Topic} tone={Tone} scenes={Scenes} mode={Mode} ratio={Ratio} contextLen={CtxLen}",
            sessionId, request.Topic, request.ContentTone, request.SceneCount, request.VideoMode, effectiveRatio,
            research.Context?.Length ?? 0);
        var factVerificationFlags = new List<string>();
        var sceneClaimChecks = new List<SceneClaimCheck>();

        // ── Enterprise pipeline ───────────────────────────────────────────────
        var pipelineCtx = await pipeline.RunAsync(request, research, SceneContinuityContext.Empty);
        var content     = pipelineCtx.FinalContent
            ?? throw new InvalidOperationException("Pipeline produced no content.");

        // News-only: verify that generated scenes are grounded in extracted facts/entities.
        if (string.Equals(request.ContentTone, "news", StringComparison.OrdinalIgnoreCase))
        {
            var extracted = factExtractionAgent.Extract(request.Topic, research.Context);
            var verification = factVerificationAgent.Verify(content, extracted);
            if (!verification.Passed)
            {
                factVerificationFlags.Add($"GROUNDING_SCORE:{verification.GroundingScore:0.00}");
                factVerificationFlags.Add($"MATCHED_SIGNALS:{verification.MatchedSignals}/{verification.TotalExpectedSignals}");
                factVerificationFlags.AddRange(verification.MissingFactKeywords);
                factVerificationFlags.AddRange(verification.MissingEntities.Select(e => $"MISSING_ENTITY:{e}"));
                logger.LogWarning(
                    "[FactVerification] failed; retrying once. score={Score} matched={Matched}/{Expected} missingEntities={Entities} missingFactKeywords={FactKeywords}",
                    verification.GroundingScore,
                    verification.MatchedSignals,
                    verification.TotalExpectedSignals,
                    string.Join(", ", verification.MissingEntities),
                    string.Join(", ", verification.MissingFactKeywords));

                var hardenedContext = string.IsNullOrWhiteSpace(research.Context)
                    ? extracted.GroundingBlock
                    : $"{extracted.GroundingBlock}\n\n{research.Context}";
                var hardenedResearch = research with { Context = hardenedContext };
                var retryCtx = await pipeline.RunAsync(request, hardenedResearch, SceneContinuityContext.Empty);
                content = retryCtx.FinalContent ?? content;
                pipelineCtx = retryCtx;

                var retryVerification = factVerificationAgent.Verify(content, extracted);
                if (!retryVerification.Passed)
                {
                    factVerificationFlags.Add("RETRY_FAILED_GROUNDING");
                    factVerificationFlags.Add($"GROUNDING_SCORE_RETRY:{retryVerification.GroundingScore:0.00}");
                    factVerificationFlags.Add($"MATCHED_SIGNALS_RETRY:{retryVerification.MatchedSignals}/{retryVerification.TotalExpectedSignals}");
                    factVerificationFlags.AddRange(retryVerification.MissingFactKeywords);
                    factVerificationFlags.AddRange(retryVerification.MissingEntities.Select(e => $"MISSING_ENTITY:{e}"));
                }
            }
            else
            {
                factVerificationFlags.Add($"GROUNDING_SCORE:{verification.GroundingScore:0.00}");
                factVerificationFlags.Add($"MATCHED_SIGNALS:{verification.MatchedSignals}/{verification.TotalExpectedSignals}");
            }

            // Scene-level claim checker + partial regeneration for unsupported scenes.
            var claimResult = factCheckerAgent.Check(content, extracted);
            sceneClaimChecks = claimResult.Checks;
            if (claimResult.UnsupportedScenes.Count > 0)
            {
                factVerificationFlags.Add($"UNSUPPORTED_SCENES:{string.Join(",", claimResult.UnsupportedScenes)}");
                foreach (var sceneNum in claimResult.UnsupportedScenes)
                {
                    var scene = content.SceneBreakdown.FirstOrDefault(s => s.SceneNumber == sceneNum);
                    if (scene is null) continue;
                    var refineMsg = "Rewrite this scene using ONLY extracted news facts/entities. Remove assumptions and analogy language. Use cautious future wording (may/could) unless explicitly confirmed.";
                    var refined = await sceneAgent.RefineSceneAsync(new SceneRefineSceneRequest(
                        request.Topic,
                        scene.Role,
                        scene.Narration,
                        refineMsg));
                    scene.Narration = refined.Narration;
                    if (!string.IsNullOrWhiteSpace(refined.VisualDescription))
                        scene.VisualDescription = refined.VisualDescription;
                }
                // Re-check after partial regeneration.
                sceneClaimChecks = factCheckerAgent.Check(content, extracted).Checks;
            }
        }

        var validationWarnings = pipelineCtx.ValidationWarnings;
        if (validationWarnings.Count > 0)
            logger.LogWarning(
                "[PrepareInternal] {Count} validation warning(s) for sessionId={SessionId}",
                validationWarnings.Count, sessionId);

        // 150 wpm — natural spoken English pace; 160 for other languages (slightly faster TTS)
        var wordsPerMinute = request.Language.Equals("english", StringComparison.OrdinalIgnoreCase) ? 150 : 160;

        var requestedSecs = request.TargetDurationSecs > 0 ? request.TargetDurationSecs : 240;
        var baseSceneCount = content.SceneBreakdown.Count;
        var effectiveSecs  = request.TargetDurationSecs > 0
            ? requestedSecs
            : Math.Max(requestedSecs, baseSceneCount * 20);
        var secsPerScene   = effectiveSecs / Math.Max(1, baseSceneCount);
        var wordsPerScene  = (int)(secsPerScene / 60.0 * wordsPerMinute);

        // Remove duplicates before expansion so repeated beats are not rendered twice.
        // But when user explicitly locks scene count, keep count stable and skip dedupe shrink.
        var userLockedSceneCount = request.SceneCount > 0;
        if (!userLockedSceneCount)
        {
            var dedupedSceneBreakdown = RemoveDuplicateScenes(content.SceneBreakdown);
            if (dedupedSceneBreakdown.Count != content.SceneBreakdown.Count)
            {
                logger.LogInformation(
                    "[PrepareInternal] removed {Removed} duplicate scene(s) before rendering",
                    content.SceneBreakdown.Count - dedupedSceneBreakdown.Count);
                content.SceneBreakdown = dedupedSceneBreakdown;
            }
        }
        else
        {
            logger.LogInformation(
                "[PrepareInternal] sceneCount locked by user ({Locked}); duplicate-trim skipped to preserve scene count",
                request.SceneCount);
        }

        // Respect explicit custom scene count from UI.
        // If user locked scene count (e.g., 5), do not auto-expand beyond that number.
        var scenes = userLockedSceneCount
            ? content.SceneBreakdown.Take(request.SceneCount).ToList()
            : ExpandLongScenes(content.SceneBreakdown, wordsPerScene);

        // Keep scene numbering contiguous after trim/expansion.
        for (var i = 0; i < scenes.Count; i++)
            scenes[i].SceneNumber = i + 1;
        var storyboard = await visualStoryboardAgent.CreateAsync(
            new VisualStoryboardRequest(
                content,
                request.Topic,
                request.ContentTone,
                ResearchContext: research.Context,
                ResearchSources: research.Sources));
        var storyboardByScene = storyboard.Scenes.ToDictionary(s => s.SceneNumber, s => s);
        var sceneCount = scenes.Count;

        var sessionScenes  = new SessionSceneData[sceneCount];
        var previews       = new ScenePreviewData[sceneCount];

        // News hook image fallback:
        // If caller did not provide SourceNewsUrl, pull latest live-news URL for this topic
        // and use its OG image for scene 1 (Hook) when available.
        string effectiveNewsSourceUrl = request.SourceNewsUrl ?? string.Empty;
        string effectiveNewsSourceName = string.Empty;
        string effectiveNewsSourceDate = string.Empty;
        if (string.IsNullOrWhiteSpace(effectiveNewsSourceUrl)
            && string.Equals(request.ContentTone, "news", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var liveNews = await researchAgent.FetchNewsItemsAsync(request.Topic);
                var best = liveNews
                    .OrderByDescending(n => n.TrendingScore)
                    .ThenByDescending(n => n.Points)
                    .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.Url));

                if (best is not null)
                {
                    effectiveNewsSourceUrl = best.Url;
                    effectiveNewsSourceName = best.Source;
                    effectiveNewsSourceDate = best.Date;
                    logger.LogInformation("[PrepareInternal] Selected live news source for hook image: {Source} {Url}",
                        best.Source, best.Url);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[PrepareInternal] Could not fetch live news source URL for topic={Topic}", request.Topic);
            }
        }

        var sceneTasks = scenes.Select(async (scene, i) =>
        {
            var sb = storyboardByScene.GetValueOrDefault(scene.SceneNumber);
            var topicHint = request.Topic;
            // News = information-first; analogy framing is for educational content only.
            var isNewsPrepare = (request.ContentTone ?? string.Empty).Equals("news", StringComparison.OrdinalIgnoreCase);
            var effectiveRole = isNewsPrepare && (scene.Role ?? string.Empty).Equals("analogy", StringComparison.OrdinalIgnoreCase)
                ? "concept" : scene.Role ?? string.Empty;

            var baseModel = GetAssetModel(effectiveRole, request.ContentTone, i, sceneCount, request.NewsVisualStyle);
            var assetModel = ResolveStoryboardAssetModel(baseModel, sb?.VisualType, topicHint, scene.Narration, scene.StockSearchQuery);
            var imagePath  = Path.Combine(sessionDir, "images", $"scene_{i + 1}.png");
            var audioPath  = Path.Combine(sessionDir, "audio",  $"scene_{i + 1}.mp3");

            // pexels/unsplash/openverse/pixabay are stock-image models too — not just
            // pexels-video — so branch on IsStockLikeModel rather than a hardcoded AI-model list.
            var isStockModel = stockQueryAgent.IsStockLikeModel(assetModel);
            var query = isStockModel
                ? (sb?.StockSearchQuery ?? stockQueryAgent.Build(topicHint, effectiveRole, sb?.VisualIntent ?? scene.VisualIntent, scene.StockSearchQuery, scene.Narration, scene.AiImagePrompt))
                : (sb?.AiImagePrompt ?? stockQueryAgent.BuildImagePrompt(topicHint, effectiveRole, scene.AiImagePrompt, scene.StockSearchQuery, scene.Narration));
            query = stockQueryAgent.TuneAndLogSceneQuery("prepare", i, effectiveRole, assetModel, topicHint, sb?.VisualIntent ?? scene.VisualIntent, scene.Narration, scene.AiImagePrompt, query);
            logger.LogInformation(
                "[SceneQuery] phase=prepare scene={SceneIndex} role={Role} model={Model} topic={Topic} query={Query} narration={Narration}",
                i,
                scene.Role,
                assetModel,
                Cap(topicHint, 80),
                Cap(query, 180),
                Cap(scene.Narration, 180));
            logger.LogInformation(
                "[AssetQuery] scene={Index}, role={Role}, model={Model}, query={Query}",
                i, scene.Role, assetModel, Cap(query, 180));
            // Swap in the tuned query as the primary candidate — TuneAndLogSceneQuery may have
            // rebuilt/strengthened it (weak-match correction), and that work was otherwise
            // discarded in favor of BuildVariants' independently-rebuilt (untuned) primary.
            var variants = stockQueryAgent.BuildVariants(
                topicHint,
                scene.Role,
                sb?.VisualIntent ?? scene.VisualIntent,
                scene.StockSearchQuery,
                scene.Narration,
                scene.AiImagePrompt) with { PrimaryQuery = query };
            logger.LogInformation(
                "[AssetQueryVariants] scene={Index} primary={Primary} fallback={Fallback} alternative={Alternative}",
                i, Cap(variants.PrimaryQuery, 120), Cap(variants.FallbackQuery, 120), Cap(variants.AlternativeQuery, 120));

            // `query` is a stock search query for stock-like models and an AI image prompt for
            // generated-image models — persist each to its own field (and keep the other field's
            // existing seed value) so the UI never labels an AI prompt as a "Stock Query".
            var stockQueryToPersist = isStockModel ? query : (sb?.StockSearchQuery ?? scene.StockSearchQuery ?? string.Empty);
            var aiPromptToPersist = isStockModel ? (sb?.AiImagePrompt ?? scene.AiImagePrompt ?? string.Empty) : query;

            // ── SCRIPT-ONLY MODE: placeholder image, skip all API calls ─────────
            if (scriptOnly)
            {
                var nr = scene.Narration;
                var (scriptPlaceholderWidth, scriptPlaceholderHeight) = VideoFormatProfile.GetCanvas(request.VideoMode);
                await videoService.CreatePlaceholderImageAsync(
                    new VideoCreatePlaceholderImageRequest(imagePath, i, scriptPlaceholderWidth, scriptPlaceholderHeight));

                sessionScenes[i] = new SessionSceneData
                {
                    SceneIndex       = i,
                    Role             = effectiveRole,
                    Narration        = nr,
                    StockSearchQuery = stockQueryToPersist,
                    AiImagePrompt    = aiPromptToPersist,
                    ImageModel       = "placeholder",
                    SourcePath       = imagePath,
                    AudioPath        = Path.Combine(sessionDir, "audio", $"scene_{i + 1}.mp3"),
                    Language         = request.Language,
                    IsHook           = i == 0,
                    SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                    VisualType       = sb?.VisualType ?? string.Empty,
                    VisualIntent     = sb?.VisualIntent ?? scene.VisualDescription,
                    ScreenText       = sb?.ScreenText ?? scene.SceneDisplayText ?? string.Empty,
                    Motion           = sb?.Motion ?? string.Empty,
                    Transition       = sb?.Transition ?? string.Empty,
                };

                previews[i] = new ScenePreviewData
                {
                    SceneIndex       = i,
                    Role             = effectiveRole,
                    Narration        = nr,
                    ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                    ImageModel       = "placeholder",
                    SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                    StockSearchQuery = stockQueryToPersist,
                    SceneCategory    = stockQueryAgent.ResolveSceneCategory(request.Topic, nr, stockQueryToPersist, scene.Role),
                    VisibleObjectCount = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).VisibleObjectCount,
                    AbstractWordCount = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).AbstractWordCount,
                    IsSearchable = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).IsSearchable,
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
                && !string.IsNullOrWhiteSpace(effectiveNewsSourceUrl)
                && string.Equals(request.ContentTone, "news", StringComparison.OrdinalIgnoreCase))
            {
                var ogFetched = await researchAgent.FetchOgImageAsync(effectiveNewsSourceUrl, imagePath);
                if (ogFetched)
                {
                    var narrationOg = scene.Narration;
                    await GenerateAudioWithFallback(narrationOg, audioPath, request.Voice, request.Language, i);
                    sessionScenes[i] = new SessionSceneData
                    {
                        SceneIndex       = i,
                        Role             = effectiveRole,
                        Narration        = narrationOg,
                        StockSearchQuery = stockQueryToPersist,
                        AiImagePrompt    = aiPromptToPersist,
                        ImageModel       = "og-image",
                        SourcePath       = imagePath,
                        AudioPath        = audioPath,
                        Language         = request.Language,
                        IsHook           = true,
                        SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                        VisualType       = sb?.VisualType ?? string.Empty,
                        VisualIntent     = sb?.VisualIntent ?? scene.VisualDescription,
                        ScreenText       = sb?.ScreenText ?? scene.SceneDisplayText ?? string.Empty,
                        Motion           = sb?.Motion ?? string.Empty,
                        Transition       = sb?.Transition ?? string.Empty,
                    };
                    previews[i] = new ScenePreviewData
                    {
                        SceneIndex       = i,
                        Role             = effectiveRole,
                        Narration        = narrationOg,
                        ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                        ImageModel       = "og-image",
                        SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                        StockSearchQuery = stockQueryToPersist,
                        SceneCategory    = stockQueryAgent.ResolveSceneCategory(request.Topic, narrationOg, stockQueryToPersist, scene.Role),
                        VisibleObjectCount = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).VisibleObjectCount,
                        AbstractWordCount = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).AbstractWordCount,
                        IsSearchable = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).IsSearchable,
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
                    assetTask = isStockModel
                        ? FetchAssetWithQueryVariants(variants, imagePath, assetModel, i, request.VideoMode)
                        : FetchAssetWithFallback(query, imagePath, assetModel, i, request.VideoMode);
                }
            }
            else
            {
                assetTask = isStockModel
                    ? FetchAssetWithQueryVariants(variants, imagePath, assetModel, i, request.VideoMode)
                    : FetchAssetWithFallback(query, imagePath, assetModel, i, request.VideoMode);
            }

            var narration  = scene.Narration;
            var audioTask  = GenerateAudioWithFallback(narration, audioPath, request.Voice, request.Language, i);

            await Task.WhenAll(assetTask, audioTask);
            var sourcePath = await assetTask;

            if (sourcePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                try { await videoService.ExtractThumbnailAsync(new VideoExtractThumbnailRequest(sourcePath, imagePath)); }
                catch
                {
                    // Thumbnail extraction failed — coloured placeholder so review grid is never dark
                    try
                    {
                        var (thumbWidth, thumbHeight) = VideoFormatProfile.GetCanvas(request.VideoMode);
                        await videoService.CreatePlaceholderImageAsync(
                            new VideoCreatePlaceholderImageRequest(imagePath, i, thumbWidth, thumbHeight));
                    }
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
                Role             = effectiveRole,
                Narration        = narration,
                StockSearchQuery = stockQueryToPersist,
                AiImagePrompt    = aiPromptToPersist,
                ImageModel       = shouldReuseReferenceImage ? "reference-image" : assetModel,
                SourcePath       = sourcePath,
                AudioPath        = audioPath,
                Language         = request.Language,
                IsHook           = i == 0,
                HasDiagram       = false,
                SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                VisualType       = sb?.VisualType ?? string.Empty,
                VisualIntent     = sb?.VisualIntent ?? scene.VisualDescription,
                ScreenText       = sb?.ScreenText ?? scene.SceneDisplayText ?? string.Empty,
                Motion           = sb?.Motion ?? string.Empty,
                Transition       = sb?.Transition ?? string.Empty,
            };

            previews[i] = new ScenePreviewData
            {
                SceneIndex       = i,
                Role             = effectiveRole,
                Narration        = narration,
                ImageUrl         = $"/generated/{sessionId}/images/scene_{i + 1}.png",
                HasDiagram       = false,
                IsReferenceImage = shouldReuseReferenceImage,
                ImageModel       = shouldReuseReferenceImage ? "reference-image" : assetModel,
                SceneDisplayText = scene.SceneDisplayText ?? string.Empty,
                StockSearchQuery = stockQueryToPersist,
                SceneCategory    = stockQueryAgent.ResolveSceneCategory(request.Topic, narration, stockQueryToPersist, scene.Role),
                VisibleObjectCount = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).VisibleObjectCount,
                AbstractWordCount = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).AbstractWordCount,
                IsSearchable = stockQueryAgent.ResolveQueryQuality(stockQueryToPersist).IsSearchable,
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
                    await videoService.CreateBrandCardAsync(new VideoCreateBrandCardRequest(lastImagePath, brandLogo));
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
            Topic         = request.Topic,
            Voice         = request.Voice,
            Language      = request.Language,
            VideoMode     = request.VideoMode,
            VideoRatio    = effectiveRatio,
            RequestedImageModel = request.ImageModel,
            ContentTone         = request.ContentTone,
            SourceNewsUrl       = string.IsNullOrWhiteSpace(request.SourceNewsUrl) ? effectiveNewsSourceUrl : request.SourceNewsUrl,
            SourceNewsName      = effectiveNewsSourceName,
            SourceNewsDate      = effectiveNewsSourceDate,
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
            FactVerificationFlags = factVerificationFlags.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            SceneClaimChecks     = sceneClaimChecks,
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
        [FromForm] string? videoRatio = null,
        [FromForm] int targetDurationSecs = 0,
        [FromForm] int sceneCount = 0,
        [FromForm] string? userInstruction = null)
    {
        if (image is null || image.Length == 0)
            return BadRequest(new { error = "Image file is required." });
        var videoModeValidation = ValidateVideoMode("short", videoRatio, out var normalizedVideoMode);
        if (videoModeValidation is not null) return videoModeValidation;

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
        var derivedScenes = sceneCount > 0 ? sceneCount : Math.Clamp(minimumArchitectureScenes, 6, 20);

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
            VideoMode:            normalizedVideoMode,
            TargetDurationSecs:   effectiveDuration,
            UseResearch:          false,
            CustomResearchContext: researchContext,
            NewsVisualStyle: string.Equals(resolvedTone, "news", StringComparison.OrdinalIgnoreCase)
                ? "editorial-realistic"
                : "",
            VideoRatio: videoRatio ?? string.Empty);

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
        var sceneVideoPath = Path.Combine(sessionDir, "images", $"scene_{s.SceneIndex + 1}.mp4");

        // Use a unique cache variant so we always get a fresh image
        var cacheVariant = s.SceneIndex * 100 + s.RegenerationCount;
        var regenerateModel = ResolveRegenerationModel(session, s);
        var newSource = await FetchAssetWithFallback(
            !string.IsNullOrWhiteSpace(s.AiImagePrompt) ? s.AiImagePrompt : s.StockSearchQuery,
            imagePath, regenerateModel, cacheVariant, session.VideoMode);

        if (System.IO.File.Exists(sceneVideoPath))
        {
            try { System.IO.File.Delete(sceneVideoPath); }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[RegenerateImage] Could not delete stale scene clip for scene {SceneIndex}", s.SceneIndex);
            }
        }

        // If the scene was a placeholder, record the real model so future regenerations work
        if (string.Equals(s.ImageModel, "placeholder", StringComparison.OrdinalIgnoreCase))
            s.ImageModel = regenerateModel;

        if (newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            try { await videoService.ExtractThumbnailAsync(new VideoExtractThumbnailRequest(newSource, imagePath)); }
            catch { /* optional */ }

            // Keep review/assemble in sync by always writing the canonical per-scene clip.
            try { await videoService.NormalizeSceneVideoAsync(new VideoNormalizeSceneRequest(newSource, sceneVideoPath, session.VideoMode)); }
            catch
            {
                try { System.IO.File.Copy(newSource, sceneVideoPath, overwrite: true); }
                catch { /* optional */ }
            }
        }

        // Ensure imagePath exists (non-video source may have saved to a different extension)
        if (!newSource.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
            && !System.IO.File.Exists(imagePath)
            && System.IO.File.Exists(newSource))
        {
            try { System.IO.File.Copy(newSource, imagePath, overwrite: true); }
            catch { /* optional */ }
        }

        await EnsureScenePreviewVideoAsync(imagePath, sceneVideoPath, session.VideoMode, s.SceneIndex);

        s.SourcePath = newSource;
        await SaveSessionAsync(sessionDir, session);

        return Ok(new RegenerateImageResponse
        {
            ImageUrl = $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.png?v={s.RegenerationCount}",
            SceneVideoUrl = System.IO.File.Exists(sceneVideoPath)
                ? $"/generated/{request.SessionId}/images/scene_{s.SceneIndex + 1}.mp4?v={s.RegenerationCount}"
                : null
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
                try
                {
                    var (missingWidth, missingHeight) = VideoFormatProfile.GetCanvas(session.VideoMode);
                    await videoService.CreatePlaceholderImageAsync(
                        new VideoCreatePlaceholderImageRequest(s.SourcePath, s.SceneIndex % 5, missingWidth, missingHeight));
                }
                catch { }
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

        await videoService.CreateAsync(new VideoAssembleRequest(clips, videoPath, session.VideoMode));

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

    private async Task<bool> EnsureScenePreviewVideoAsync(
        string imagePath,
        string sceneVideoPath,
        string videoMode,
        int sceneIndex,
        bool overwrite = false)
    {
        if (!System.IO.File.Exists(imagePath))
            return false;

        if (overwrite && System.IO.File.Exists(sceneVideoPath))
        {
            try { System.IO.File.Delete(sceneVideoPath); }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[ScenePreview] Could not replace scene clip for scene {SceneIndex}", sceneIndex);
            }
        }

        if (System.IO.File.Exists(sceneVideoPath))
            return true;

        try
        {
            await videoService.CreatePreviewVideoFromImageAsync(
                new VideoCreatePreviewRequest(imagePath, sceneVideoPath, videoMode));
            return System.IO.File.Exists(sceneVideoPath);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[ScenePreview] Failed to create preview clip for scene {SceneIndex}", sceneIndex);
            return false;
        }
    }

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

        var imagePath = Path.Combine(sessionDir, "images", $"scene_{sceneIndex + 1}.png");
        var videoPath = Path.Combine(sessionDir, "images", $"scene_{sceneIndex + 1}.mp4");
        var ext = Path.GetExtension(file.FileName);
        var isVideoUpload =
            string.Equals(file.ContentType, "video/mp4", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".mp4", StringComparison.OrdinalIgnoreCase);

        if (isVideoUpload)
        {
            await using (var fs = System.IO.File.Create(videoPath))
                await file.CopyToAsync(fs);
            try
            {
                await videoService.ExtractThumbnailAsync(new VideoExtractThumbnailRequest(videoPath, imagePath));
            }
            catch
            {
                var (uploadPlaceholderWidth, uploadPlaceholderHeight) = VideoFormatProfile.GetCanvas(session.VideoMode);
                await videoService.CreatePlaceholderImageAsync(
                    new VideoCreatePlaceholderImageRequest(imagePath, sceneIndex % 5, uploadPlaceholderWidth, uploadPlaceholderHeight));
            }
            scene.SourcePath = videoPath;
        }
        else
        {
            if (System.IO.File.Exists(videoPath))
            {
                try { System.IO.File.Delete(videoPath); }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "[UploadImage] Could not delete stale scene clip for scene {SceneIndex}", sceneIndex);
                }
            }

            await using (var fs = System.IO.File.Create(imagePath))
                await file.CopyToAsync(fs);

            var (fitW, fitH) = VideoFormatProfile.GetCanvas(session.VideoMode);
            // contain=true: diagrams/infographics show in full — dark padding fills the rest of the frame
            await videoService.FitToSceneAsync(new VideoFitToSceneRequest(imagePath, fitW, fitH, true));
            await EnsureScenePreviewVideoAsync(imagePath, videoPath, session.VideoMode, sceneIndex);
            scene.SourcePath = imagePath;
        }

        scene.HasUserUpload = true;
        scene.ImageModel    = isVideoUpload ? "user-upload-video" : "user-upload";
        await SaveSessionAsync(sessionDir, session);

        return Ok(new RegenerateImageResponse
        {
            ImageUrl = $"/generated/{sessionId}/images/scene_{sceneIndex + 1}.png?v={DateTime.UtcNow.Ticks}",
            SceneVideoUrl = System.IO.File.Exists(videoPath)
                ? $"/generated/{sessionId}/images/scene_{sceneIndex + 1}.mp4?v={DateTime.UtcNow.Ticks}"
                : null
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
        var videoPath = Path.Combine(sessionDir, "images", $"scene_{newIndex + 1}.mp4");
        var audioPath = Path.Combine(sessionDir, "audio",  $"scene_{newIndex + 1}.mp3");

        // Image: use uploaded file or a placeholder
        string sourcePath;
        if (file is { Length: > 0 })
        {
            await using (var fs = System.IO.File.Create(imagePath))
                await file.CopyToAsync(fs);
            var (addW, addH) = VideoFormatProfile.GetCanvas(session.VideoMode);
            await videoService.FitToSceneAsync(new VideoFitToSceneRequest(imagePath, addW, addH));
            sourcePath = imagePath;
        }
        else
        {
            var (addPlaceholderWidth, addPlaceholderHeight) = VideoFormatProfile.GetCanvas(session.VideoMode);
            await videoService.CreatePlaceholderImageAsync(
                new VideoCreatePlaceholderImageRequest(imagePath, newIndex, addPlaceholderWidth, addPlaceholderHeight));
            sourcePath = imagePath;
        }

        // Audio
        await GenerateAudioWithFallback(narration, audioPath, session.Voice, session.Language, newIndex);
        await EnsureScenePreviewVideoAsync(imagePath, videoPath, session.VideoMode, newIndex);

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
            SceneVideoUrl = System.IO.File.Exists(videoPath)
                ? $"/generated/{sessionId}/images/scene_{newIndex + 1}.mp4"
                : null,
            HasDiagram = false,
            ImageModel = file is { Length: > 0 }
                ? GetAssetModel("Custom", session.ContentTone, newIndex, session.Scenes.Count + 1, session.NewsVisualStyle)
                : "placeholder",
            StockSearchQuery = session.Scenes.LastOrDefault()?.StockSearchQuery ?? string.Empty,
            SceneCategory = stockQueryAgent.ResolveSceneCategory(session.Topic, narration, session.Scenes.LastOrDefault()?.StockSearchQuery, "Custom"),
            VisibleObjectCount = stockQueryAgent.ResolveQueryQuality(session.Scenes.LastOrDefault()?.StockSearchQuery).VisibleObjectCount,
            AbstractWordCount = stockQueryAgent.ResolveQueryQuality(session.Scenes.LastOrDefault()?.StockSearchQuery).AbstractWordCount,
            IsSearchable = stockQueryAgent.ResolveQueryQuality(session.Scenes.LastOrDefault()?.StockSearchQuery).IsSearchable,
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
            SceneVideoUrl    = System.IO.File.Exists(Path.Combine(sessionDir, "images", $"scene_{s.SceneIndex + 1}.mp4"))
                ? $"/generated/{sessionId}/images/scene_{s.SceneIndex + 1}.mp4"
                : null,
            HasDiagram       = false,
            IsReferenceImage = string.Equals(s.ImageModel, "reference-image", StringComparison.OrdinalIgnoreCase),
            ImageModel       = s.ImageModel,
            SceneDisplayText = s.SceneDisplayText,
            StockSearchQuery = s.StockSearchQuery,
            SceneCategory    = stockQueryAgent.ResolveSceneCategory(session.Topic, s.Narration, s.StockSearchQuery, s.Role),
            VisibleObjectCount = stockQueryAgent.ResolveQueryQuality(s.StockSearchQuery).VisibleObjectCount,
            AbstractWordCount = stockQueryAgent.ResolveQueryQuality(s.StockSearchQuery).AbstractWordCount,
            IsSearchable = stockQueryAgent.ResolveQueryQuality(s.StockSearchQuery).IsSearchable,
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
            VideoMode          = session.VideoMode,
            VideoRatio         = string.IsNullOrWhiteSpace(session.VideoRatio)
                ? VideoFormatProfile.GetRatioLabel(session.VideoMode)
                : session.VideoRatio,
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
        var isTutorialTone =
            string.Equals(contentTone, "educational", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTone, "mentor", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTone, "eli5", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTone, "feynman", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTone, "youtube", StringComparison.OrdinalIgnoreCase);
        var isStudioExplainerNews = isNews && string.Equals(newsVisualStyle, "studio-explainer", StringComparison.OrdinalIgnoreCase);
        var isEdgeScene = sceneIndex <= 0 || (sceneCount > 0 && sceneIndex >= sceneCount - 1);
        var avoidVideoRole = r is "hook" or "cta" or "takeaways" or "next step" or "overview" or "analogy";
        var canUseVideo = !isEdgeScene && !avoidVideoRole && sceneCount >= 4;

        // News studio-explainer mode: keep cinematic-forward look similar to non-editorial explainers.
        if (isStudioExplainerNews)
            return canUseVideo ? "pexels-video" : "cinematic";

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
                _ => canUseVideo ? "pexels-video" : "openverse"
            };

        // Tutorial/educational: prefer explicit explanatory visuals over generic stock clips
        // so scene imagery matches the narrated teaching point.
        if (isTutorialTone)
            return r switch
            {
                "hook" => "cinematic",
                "cta" => "cinematic",
                "takeaways" => "studio-3d",
                "next step" => "studio-3d",
                "concept" or "mechanics" or "deep dive" or "examples" or "impact" or "problem" or "analogy" => "studio-3d",
                "real story" => canUseVideo ? "pexels-video" : "cinematic",
                _ => "cinematic"
            };

        // Non-news default: cinematic hook + mixed real motion in middle scenes.
        if (r is "hook") return "cinematic";
        if (canUseVideo)
            return "pexels-video";
        return "pexels";
    }

    // Keep regeneration visually consistent with the original scene model whenever possible.
    // If we already have a concrete model on the scene, preserve it; otherwise derive from role.
    private static string ResolveRegenerationModel(SessionData session, SessionSceneData scene)
    {
        if (!string.IsNullOrWhiteSpace(scene.ImageModel)
            && !scene.ImageModel.Equals("placeholder", StringComparison.OrdinalIgnoreCase))
            return scene.ImageModel;

        return GetAssetModel(scene.Role, session.ContentTone, scene.SceneIndex, session.Scenes.Count, session.NewsVisualStyle);
    }

    private static bool IsAbstractTechnicalScene(string? topic, string? narration, string? stockQuery)
    {
        var text = $"{topic} {narration} {stockQuery}".ToLowerInvariant();
        var technicalSignals = new[]
        {
            "json", "api", "prompt engineering", "agent", "agents", "rag", "retrieval",
            "metadata", "metadata filtering", "metadata filter", "data filtering", "semantic search",
            "query filtering", "search results", "dependency injection", "di", "database",
            "vector database", "embedding", "microservice", "architecture"
        };
        var realWorldSignals = new[]
        {
            "office", "meeting", "classroom", "street", "factory", "campus", "newsroom", "interview"
        };

        var hasTechnical = technicalSignals.Any(s => text.Contains(s, StringComparison.Ordinal));
        var hasRealWorld = realWorldSignals.Any(s => text.Contains(s, StringComparison.Ordinal));
        return hasTechnical && !hasRealWorld;
    }

    /// <summary>
    /// Final asset-model resolver that enforces storyboard visual strategy.
    /// This prevents random stock clips for scenes that should be UI/diagram/callout based.
    /// </summary>
    private static string ResolveStoryboardAssetModel(
        string baseModel,
        string? visualType,
        string? topic,
        string? narration,
        string? stockQuery)
    {
        var vt = (visualType ?? string.Empty).Trim().ToLowerInvariant();

        // Storyboard explicitly says this scene is not stock footage.
        if (vt is "workflow_diagram" or "explainer_diagram" or "text_callout")
            return "cinematic-fast";

        if (vt is "product_ui_mockup" or "brand_mockup" or "website_screenshot")
            return "cinematic";

        // Hook policy by mode:
        // - tutorial/technical hooks should not become random stock portraits
        // - news hooks remain real/editorial paths from role/tone mapping
        if (baseModel.Equals("cinematic", StringComparison.OrdinalIgnoreCase)
            && IsAbstractTechnicalScene(topic, narration, stockQuery))
            return "cinematic-fast";

        // Even when role mapping asks for stock footage, avoid it for abstract technical content.
        if (baseModel.Equals("pexels-video", StringComparison.OrdinalIgnoreCase)
            && IsAbstractTechnicalScene(topic, narration, stockQuery))
            return "cinematic-fast";

        return baseModel;
    }


    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Downloads one scene asset with a provider fallback strategy.
    /// Falls back to placeholder image if all provider attempts fail.
    /// </summary>
    private async Task<string> FetchAssetWithQueryVariants(
        SceneQueryVariants variants,
        string path,
        string model,
        int cacheVariant,
        string videoMode = "short")
    {
        var candidates = new[] { variants.PrimaryQuery, variants.FallbackQuery, variants.AlternativeQuery }
            .Where(q => !string.IsNullOrWhiteSpace(q))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Try candidates in priority order and stop at the first asset that actually downloads —
        // scoring query vocabulary can't tell us which *asset* visually fits best, so downloading
        // all three just to pick by query-text score wasted bandwidth/API calls for no real gain.
        // PrimaryQuery is already the tuned query, so the common case resolves on the first try.
        foreach (var query in candidates)
        {
            try
            {
                if (model.Equals("pexels-video", StringComparison.OrdinalIgnoreCase))
                {
                    var outputPath = Path.ChangeExtension(path, ".mp4");
                    await videoAssetService.GenerateAndSaveAsync(query, outputPath, cacheVariant++, videoMode);
                    if (System.IO.File.Exists(outputPath))
                        return outputPath;
                }
                else
                {
                    var output = await imageService.GenerateAndSaveAsync(
                        query,
                        path,
                        model,
                        cacheVariant++,
                        VideoFormatProfile.GetRatioLabel(videoMode));
                    if (System.IO.File.Exists(output))
                        return output;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[AssetVariant] Failed model={Model} query={Query}", model, Cap(query, 120));
            }
        }

        return await FetchAssetWithFallback(variants.PrimaryQuery, path, model, cacheVariant, videoMode);
    }

    private async Task<string> FetchAssetWithFallback(string prompt, string path, string model, int cacheVariant, string videoMode = "short")
    {
        var aspectRatio = VideoFormatProfile.GetRatioLabel(videoMode);
        try
        {
            if (model.Equals("pexels-video", StringComparison.OrdinalIgnoreCase))
            {
                var videoPath = Path.ChangeExtension(path, ".mp4");
                await videoAssetService.GenerateAndSaveAsync(prompt, videoPath, cacheVariant, videoMode);
                return videoPath;
            }
            return await imageService.GenerateAndSaveAsync(prompt, path, model, cacheVariant, aspectRatio);
        }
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
            ? stockQueryAgent.ExtractFallbackQuery(prompt)   // AI prompts are too verbose for stock search
            : stockQueryAgent.ExtractFallbackQuery(prompt);

        try { return await imageService.GenerateAndSaveAsync(fallbackPrompt, path, fallbackModel, cacheVariant + 1, aspectRatio); }
        catch (Exception ex2)
        {
            logger.LogWarning("Asset attempt 2 scene {V}: {E}. Using placeholder.", cacheVariant, ex2.Message);
            var (placeholderWidth, placeholderHeight) = VideoFormatProfile.GetCanvas(videoMode);
            await videoService.CreatePlaceholderImageAsync(
                new VideoCreatePlaceholderImageRequest(path, cacheVariant % 5, placeholderWidth, placeholderHeight));
            return path;
        }
    }


    /// <summary>
    /// Generates scene narration audio and falls back to silent audio on failure.
    /// </summary>
    private async Task GenerateAudioWithFallback(string narration, string path, string voice, string language, int index)
    {
        try { await narrationAgent.GenerateAndSaveAsync(new NarrationGenerateRequest(narration, path, voice, language)); }
        catch (Exception ex)
        {
            logger.LogWarning("TTS failed scene {N}: {E}. Using silent audio.", index + 1, ex.Message);
            await videoService.CreateSilentAudioAsync(new VideoCreateSilentAudioRequest(path));
        }
    }

    /// <summary>
    /// Returns a lightweight fingerprint for a video file to detect duplicates
    /// within a single generation session.
    /// </summary>
    private static string GetVideoFingerprint(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return string.Empty;
            using var sha1 = SHA1.Create();
            using var fs = fi.OpenRead();
            var buffer = new byte[Math.Min(256 * 1024, (int)fi.Length)];
            var read = fs.Read(buffer, 0, buffer.Length);
            if (read <= 0) return $"{fi.Length}:empty";
            var hash = Convert.ToHexString(sha1.ComputeHash(buffer, 0, read));
            return $"{fi.Length}:{hash}";
        }
        catch
        {
            return string.Empty;
        }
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
