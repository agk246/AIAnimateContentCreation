using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using AIAnimateContentCreation.Services.Narration;
using Microsoft.Extensions.Logging;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Orchestrates the narration pipeline:
///   NarrationChunkerService  → split script into sentence chunks
///   TTS (edge-tts / SAPI / OpenAI) → generate audio per chunk
///   AudioEnhancementService  → broadcast-quality FFmpeg post-processing per chunk
///   AudioMergeService        → concat chunks with silence + merge subtitle timings
/// </summary>
public class VoiceNarrationService(
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    EdgeTtsService edgeTts,
    IServiceProvider serviceProvider,
    NarrationChunkerService chunker,
    AudioEnhancementService enhancer,
    AudioMergeService merger,
    ILogger<VoiceNarrationService> logger)
{
    public async Task<string> GenerateAndSaveAsync(
        string narration, string outputPath, string voice, string language = "english")
    {
        var chunks     = chunker.Chunk(narration);
        var sessionDir = Path.GetDirectoryName(outputPath)!;
        var chunkPaths = new List<string>();

        logger.LogInformation("[VoiceNarration] {Count} chunk(s) | voice={Voice} | lang={Lang} | file={File}",
            chunks.Count, voice, language, Path.GetFileName(outputPath));

        try
        {
            // ── Step 1 + 2: TTS → enhance each chunk independently ────────────
            for (int i = 0; i < chunks.Count; i++)
            {
                var chunkPath = Path.Combine(sessionDir, $"_chunk{i}_{Path.GetFileName(outputPath)}");
                logger.LogInformation("[VoiceNarration] Chunk {I}/{Total}: \"{Preview}…\"",
                    i + 1, chunks.Count, chunks[i][..Math.Min(40, chunks[i].Length)]);
                await GenerateChunkAsync(chunks[i], chunkPath, voice, language);
                await enhancer.EnhanceAsync(chunkPath);
                chunkPaths.Add(chunkPath);
            }

            // ── Step 3: Merge with silence between chunks ─────────────────────
            var offsets = await merger.MergeChunksAsync(chunkPaths, outputPath);

            // ── Step 4: Merge word-level subtitle timings with offsets ─────────
            await merger.MergeSubtitlesAsync(chunkPaths, outputPath, offsets);

            return outputPath;
        }
        finally
        {
            foreach (var path in chunkPaths)
            {
                if (File.Exists(path)) File.Delete(path);
                var subs = Path.ChangeExtension(path, ".subs.json");
                if (File.Exists(subs)) File.Delete(subs);
            }
        }
    }

    // ── Chunk TTS dispatch ────────────────────────────────────────────────────

    private static readonly HashSet<string> EnglishVariants =
        new(StringComparer.OrdinalIgnoreCase) { "english", "english-indian" };

    private async Task GenerateChunkAsync(
        string text, string outputPath, string voice, string language)
    {
        var isEnglish = EnglishVariants.Contains(language);
        var ttsModel  = isEnglish ? (config["OpenAI:VoiceModel"] ?? "edge-tts") : "edge-tts";

        if (ttsModel.Equals("sapi", StringComparison.OrdinalIgnoreCase))
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("SAPI TTS is only supported on Windows.");
            var sapiTts = serviceProvider.GetRequiredService<SapiTtsService>();
            await GenerateWithSapiAsync(sapiTts, text, outputPath, voice);
            return;
        }

        if (ttsModel.Equals("edge-tts", StringComparison.OrdinalIgnoreCase))
        {
            await edgeTts.GenerateAndSaveAsync(text, outputPath, voice, language);
            return;
        }

        // OpenAI TTS
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.StartsWith("__set_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("OpenAI API key not configured.");

        var requestBody = new { model = ttsModel, input = text, voice };
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var json     = JsonSerializer.Serialize(requestBody);
        var content  = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await client.PostAsync("https://api.openai.com/v1/audio/speech", content);

        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException(
                $"TTS generation failed [{voice}] ({(int)response.StatusCode}): {err}");
        }

        await File.WriteAllBytesAsync(outputPath, await response.Content.ReadAsByteArrayAsync());
    }

    [SupportedOSPlatform("windows")]
    private static Task GenerateWithSapiAsync(
        SapiTtsService sapiTts, string text, string outputPath, string voice) =>
        sapiTts.GenerateAndSaveAsync(text, outputPath, voice);
}
