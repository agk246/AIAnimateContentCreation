using AIAnimateContentCreation.Agents.Audio.Contracts;

namespace AIAnimateContentCreation.Agents.Audio;

/// <summary>
/// Audio agent that wraps low-level narration audio processing services.
/// Keeps orchestration callers independent from concrete FFmpeg helpers.
/// </summary>
public class AudioAgentService(
    AudioEnhancementService enhancementService,
    AudioMergeService mergeService) : IAudioAgent
{
    /// <summary>
    /// Runs broadcast-style enhancement filters on a single narration file.
    /// </summary>
    public Task EnhanceAsync(AudioEnhanceRequest request)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.AudioPath))
            throw new ArgumentException("Audio path is required.", nameof(request.AudioPath));
        if (!File.Exists(request.AudioPath))
            throw new FileNotFoundException("Audio file not found.", request.AudioPath);
        return enhancementService.EnhanceAsync(request.AudioPath);
    }

    /// <summary>
    /// Merges chunk audio files and returns start offsets for subtitle alignment.
    /// </summary>
    public Task<List<double>> MergeChunksAsync(AudioMergeChunksRequest request)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (request.ChunkPaths is null || request.ChunkPaths.Count == 0)
            throw new ArgumentException("At least one chunk path is required.", nameof(request.ChunkPaths));
        if (string.IsNullOrWhiteSpace(request.OutputPath))
            throw new ArgumentException("Output path is required.", nameof(request.OutputPath));
        return mergeService.MergeChunksAsync(request.ChunkPaths, request.OutputPath);
    }

    /// <summary>
    /// Merges per-chunk subtitle sidecars into one output subtitle timeline.
    /// </summary>
    public Task MergeSubtitlesAsync(AudioMergeSubtitlesRequest request)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (request.ChunkAudioPaths is null || request.ChunkAudioPaths.Count == 0)
            throw new ArgumentException("At least one chunk audio path is required.", nameof(request.ChunkAudioPaths));
        if (string.IsNullOrWhiteSpace(request.OutputAudioPath))
            throw new ArgumentException("Output audio path is required.", nameof(request.OutputAudioPath));
        if (request.Offsets is null)
            throw new ArgumentException("Offsets are required.", nameof(request.Offsets));
        return mergeService.MergeSubtitlesAsync(request.ChunkAudioPaths, request.OutputAudioPath, request.Offsets);
    }
}
