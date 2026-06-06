namespace AIAnimateContentCreation.Agents.Narration.Contracts;

/// <summary>
/// Request payload for narration audio generation.
/// </summary>
public sealed record NarrationGenerateRequest(
    string Narration,
    string OutputPath,
    string Voice,
    string Language = "english");
