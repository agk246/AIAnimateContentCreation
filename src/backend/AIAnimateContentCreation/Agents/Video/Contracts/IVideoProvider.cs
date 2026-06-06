namespace AIAnimateContentCreation.Agents.Video.Contracts;

public interface IVideoProvider
{
    string Name { get; }
    Task<byte[]> FetchAsync(VideoGenerationRequest request);
}
