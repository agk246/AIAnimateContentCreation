using AIAnimateContentCreation.Agents.Audio.Contracts;
using AIAnimateContentCreation.Agents.Narration.Contracts;

namespace AIAnimateContentCreation.Agents.Narration;

/// <summary>
/// Narration agent entrypoint used by controllers/workflows.
/// Owns narration orchestration: chunking, TTS generation, enhancement, merge, subtitle merge.
/// </summary>
public class NarrationAgentService(
    NarrationChunkerService chunker,
    INarrationTtsClient ttsClient,
    IAudioAgent audioAgent,
    ILogger<NarrationAgentService> logger) : INarrationAgent
{
    /// <summary>
    /// Generates narration audio for the provided script and returns the output path.
    /// </summary>
    public async Task<string> GenerateAndSaveAsync(NarrationGenerateRequest request)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.Narration))
            throw new ArgumentException("Narration text is required.", nameof(request.Narration));
        if (string.IsNullOrWhiteSpace(request.OutputPath))
            throw new ArgumentException("Output path is required.", nameof(request.OutputPath));

        var chunks = chunker.Chunk(request.Narration);
        if (chunks.Count == 0 || chunks.All(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("Narration chunking produced no valid chunks.");

        var sessionDir = Path.GetDirectoryName(request.OutputPath)!;
        var chunkPaths = new List<string>();

        logger.LogInformation(
            "[NarrationAgent] {Count} chunk(s) | voice={Voice} | lang={Lang} | file={File}",
            chunks.Count,
            request.Voice,
            request.Language,
            Path.GetFileName(request.OutputPath));

        try
        {
            // Step 1+2: TTS generation and per-chunk enhancement.
            for (int i = 0; i < chunks.Count; i++)
            {
                var chunkPath = Path.Combine(sessionDir, $"_chunk{i}_{Path.GetFileName(request.OutputPath)}");
                logger.LogInformation(
                    "[NarrationAgent] Chunk {I}/{Total}: \"{Preview}...\"",
                    i + 1,
                    chunks.Count,
                    chunks[i][..Math.Min(40, chunks[i].Length)]);

                await ttsClient.GenerateChunkAsync(chunks[i], chunkPath, request.Voice, request.Language);
                await audioAgent.EnhanceAsync(new AudioEnhanceRequest(chunkPath));
                chunkPaths.Add(chunkPath);
            }

            // Step 3: Merge chunk audio with natural silence spacing.
            var offsets = await audioAgent.MergeChunksAsync(
                new AudioMergeChunksRequest(chunkPaths, request.OutputPath));

            // Step 4: Merge word-level timings with computed chunk offsets.
            await audioAgent.MergeSubtitlesAsync(
                new AudioMergeSubtitlesRequest(chunkPaths, request.OutputPath, offsets));

            return request.OutputPath;
        }
        finally
        {
            // Cleanup temporary chunk artifacts after final narration output is written.
            foreach (var path in chunkPaths)
            {
                if (File.Exists(path)) File.Delete(path);
                var subs = Path.ChangeExtension(path, ".subs.json");
                if (File.Exists(subs)) File.Delete(subs);
            }
        }
    }
}
