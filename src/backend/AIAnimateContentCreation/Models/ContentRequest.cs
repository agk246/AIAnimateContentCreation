namespace AIAnimateContentCreation.Models;

/// <summary>A single turn in a raw-content chat refinement conversation.</summary>
public record ChatTurn(string Role, string Content);  // Role: "user" | "assistant"

// —— Scene outline flow ——————————————————————————————————————————————————————

public record ExtractKeyPointsRequest(string Topic, string Content);
public record ExtractKeyPointsResponse(List<string> KeyPoints);

public record SceneOutlineItem(int SceneNumber, string Role, string Description);

public record GenerateOutlineRequest(
    string Topic,
    string Content,
    List<string> SelectedKeyPoints,
    string Template = "",          // "tutorial" | "news" | "explainer" | "story" | ""
    int SceneCount = 0,
    int TargetDurationSecs = 0,
    string VideoMode = "short",
    string VideoRatio = "");

public record GenerateOutlineResponse(List<SceneOutlineItem> Outline);

public record GenerateFromOutlineRequest(
    string Topic,
    string Content,
    List<SceneOutlineItem> Outline,
    string ContentTone  = "educational",
    string Language     = "english",
    string ImageModel   = "cinematic",
    int TargetDurationSecs = 0,
    string VideoMode = "short",
    string VideoRatio = "");

public record RefineSceneRequest(
    string Topic,
    string Role,
    string CurrentNarration,
    string UserMessage);

public record RefineSceneResponse(string Narration, string VisualDescription);

/// <summary>Request body for POST /api/content/chat-refine.</summary>
public record ChatRefineRequest(
    string Topic,
    string CurrentContent,
    string UserMessage,
    List<ChatTurn> History);

/// <summary>Response from POST /api/content/chat-refine.</summary>
public record ChatRefineResponse(string Reply);

public record ContentRequest(
    string Topic,
    string ImageModel = "pexels",
    string Voice = "echo",
    /// <summary>
    /// Fixed number of scenes requested by the client.
    /// Pass 0 (or omit) to let the planner derive scene count from
    /// <see cref="TargetDurationSecs"/> and topic complexity.
    /// </summary>
    int SceneCount = 0,
    string ContentTone = "educational",
    string Language = "english",
    string VideoMode = "short",
    /// <summary>Target video length in seconds. Drives planner-mode scene count. Default 240 (4 min).</summary>
    int TargetDurationSecs = 0,
    bool UseResearch = true,
    string CustomResearchContext = "",  // pre-built context from selected news articles - bypasses research agent
    string SourceNewsUrl = "",          // original news article URL - used to fetch OG image for Hook scene
    string NewsVisualStyle = "",        // news-only: "editorial-realistic" | "studio-explainer"
    string VideoRatio = ""              // preferred user-facing ratio: "9:16" | "16:9" | "1:1" | "3:4"
);
