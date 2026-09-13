using System.Text.Json.Serialization;
using AIAnimateContentCreation.Agents.FactChecker.Contracts;

namespace AIAnimateContentCreation.Models;

public class VideoResponse
{
    [JsonPropertyName("video_url")]
    public string VideoUrl { get; set; } = string.Empty;

    [JsonPropertyName("scene_image_urls")]
    public List<string> SceneImageUrls { get; set; } = [];

    [JsonPropertyName("content")]
    public ContentResponse Content { get; set; } = new();
}

// ── Prepare step ─────────────────────────────────────────────────────────────

public class ScenePreviewData
{
    [JsonPropertyName("scene_index")]
    public int SceneIndex { get; set; }

    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("narration")]
    public string Narration { get; set; } = string.Empty;

    [JsonPropertyName("image_url")]
    public string ImageUrl { get; set; } = string.Empty;

    [JsonPropertyName("scene_video_url")]
    public string? SceneVideoUrl { get; set; }

    [JsonPropertyName("has_diagram")]
    public bool HasDiagram { get; set; }

    [JsonPropertyName("is_reference_image")]
    public bool IsReferenceImage { get; set; }

    [JsonPropertyName("image_model")]
    public string ImageModel { get; set; } = string.Empty;

    [JsonPropertyName("scene_display_text")]
    public string SceneDisplayText { get; set; } = string.Empty;

    [JsonPropertyName("stock_search_query")]
    public string StockSearchQuery { get; set; } = string.Empty;

    [JsonPropertyName("scene_category")]
    public string SceneCategory { get; set; } = string.Empty;

    [JsonPropertyName("visible_object_count")]
    public int VisibleObjectCount { get; set; }

    [JsonPropertyName("abstract_word_count")]
    public int AbstractWordCount { get; set; }

    [JsonPropertyName("is_searchable")]
    public bool IsSearchable { get; set; }
}

public class PrepareResponse
{
    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("scenes")]
    public List<ScenePreviewData> Scenes { get; set; } = [];

    [JsonPropertyName("content")]
    public ContentResponse Content { get; set; } = new();

    /// <summary>Warnings raised by the scene validation layer. Empty = all scenes passed.</summary>
    [JsonPropertyName("validation_warnings")]
    public List<SceneValidationWarning> ValidationWarnings { get; set; } = [];

    /// <summary>Per-scene semantic alignment checks (core idea -> narration -> visuals).</summary>
    [JsonPropertyName("scene_accuracy_checks")]
    public List<AIAnimateContentCreation.Models.Pipeline.SceneAccuracyCheck> SceneAccuracyChecks { get; set; } = [];

    /// <summary>0–100 quality score from QualityAnalyzerService. Null when pipeline was not used.</summary>
    [JsonPropertyName("quality_score")]
    public int? QualityScore { get; set; }

    /// <summary>Whether the quality score passes the minimum threshold (>= 70).</summary>
    [JsonPropertyName("quality_passed")]
    public bool? QualityPassed { get; set; }

    /// <summary>Ordered log of pipeline stages executed for this request.</summary>
    [JsonPropertyName("pipeline_log")]
    public List<string> PipelineLog { get; set; } = [];

    [JsonPropertyName("fact_verification_flags")]
    public List<string> FactVerificationFlags { get; set; } = [];

    [JsonPropertyName("scene_claim_checks")]
    public List<SceneClaimCheck> SceneClaimChecks { get; set; } = [];

    [JsonPropertyName("research_used")]
    public bool ResearchUsed { get; set; }

    [JsonPropertyName("research_facts_found")]
    public int ResearchFactsFound { get; set; }

    [JsonPropertyName("research_sources")]
    public List<string> ResearchSources { get; set; } = [];

    [JsonPropertyName("research_context")]
    public string ResearchContext { get; set; } = string.Empty;

    [JsonPropertyName("research_urls")]
    public List<ResearchUrl> ResearchUrls { get; set; } = [];
}

// ── Research result ───────────────────────────────────────────────────────────

/// <summary>GPT-4o Vision analysis of an uploaded image.</summary>
public class ImageAnalysisResult
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("topic")]
    public string Topic { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("key_concepts")]
    public List<string> KeyConcepts { get; set; } = [];

    [JsonPropertyName("detailed_explanation")]
    public string DetailedExplanation { get; set; } = string.Empty;

    [JsonPropertyName("suggested_tone")]
    public string SuggestedTone { get; set; } = "educational";

    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("is_architecture_diagram")]
    public bool IsArchitectureDiagram { get; set; }

    [JsonPropertyName("diagram_description")]
    public string DiagramDescription { get; set; } = string.Empty;
}

// ── Image session (stored after analyze-image, used by prepare-from-image-session) ──

public class ImageSessionEntry
{
    public string ImageSessionId { get; set; } = string.Empty;
    public ImageAnalysisResult Analysis { get; set; } = new();
    public int SuggestedSceneCount { get; set; }
    public int SuggestedDurationSecs { get; set; }
    public string SuggestedTone { get; set; } = "educational";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AnalyzeImageResponse
{
    [JsonPropertyName("image_session_id")]
    public string ImageSessionId { get; set; } = string.Empty;

    [JsonPropertyName("analysis")]
    public ImageAnalysisResult Analysis { get; set; } = new();

    [JsonPropertyName("suggested_scene_count")]
    public int SuggestedSceneCount { get; set; }

    [JsonPropertyName("suggested_duration_secs")]
    public int SuggestedDurationSecs { get; set; }

    [JsonPropertyName("suggested_tone")]
    public string SuggestedTone { get; set; } = "educational";
}

public class PrepareFromContentRequest
{
    [JsonPropertyName("content")]
    public ContentResponse Content { get; set; } = new();

    [JsonPropertyName("topic")]
    public string Topic { get; set; } = string.Empty;

    [JsonPropertyName("voice")]
    public string Voice { get; set; } = "echo";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "english";

    [JsonPropertyName("image_model")]
    public string ImageModel { get; set; } = "cinematic";

    [JsonPropertyName("video_mode")]
    public string VideoMode { get; set; } = "short";

    [JsonPropertyName("video_ratio")]
    public string VideoRatio { get; set; } = string.Empty;

    [JsonPropertyName("content_tone")]
    public string ContentTone { get; set; } = string.Empty;

    [JsonPropertyName("source_news_url")]
    public string SourceNewsUrl { get; set; } = string.Empty;

    [JsonPropertyName("news_visual_style")]
    public string NewsVisualStyle { get; set; } = string.Empty;
}

public class GenerateReferenceImageRequest
{
    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = string.Empty;
}

public class ReferenceImageResponse
{
    [JsonPropertyName("reference_image_id")]
    public string ReferenceImageId { get; set; } = string.Empty;

    [JsonPropertyName("image_url")]
    public string ImageUrl { get; set; } = string.Empty;
}

public class ContentOnlyGenerateResponse
{
    [JsonPropertyName("content")]
    public ContentResponse Content { get; set; } = new();

    [JsonPropertyName("research_used")]
    public bool ResearchUsed { get; set; }

    [JsonPropertyName("research_facts_found")]
    public int ResearchFactsFound { get; set; }

    [JsonPropertyName("research_sources")]
    public List<string> ResearchSources { get; set; } = [];

    [JsonPropertyName("research_context")]
    public string ResearchContext { get; set; } = string.Empty;
}

public class PrepareFromImageSessionRequest
{
    [JsonPropertyName("image_session_id")]
    public string ImageSessionId { get; set; } = string.Empty;

    [JsonPropertyName("tone")]
    public string Tone { get; set; } = "educational";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "english";

    [JsonPropertyName("voice")]
    public string Voice { get; set; } = "echo";

    [JsonPropertyName("image_model")]
    public string ImageModel { get; set; } = "studio-3d";

    [JsonPropertyName("video_mode")]
    public string VideoMode { get; set; } = "short";

    [JsonPropertyName("video_ratio")]
    public string VideoRatio { get; set; } = string.Empty;

    [JsonPropertyName("target_duration_secs")]
    public int TargetDurationSecs { get; set; } = 0; // 0 = derive from video mode

    [JsonPropertyName("scene_count")]
    public int? SceneCount { get; set; }  // null = auto-derive from image steps

    [JsonPropertyName("user_instruction")]
    public string? UserInstruction { get; set; }
}

// ── Regenerate / Assemble requests ───────────────────────────────────────────

public class RegenerateImageRequest
{
    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("scene_index")]
    public int SceneIndex { get; set; }
}

public class AssembleRequest
{
    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;

    /// <summary>
    /// Optional subset of scene indices to include. Null = include all scenes.
    /// Used by the "Reduce scenes" action in the pre-assemble popup.
    /// </summary>
    [JsonPropertyName("keep_scene_indices")]
    public List<int>? KeepSceneIndices { get; set; }

    /// <summary>
    /// When true, deletes any existing video.mp4 for this session and re-encodes from scratch.
    /// Used by the "Re-edit &amp; Re-generate" flow so the idempotency guard is bypassed.
    /// </summary>
    [JsonPropertyName("force")]
    public bool Force { get; set; } = false;
}

public class RegenerateImageResponse
{
    [JsonPropertyName("image_url")]
    public string ImageUrl { get; set; } = string.Empty;

    [JsonPropertyName("scene_video_url")]
    public string? SceneVideoUrl { get; set; }
}

public class LatestSessionResponse
{
    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public ContentResponse Content { get; set; } = new();

    [JsonPropertyName("scenes")]
    public List<ScenePreviewData> Scenes { get; set; } = [];

    [JsonPropertyName("video_url")]
    public string? VideoUrl { get; set; }

    [JsonPropertyName("scene_image_urls")]
    public List<string> SceneImageUrls { get; set; } = [];

    [JsonPropertyName("video_mode")]
    public string VideoMode { get; set; } = "short";

    [JsonPropertyName("video_ratio")]
    public string VideoRatio { get; set; } = "9:16";

    [JsonPropertyName("research_context")]
    public string ResearchContext { get; set; } = string.Empty;

    [JsonPropertyName("research_sources")]
    public List<string> ResearchSources { get; set; } = [];

    [JsonPropertyName("research_facts_found")]
    public int ResearchFactsFound { get; set; }

    [JsonPropertyName("research_urls")]
    public List<ResearchUrl> ResearchUrls { get; set; } = [];
}

// ── Session data (persisted to disk between Prepare and Assemble) ─────────────

public class SessionSceneData
{
    public int SceneIndex { get; set; }
    public string Role { get; set; } = string.Empty;
    public string Narration { get; set; } = string.Empty;
    public string StockSearchQuery { get; set; } = string.Empty;
    public string AiImagePrompt { get; set; } = string.Empty;
    public string ImageModel { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public string AudioPath { get; set; } = string.Empty;
    public string Language { get; set; } = "english";
    public bool IsHook { get; set; }
    public int RegenerationCount { get; set; }
    /// <summary>Absolute path to the randomly-selected brand logo composited onto the last scene. Null = not applied.</summary>
    public string? BrandLogoPath { get; set; }
    /// <summary>True when the source image was rendered by the diagram engine (not a stock photo). Used to skip zoompan.</summary>
    public bool HasDiagram { get; set; }
    /// <summary>True when the user uploaded a custom image for this scene. Asset generation will skip AI image for this scene.</summary>
    public bool HasUserUpload { get; set; }
    /// <summary>Diagram type from the pipeline (e.g. "mermaid", "chart"). Stored so GenerateAssets can render it deferred.</summary>
    public string DiagramType { get; set; } = string.Empty;
    /// <summary>Diagram source code from the pipeline. Stored for deferred rendering in GenerateAssets.</summary>
    public string DiagramCode { get; set; } = string.Empty;
    /// <summary>8-12 word caption generated by GPT, shown under the scene card image.</summary>
    public string SceneDisplayText { get; set; } = string.Empty;
    /// <summary>Storyboard visual classification that drives asset strategy.</summary>
    public string VisualType { get; set; } = string.Empty;
    /// <summary>What must be visible on screen for this scene.</summary>
    public string VisualIntent { get; set; } = string.Empty;
    /// <summary>On-screen short text/callout for the scene.</summary>
    public string ScreenText { get; set; } = string.Empty;
    /// <summary>Motion plan (zoom/pan/hold) for the scene.</summary>
    public string Motion { get; set; } = string.Empty;
    /// <summary>Transition into this scene.</summary>
    public string Transition { get; set; } = string.Empty;
}

// ── Generate assets request ───────────────────────────────────────────────────

/// <summary>Request body for POST /api/video/generate-assets (phase 2 of the two-step flow).</summary>
public class GenerateAssetsRequest
{
    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;
}

public class SessionData
{
    public string SessionId { get; set; } = string.Empty;
    public string Topic { get; set; } = string.Empty;
    public string Voice { get; set; } = "echo";
    public string Language { get; set; } = "english";
    public string VideoMode { get; set; } = "short";
    /// <summary>User-facing ratio selected at request time (e.g. 9:16, 16:9, 1:1, 3:4).</summary>
    public string VideoRatio { get; set; } = "9:16";
    public string RequestedImageModel { get; set; } = "cinematic";
    public string ContentTone { get; set; } = string.Empty;
    public string SourceNewsUrl { get; set; } = string.Empty;
    public string SourceNewsName { get; set; } = string.Empty;
    public string SourceNewsDate { get; set; } = string.Empty;
    public string NewsVisualStyle { get; set; } = string.Empty;
    public int WordsPerScene { get; set; } = 22;
    public string ViralHook { get; set; } = string.Empty;
    public List<SessionSceneData> Scenes { get; set; } = [];
    public ContentResponse Content { get; set; } = new();
    public string ResearchContext { get; set; } = string.Empty;
    public List<string> ResearchSources { get; set; } = [];
    public int ResearchFactsFound { get; set; }
    public List<ResearchUrl> ResearchUrls { get; set; } = [];
    public List<string> PipelineLog { get; set; } = [];
}

// ── Scene validation ──────────────────────────────────────────────────────────

/// <summary>Severity level constants for <see cref="SceneValidationWarning"/>.</summary>
public static class ValidationSeverity
{
    public const string Warning = "warning";
    public const string Error   = "error";
    public const string Info    = "info";
}

public record SceneValidationWarning(
    [property: JsonPropertyName("scene_number")] int SceneIndex,
    [property: JsonPropertyName("code")]         string Rule,
    [property: JsonPropertyName("message")]      string Detail)
{
    [JsonPropertyName("severity")]
    public string Severity { get; init; } = ValidationSeverity.Warning;
}

// ── Scene continuity context ──────────────────────────────────────────────────

/// <summary>
/// Snapshot of what the script has already used across scenes.
/// Passed into the prompt so GPT avoids repeating metaphors,
/// sentence openings, and concepts already established.
/// On first-run generation all lists are empty; on per-scene
/// regeneration they are populated from the existing session scenes.
/// </summary>
public record SceneContinuityContext(
    /// <summary>Narration of the scene immediately before the target (≤ 20 words).</summary>
    string PreviousSceneSummary,
    /// <summary>Metaphor/analogy phrases already used, e.g. ["like a post office", "like a recipe"].</summary>
    List<string> UsedMetaphors,
    /// <summary>First word (lower-case) of every sentence already written across all prior scenes.</summary>
    List<string> UsedOpenings)
{
    public static SceneContinuityContext Empty =>
        new(string.Empty, [], []);

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(PreviousSceneSummary)
        && UsedMetaphors.Count == 0
        && UsedOpenings.Count == 0;
}

