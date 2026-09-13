using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Video.Contracts;

/// <summary>
/// Request for creating a branded end card image.
/// </summary>
public sealed record VideoCreateBrandCardRequest(string OutputPath, string LogoPath);

/// <summary>
/// Request for fitting an image to target scene dimensions.
/// </summary>
public sealed record VideoFitToSceneRequest(string ImagePath, int Width = 1080, int Height = 1920, bool Contain = false);

/// <summary>
/// Request for extracting a thumbnail from a video.
/// </summary>
public sealed record VideoExtractThumbnailRequest(string VideoPath, string ThumbPath);

/// <summary>
/// Request for creating a short preview video from an image.
/// Supported mode aliases:
///  - `short`, `instagram_reel`, `9:16` => 1080x1920
///  - `full_explainer`, `youtube`, `16:9` => 1920x1080
///  - `instagram_feed`, `1:1` => 1080x1080
///  - `portrait_3x4`, `3:4` => 1080x1440
/// </summary>
public sealed record VideoCreatePreviewRequest(string ImagePath, string VideoPath, string VideoMode = "short", int Seconds = 4);

/// <summary>
/// Request for normalizing source scene video to target format/duration.
/// See <see cref="VideoCreatePreviewRequest"/> for supported VideoMode aliases.
/// </summary>
public sealed record VideoNormalizeSceneRequest(string InputVideoPath, string OutputVideoPath, string VideoMode = "short", int Seconds = 8);

/// <summary>
/// Request for creating silent audio.
/// </summary>
public sealed record VideoCreateSilentAudioRequest(string OutputPath, int DurationSeconds = 4);

/// <summary>
/// Response containing created silent audio path.
/// </summary>
public sealed record VideoCreateSilentAudioResponse(string OutputPath);

/// <summary>
/// Request for creating placeholder image for a scene index.
/// </summary>
public sealed record VideoCreatePlaceholderImageRequest(
    string OutputPath,
    int SceneIndex,
    int Width = 1080,
    int Height = 1920);

/// <summary>
/// Response containing placeholder image path.
/// </summary>
public sealed record VideoCreatePlaceholderImageResponse(string OutputPath);

/// <summary>
/// Request for assembling final video from scene clips.
/// See <see cref="VideoCreatePreviewRequest"/> for supported VideoMode aliases.
/// </summary>
public sealed record VideoAssembleRequest(List<SceneClipData> Scenes, string OutputPath, string VideoMode = "short");

/// <summary>
/// Response containing final assembled video path.
/// </summary>
public sealed record VideoAssembleResponse(string OutputPath);
