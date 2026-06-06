namespace AIAnimateContentCreation.Agents.Narration.Contracts;

/// <summary>
/// Generates audio for a single narration chunk using the configured TTS provider.
/// </summary>
public interface INarrationTtsClient
{
    Task GenerateChunkAsync(string text, string outputPath, string voice, string language);
}
