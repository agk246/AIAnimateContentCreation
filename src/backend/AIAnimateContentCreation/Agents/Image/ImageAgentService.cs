using AIAnimateContentCreation.Agents.Image.Contracts;
using AIAnimateContentCreation.Agents.Image.Providers;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Image;

/// <summary>
/// Orchestrates image generation:
///   ImagePromptBuilderService  -> optimise prompt for the target provider
///   IImageProvider             -> fetch bytes from the right API
///   ImageValidationService     -> ensure result is a valid portrait image
///   AssetCacheService          -> cache hits bypass the API entirely
///   Smart fallback chain       -> if provider fails, cross-provider fallback keeps generation alive
/// </summary>
public class ImageAgentService(
    AssetCacheService         cache,
    ImageValidationService    validator,
    ImagePromptBuilderService promptBuilder,
    PexelsImageProvider       pexels,
    UnsplashImageProvider     unsplash,
    PixabayImageProvider      pixabay,
    OpenverseImageProvider    openverse,
    PollinationsImageProvider pollinations,
    OpenAiImageProvider       openAi,
    ILogger<ImageAgentService> logger) : IImageAgent
{
    private static readonly string[] DefaultFallbackChain = ["pexels", "unsplash", "pixabay", "openverse"];
    private static readonly string[] OpenSourceFirstFallbackChain = ["openverse", "unsplash", "pixabay", "pexels"];

    /// <summary>
    /// Generates an image asset and saves it to <paramref name="outputPath"/>.
    /// </summary>
    public async Task<string> GenerateAndSaveAsync(
        string prompt,
        string outputPath,
        string model,
        int sceneIndex = -1,
        string aspectRatio = "9:16")
    {
        var request = new ImageGenerationRequest(
            Prompt:     promptBuilder.Build(prompt, model),
            OutputPath: outputPath,
            Model:      model,
            SceneIndex: sceneIndex,
            AspectRatio: aspectRatio);

        var cacheKey  = $"{model}-{aspectRatio}-{string.Join("-", prompt.Split(' ').Take(6))}";
        var cachePath = cache.GetCachePath(cacheKey, model, ".jpg", sceneIndex);
        if (cache.TryGetCached(cachePath, out var cached))
        {
            await File.WriteAllBytesAsync(outputPath, cached!);
            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("[ImageGen] Cache hit: {Model} scene {N}", model, sceneIndex);
            return outputPath;
        }

        var provider = ResolveProvider(model);
        var bytes    = await TryFetchAsync(provider, request, model);

        if (bytes != null && validator.IsValid(bytes, request.AspectRatio))
        {
            await SaveAndCacheAsync(bytes, outputPath, cachePath);
            return outputPath;
        }

        logger.LogWarning("[ImageGen] Primary provider {Model} failed/invalid - starting fallback chain.", model);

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

    /// <summary>
    /// Returns a provider fallback order based on the initial provider family.
    /// </summary>
    private static IReadOnlyList<string> GetFallbackChain(string primaryModel) =>
        primaryModel.ToLowerInvariant() switch
        {
            "openverse" or "unsplash" or "pixabay" or "pixabay-illustration" or "pixabay-3d"
                => OpenSourceFirstFallbackChain,
            _ => DefaultFallbackChain
        };

    /// <summary>
    /// Maps a model id to its concrete provider implementation.
    /// </summary>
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

    /// <summary>
    /// Executes provider fetch and converts provider failures into null results
    /// so the fallback chain can continue.
    /// </summary>
    private async Task<byte[]?> TryFetchAsync(IImageProvider provider, ImageGenerationRequest req, string label)
    {
        try { return await provider.FetchAsync(req); }
        catch (Exception ex)
        {
            logger.LogWarning("[ImageGen] {Label} threw: {Msg}", label, ex.Message[..Math.Min(120, ex.Message.Length)]);
            return null;
        }
    }

    /// <summary>
    /// Writes generated bytes to output and stores the same payload in cache.
    /// </summary>
    private async Task SaveAndCacheAsync(byte[] bytes, string outputPath, string cachePath)
    {
        await File.WriteAllBytesAsync(outputPath, bytes);
        await cache.SaveAsync(cachePath, bytes);
    }
}

