namespace AIAnimateContentCreation.Services.Images;

/// <summary>One scene's image generation task fed into the parallel orchestrator.</summary>
public sealed record SceneImageWork(
    int    SceneIndex,
    string Prompt,
    string OutputPath,
    string Model,
    string Role = "");
