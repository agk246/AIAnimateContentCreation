using System.Text.RegularExpressions;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.Video.Contracts;
using AIAnimateContentCreation.Agents.Video.Providers;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Orchestrates video provider selection and fallback with caching.
/// Flow: Pexels video -> Pixabay video -> failure.
/// </summary>
public class VideoAssetGenerationService(
    AssetCacheService cache,
    PexelsVideoProvider pexels,
    PixabayVideoProvider pixabay,
    ILogger<VideoAssetGenerationService> logger)
{
    private static readonly HashSet<string> VideoStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a","an","the","of","for","to","in","on","at","with","and","or","but","this","that",
        "scene","image","photo","illustration","visual","showing","depicting","about",
        "cartoon","anime","drawing","render","poster","graphic","cute","friendly",
        "cat","cats","kitten","kittens","pet","pets","animal","animals","puppy","dog","dogs"
    };

    public async Task<string> GenerateAndSaveAsync(string prompt, string outputPath, int sceneIndex = -1, string videoMode = "short")
    {
        var query = BuildVideoSearchQuery(prompt);
        var normalizedMode = VideoFormatProfile.Normalize(videoMode);
        var cachePath = cache.GetCachePath($"{normalizedMode}-{query}", "stock-video", ".mp4", sceneIndex);
        if (File.Exists(cachePath) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath)).TotalDays < 7)
        {
            File.Copy(cachePath, outputPath, overwrite: true);
            return outputPath;
        }

        var request = new VideoGenerationRequest(query, sceneIndex, normalizedMode);
        var providers = new IVideoProvider[] { pexels, pixabay };
        Exception? last = null;

        foreach (var provider in providers)
        {
            try
            {
                var bytes = await provider.FetchAsync(request);
                if (bytes.Length == 0)
                    throw new InvalidOperationException($"{provider.Name} returned an empty video payload.");

                var outputDir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrWhiteSpace(outputDir))
                    Directory.CreateDirectory(outputDir);

                await File.WriteAllBytesAsync(outputPath, bytes);
                await cache.SaveAsync(cachePath, bytes);
                return outputPath;
            }
            catch (Exception ex)
            {
                last = ex;
                logger.LogWarning("[VideoGen] {Provider} failed for '{Query}': {Error}", provider.Name, query, ex.Message);
            }
        }

        throw new InvalidOperationException($"All video providers failed for '{query}'. Last error: {last?.Message}");
    }

    private static string BuildVideoSearchQuery(string prompt)
    {
        var tokens = Regex.Split(prompt.ToLowerInvariant(), @"[^a-z0-9]+")
            .Where(t => t.Length > 2 && !VideoStopWords.Contains(t))
            .Take(10)
            .ToArray();

        if (tokens.Length == 0) return "technology explainer real footage cinematic motion";

        if (IsTechnicalQuery(tokens))
        {
            var focus = tokens
                .Where(t => t is not ("technology" or "interaction" or "information" or "relevant"))
                .Take(4);
            return string.Join(" ", new[]
            {
                "software dashboard",
                string.Join(" ", focus),
                "computer screen interface"
            }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }

        return string.Join(" ", tokens) + " real footage";
    }

    private static bool IsTechnicalQuery(IEnumerable<string> tokens)
    {
        var set = tokens.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return set.Overlaps(new[]
        {
            "ai", "chatbot", "rag", "retrieval", "metadata", "filtering", "filter",
            "database", "vector", "embedding", "query", "search", "dashboard", "api", "json", "llm"
        });
    }
}
