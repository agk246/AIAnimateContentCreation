namespace AIAnimateContentCreation.Services.Videos;

public interface IVideoProvider
{
    string Name { get; }
    Task<byte[]> FetchAsync(VideoGenerationRequest request);
}
