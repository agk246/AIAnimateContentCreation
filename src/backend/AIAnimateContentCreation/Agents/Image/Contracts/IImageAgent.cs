namespace AIAnimateContentCreation.Agents.Image.Contracts;

/// <summary>
/// Image generation agent contract used by controllers and workflow services.
/// </summary>
public interface IImageAgent
{
    Task<string> GenerateAndSaveAsync(
        string prompt,
        string outputPath,
        string model,
        int sceneIndex = -1,
        string aspectRatio = "9:16");
}
