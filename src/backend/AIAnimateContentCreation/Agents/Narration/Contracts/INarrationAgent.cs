namespace AIAnimateContentCreation.Agents.Narration.Contracts;

/// <summary>
/// Narration agent contract for generating narration audio files.
/// </summary>
public interface INarrationAgent
{
    Task<string> GenerateAndSaveAsync(NarrationGenerateRequest request);
}
