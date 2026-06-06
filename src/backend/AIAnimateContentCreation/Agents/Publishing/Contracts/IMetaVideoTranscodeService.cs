namespace AIAnimateContentCreation.Agents.Publishing.Contracts;

/// <summary>
/// Shared Meta-platform video probing and transcode operations.
/// </summary>
public interface IMetaVideoTranscodeService
{
    /// <summary>
    /// Transcodes input to Instagram Reels compatible output and returns output path.
    /// </summary>
    Task<string> TranscodeForInstagramAsync(string inputPath);

    /// <summary>
    /// Transcodes input to Facebook Page video compatible output and returns output path.
    /// </summary>
    Task<string> TranscodeForFacebookAsync(string inputPath);

    /// <summary>
    /// Probes media duration in seconds using ffprobe; returns fallback value on failure.
    /// </summary>
    Task<double> ProbeDurationAsync(string videoPath, double fallbackSeconds = 30);
}
