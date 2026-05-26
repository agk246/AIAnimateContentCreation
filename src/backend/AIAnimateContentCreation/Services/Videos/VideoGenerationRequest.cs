namespace AIAnimateContentCreation.Services.Videos;

public record VideoGenerationRequest(
    string Prompt,
    int SceneIndex = -1
);
