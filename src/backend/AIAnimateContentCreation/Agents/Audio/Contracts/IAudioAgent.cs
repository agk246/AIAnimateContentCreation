namespace AIAnimateContentCreation.Agents.Audio.Contracts;

/// <summary>
/// Audio agent contract for enhancement and merge operations.
/// </summary>
public interface IAudioAgent
{
    Task EnhanceAsync(AudioEnhanceRequest request);
    Task<List<double>> MergeChunksAsync(AudioMergeChunksRequest request);
    Task MergeSubtitlesAsync(AudioMergeSubtitlesRequest request);
}
