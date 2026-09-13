using AIAnimateContentCreation.Agents.Video.Contracts;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Video;

/// <summary>
/// Video agent wrapper over <see cref="VideoCreationService"/>.
/// </summary>
public sealed class VideoAgentService(VideoCreationService videoCreationService) : IVideoAgent
{
    public Task CreateBrandCardAsync(VideoCreateBrandCardRequest request)
        => videoCreationService.CreateBrandCardAsync(request.OutputPath, request.LogoPath);

    public Task FitToSceneAsync(VideoFitToSceneRequest request)
        => videoCreationService.FitToSceneAsync(request.ImagePath, request.Width, request.Height, request.Contain);

    public Task ExtractThumbnailAsync(VideoExtractThumbnailRequest request)
        => videoCreationService.ExtractThumbnailAsync(request.VideoPath, request.ThumbPath);

    public Task CreatePreviewVideoFromImageAsync(VideoCreatePreviewRequest request)
        => videoCreationService.CreatePreviewVideoFromImageAsync(request.ImagePath, request.VideoPath, request.VideoMode, request.Seconds);

    public Task NormalizeSceneVideoAsync(VideoNormalizeSceneRequest request)
        => videoCreationService.NormalizeSceneVideoAsync(request.InputVideoPath, request.OutputVideoPath, request.VideoMode, request.Seconds);

    public async Task<VideoCreateSilentAudioResponse> CreateSilentAudioAsync(VideoCreateSilentAudioRequest request)
    {
        var outputPath = await videoCreationService.CreateSilentAudioAsync(request.OutputPath, request.DurationSeconds);
        return new VideoCreateSilentAudioResponse(outputPath);
    }

    public async Task<VideoCreatePlaceholderImageResponse> CreatePlaceholderImageAsync(VideoCreatePlaceholderImageRequest request)
    {
        var outputPath = await videoCreationService.CreatePlaceholderImageAsync(
            request.OutputPath,
            request.SceneIndex,
            request.Width,
            request.Height);
        return new VideoCreatePlaceholderImageResponse(outputPath);
    }

    public async Task<VideoAssembleResponse> CreateAsync(VideoAssembleRequest request)
    {
        var outputPath = await videoCreationService.CreateAsync(request.Scenes, request.OutputPath, request.VideoMode);
        return new VideoAssembleResponse(outputPath);
    }
}
