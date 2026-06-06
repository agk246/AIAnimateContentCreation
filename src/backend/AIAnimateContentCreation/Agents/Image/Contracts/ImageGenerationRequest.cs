namespace AIAnimateContentCreation.Agents.Image.Contracts;

public sealed record ImageGenerationRequest(
    string Prompt,
    string OutputPath,
    string Model,
    int    SceneIndex   = -1,
    string AspectRatio  = "9:16",
    bool   SafeSearch   = true);


