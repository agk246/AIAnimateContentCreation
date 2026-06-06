namespace AIAnimateContentCreation.Agents.Video.Contracts;

/// <summary>
/// Agent contract for core video assembly/media utility operations.
/// </summary>
public interface IVideoAgent
{
    Task CreateBrandCardAsync(VideoCreateBrandCardRequest request);
    Task FitToSceneAsync(VideoFitToSceneRequest request);
    Task ExtractThumbnailAsync(VideoExtractThumbnailRequest request);
    Task CreatePreviewVideoFromImageAsync(VideoCreatePreviewRequest request);
    Task NormalizeSceneVideoAsync(VideoNormalizeSceneRequest request);
    Task<VideoCreateSilentAudioResponse> CreateSilentAudioAsync(VideoCreateSilentAudioRequest request);
    Task<VideoCreatePlaceholderImageResponse> CreatePlaceholderImageAsync(VideoCreatePlaceholderImageRequest request);
    Task<VideoAssembleResponse> CreateAsync(VideoAssembleRequest request);
}
