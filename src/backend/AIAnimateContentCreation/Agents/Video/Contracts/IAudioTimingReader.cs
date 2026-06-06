namespace AIAnimateContentCreation.Agents.Video.Contracts;

/// <summary>
/// Reads timing metadata for scene audio tracks.
/// </summary>
public interface IAudioTimingReader
{
    /// <summary>
    /// Returns best-effort audio duration in seconds, or 0 when unknown.
    /// </summary>
    Task<double> GetAudioDurationAsync(string audioPath);
}
