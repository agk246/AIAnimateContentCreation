namespace AIAnimateContentCreation.Agents.Video.Contracts;

public record VideoGenerationRequest(
    string Prompt,
    int SceneIndex = -1,
    string VideoMode = "short"
);
