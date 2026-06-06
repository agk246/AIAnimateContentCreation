namespace AIAnimateContentCreation.Agents.Video.Contracts;

/// <summary>
/// Resolves external video-tool binaries used by video assembly services.
/// </summary>
public interface IVideoToolResolver
{
    /// <summary>
    /// Resolves the ffmpeg executable path or throws when not found.
    /// </summary>
    string ResolveFfmpegPath();

    /// <summary>
    /// Resolves the ffprobe executable path when available.
    /// Returns null when ffprobe is not discoverable.
    /// </summary>
    string? ResolveFfprobePath();
}
