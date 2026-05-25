using System.Text.Json.Nodes;
using AIAnimateContentCreation.Services.Images;
using AIAnimateContentCreation.Services.Images.Providers;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Orchestrates image generation:
///   ImagePromptBuilderService  → optimise prompt for the target provider
///   IImageProvider             → fetch bytes from the right API
///   ImageValidationService     → ensure result is a valid portrait image
///   AssetCacheService          → cache hits bypass the API entirely
///   Smart fallback chain       → if provider fails, cross-provider fallback keeps generation alive
/// </summary>
public class ImageGenerationService(
    IHttpClientFactory        httpClientFactory,
    IConfiguration            config,
    AssetCacheService         cache,
    ImageValidationService    validator,
    ImagePromptBuilderService promptBuilder,
    PexelsImageProvider       pexels,
    UnsplashImageProvider     unsplash,
    PixabayImageProvider      pixabay,
    OpenverseImageProvider    openverse,
    PollinationsImageProvider pollinations,
    OpenAiImageProvider       openAi,
    ILogger<ImageGenerationService> logger)
{
    // ── Fallback chain: fast stock → free stock → slow stock ─────────────────
    // Used when the primary provider fails. Pollinations is intentionally absent
    // so a Pollinations failure never cascades into another slow Pollinations call.
    private static readonly string[] DefaultFallbackChain = ["pexels", "unsplash", "pixabay", "openverse"];
    private static readonly string[] OpenSourceFirstFallbackChain = ["openverse", "unsplash", "pixabay", "pexels"];

    // ── Public API (backward-compatible with VideoController) ─────────────────

    /// <summary>
    /// Generates an image and saves it to <paramref name="outputPath"/>.
    /// Returns the saved path (may be .mp4 for pexels-video).
    /// </summary>
    public async Task<string> GenerateAndSaveAsync(
        string prompt, string outputPath, string model, int sceneIndex = -1)
    {
        // pexels-video is a special streaming case — handled separately
        if (model.Equals("pexels-video", StringComparison.OrdinalIgnoreCase))
        {
            var videoPath = Path.ChangeExtension(outputPath, ".mp4");
            await DownloadPexelsVideoAsync(prompt, videoPath, sceneIndex);
            return videoPath;
        }

        var request = new ImageGenerationRequest(
            Prompt:     promptBuilder.Build(prompt, model),
            OutputPath: outputPath,
            Model:      model,
            SceneIndex: sceneIndex);

        // ── Cache check ───────────────────────────────────────────────────────
        var cacheKey  = $"{model}-{string.Join("-", prompt.Split(' ').Take(6))}";
        var cachePath = cache.GetCachePath(cacheKey, model, ".jpg", sceneIndex);
        if (cache.TryGetCached(cachePath, out var cached))
        {
            await File.WriteAllBytesAsync(outputPath, cached!);
            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("[ImageGen] Cache hit: {Model} scene {N}", model, sceneIndex);
            return outputPath;
        }

        // ── Primary provider ──────────────────────────────────────────────────
        var provider = ResolveProvider(model);
        var bytes    = await TryFetchAsync(provider, request, model);

        if (bytes != null && validator.IsValid(bytes, request.AspectRatio))
        {
            await SaveAndCacheAsync(bytes, outputPath, cachePath);
            return outputPath;
        }

        logger.LogWarning("[ImageGen] Primary provider {Model} failed/invalid — starting fallback chain.", model);

        // ── Fallback chain ────────────────────────────────────────────────────
        foreach (var fallbackModel in GetFallbackChain(model))
        {
            if (fallbackModel.Equals(model, StringComparison.OrdinalIgnoreCase)) continue;

            var fallbackRequest  = request with
            {
                Model  = fallbackModel,
                Prompt = promptBuilder.Build(prompt, fallbackModel)
            };
            var fallbackProvider = ResolveProvider(fallbackModel);
            var fallbackBytes    = await TryFetchAsync(fallbackProvider, fallbackRequest, fallbackModel);

            if (fallbackBytes != null && validator.IsValid(fallbackBytes, request.AspectRatio))
            {
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("[ImageGen] Fallback succeeded: {Model}", fallbackModel);
                await SaveAndCacheAsync(fallbackBytes, outputPath, cachePath);
                return outputPath;
            }
        }

        throw new InvalidOperationException(
            $"All image providers failed for model={model}, prompt={prompt[..Math.Min(60, prompt.Length)]}");
    }

    private static IReadOnlyList<string> GetFallbackChain(string primaryModel) =>
        primaryModel.ToLowerInvariant() switch
        {
            "openverse" or "unsplash" or "pixabay" or "pixabay-illustration" or "pixabay-3d"
                => OpenSourceFirstFallbackChain,
            _ => DefaultFallbackChain
        };

    // ── Provider routing ──────────────────────────────────────────────────────

    private IImageProvider ResolveProvider(string model) => model.ToLowerInvariant() switch
    {
        "pexels"                            => pexels,
        "unsplash"                          => unsplash,
        "pixabay" or "pixabay-illustration"
                  or "pixabay-3d"           => pixabay,
        "openverse"                         => openverse,
        "studio-3d" or "pixar-3d"
        or "cinematic" or "cinematic-fast"  => pollinations,
        var m when m.StartsWith("pollinations") => pollinations,
        "gpt-image-1" or "gpt-image-1-mini"
        or "dall-e-3"                       => openAi,
        _                                   => openAi
    };

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task<byte[]?> TryFetchAsync(IImageProvider provider, ImageGenerationRequest req, string label)
    {
        try   { return await provider.FetchAsync(req); }
        catch (Exception ex)
        {
            logger.LogWarning("[ImageGen] {Label} threw: {Msg}", label, ex.Message[..Math.Min(120, ex.Message.Length)]);
            return null;
        }
    }

    private async Task SaveAndCacheAsync(byte[] bytes, string outputPath, string cachePath)
    {
        await File.WriteAllBytesAsync(outputPath, bytes);
        await cache.SaveAsync(cachePath, bytes);
    }

    // ── Pexels video (streaming — cannot return byte[]) ──────────────────────

    private static readonly SemaphoreSlim VideoSlim = new(3, 3);

    private async Task DownloadPexelsVideoAsync(string prompt, string outputPath, int sceneIndex)
    {
        var apiKey = config["Pexels:ApiKey"]
            ?? throw new InvalidOperationException("Pexels API key not configured.");

        var query     = string.Join(" ", prompt.Split(' ').Take(4));
        var cachePath = cache.GetCachePath(query, "pexels-video", ".mp4", sceneIndex);

        if (File.Exists(cachePath) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath)).TotalDays < 7)
        {
            File.Copy(cachePath, outputPath, overwrite: true);
            return;
        }

        await VideoSlim.WaitAsync();
        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromMinutes(5);
            client.DefaultRequestHeaders.Add("Authorization", apiKey);

            var encoded = Uri.EscapeDataString(query);
            var json    = await client.GetStringAsync(
                $"https://api.pexels.com/videos/search?query={encoded}&per_page=10&orientation=portrait");

            var videos = JsonNode.Parse(json)?["videos"]?.AsArray()
                ?? throw new InvalidOperationException("No Pexels videos.");

            if (videos.Count == 0)
                throw new InvalidOperationException($"No Pexels videos for: {query}");

            var pick       = videos[Random.Shared.Next(Math.Min(5, videos.Count))];
            var videoFiles = pick?["video_files"]?.AsArray() ?? [];

            var videoFile = videoFiles
                .Where(f => f?["file_type"]?.GetValue<string>() == "video/mp4")
                .OrderByDescending(f =>
                {
                    var h         = f?["height"]?.GetValue<int>() ?? 0;
                    var w         = f?["width"]?.GetValue<int>()  ?? 0;
                    var portrait  = h > w ? 1_000_000 : 0;
                    var sdBonus   = f?["quality"]?.GetValue<string>() == "sd" ? 5_000 : 0;
                    return portrait + sdBonus + h;
                })
                .FirstOrDefault();

            var url = videoFile?["link"]?.GetValue<string>()
                ?? throw new InvalidOperationException("No video file URL in Pexels response.");

            await using var stream     = await client.GetStreamAsync(url);
            await using var fileStream = File.Create(outputPath);
            await stream.CopyToAsync(fileStream);

            File.Copy(outputPath, cachePath, overwrite: true);
        }
        finally { VideoSlim.Release(); }
    }
}


