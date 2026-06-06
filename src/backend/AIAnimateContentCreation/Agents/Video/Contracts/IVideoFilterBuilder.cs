using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Video.Contracts;

/// <summary>
/// Builds FFmpeg video filter chains for scene clip rendering.
/// </summary>
public interface IVideoFilterBuilder
{
    /// <summary>
    /// Resolves best available font path for the requested language.
    /// </summary>
    string? ResolveFontPath(string language = "english");

    /// <summary>
    /// Builds the full filter expression for a scene clip.
    /// </summary>
    string BuildVideoFilter(
        SceneClipData scene,
        string? fontPath,
        double audioDuration,
        int sceneIndex = 0,
        BrandConfig? brand = null,
        string videoMode = "short");
}
