namespace AIAnimateContentCreation.Agents.Image.Contracts;

/// <summary>
/// Contract for every image provider (Pexels, Unsplash, Pixabay, Pollinations, OpenAI).
/// Each implementation fetches raw image bytes from its own API.
/// File I/O, caching and validation are handled by the orchestrating ImageAgentService.
/// </summary>
public interface IImageProvider
{
    /// <summary>Fetch image bytes for the given request. Throws on failure.</summary>
    Task<byte[]> FetchAsync(ImageGenerationRequest request);
}


