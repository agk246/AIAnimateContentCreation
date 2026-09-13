using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIAnimateContentCreation.Models;

/// <summary>
/// Accepts diagram_code as either a JSON string or an inline JSON object/array
/// and normalises both to a string. The AI sometimes returns the JSON payload
/// as a raw object rather than quoting it.
/// </summary>
internal sealed class StringOrObjectConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String     => reader.GetString(),
            JsonTokenType.Null       => null,
            JsonTokenType.StartObject or
            JsonTokenType.StartArray => JsonDocument.ParseValue(ref reader).RootElement.GetRawText(),
            _                        => reader.GetString()
        };
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else               writer.WriteStringValue(value);
    }
}

public class ContentResponse
{
    [JsonPropertyName("viral_hook")]
    public string ViralHook { get; set; } = string.Empty;

    [JsonPropertyName("short_story_explanation")]
    public string ShortStoryExplanation { get; set; } = string.Empty;

    [JsonPropertyName("scene_breakdown")]
    public List<Scene> SceneBreakdown { get; set; } = [];

    [JsonPropertyName("instagram_caption")]
    public string InstagramCaption { get; set; } = string.Empty;

    [JsonPropertyName("youtube_shorts_description")]
    public string YouTubeShortsDescription { get; set; } = string.Empty;

    [JsonPropertyName("title_options")]
    public List<string> TitleOptions { get; set; } = [];

    [JsonPropertyName("pinned_comment_prompt")]
    public string PinnedCommentPrompt { get; set; } = string.Empty;

    [JsonPropertyName("youtube_chapters")]
    public List<string> YouTubeChapters { get; set; } = [];

    /// <summary>2-3 line everyday analogy for the video description. Null for non-educational tones.</summary>
    [JsonPropertyName("analogy_description")]
    public string? AnalogyDescription { get; set; }

    [JsonPropertyName("hashtags")]
    public List<string> Hashtags { get; set; } = [];

    [JsonPropertyName("background_music_mood")]
    public string BackgroundMusicMood { get; set; } = string.Empty;

    [JsonPropertyName("thumbnail_text")]
    public string ThumbnailText { get; set; } = string.Empty;
}

public class Scene
{
    [JsonPropertyName("scene_number")]
    public int SceneNumber { get; set; }

    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("duration")]
    public string Duration { get; set; } = string.Empty;

    [JsonPropertyName("narration")]
    public string Narration { get; set; } = string.Empty;

    [JsonPropertyName("visual_description")]
    public string VisualDescription { get; set; } = string.Empty;

    /// <summary>
    /// Explicit visual instruction aligned to narration.
    /// Kept separate from visual_description so downstream asset builders can reason on intent directly.
    /// </summary>
    [JsonPropertyName("visual_intent")]
    public string VisualIntent { get; set; } = string.Empty;

    [JsonPropertyName("stock_search_query")]
    public string StockSearchQuery { get; set; } = string.Empty;

    [JsonPropertyName("ai_image_prompt")]
    public string AiImagePrompt { get; set; } = string.Empty;

    [JsonPropertyName("diagram_type")]
    public string? DiagramType { get; set; }

    [JsonPropertyName("diagram_code")]
    [JsonConverter(typeof(StringOrObjectConverter))]
    public string? DiagramCode { get; set; }

    // ── Scene intent metadata ─────────────────────────────────────────────────
    /// <summary>Intended viewer emotion: shock | curiosity | satisfaction | urgency | inspiration | calm</summary>
    [JsonPropertyName("viewer_emotion")]
    public string? ViewerEmotion { get; set; }

    /// <summary>Primary retention goal: curiosity_gap | pattern_interrupt | payoff | social_proof | cliffhanger | resolution</summary>
    [JsonPropertyName("retention_goal")]
    public string? RetentionGoal { get; set; }

    /// <summary>Pacing hint for editing engine: fast | medium | slow</summary>
    [JsonPropertyName("pace")]
    public string? Pace { get; set; }

    /// <summary>Short 8-12 word caption shown under the scene card image (GPT-generated).</summary>
    [JsonPropertyName("scene_display_text")]
    public string SceneDisplayText { get; set; } = string.Empty;

    // ── Story arc state (per-scene snapshot of narrative energy) ─────────────
    [JsonPropertyName("story_state")]
    public StoryState? StoryState { get; set; }
}

/// <summary>
/// Per-scene snapshot of narrative tension, clarity, and curiosity levels (0–100).
/// Drives music selection, cut timing, and motion intensity in the editing engine.
/// </summary>
public class StoryState
{
    /// <summary>Narrative tension level 0–100. High = drama/urgency. Low = calm.</summary>
    [JsonPropertyName("tension")]
    public int Tension { get; set; }

    /// <summary>Information clarity 0–100. High = viewer fully understands. Low = confusion/mystery.</summary>
    [JsonPropertyName("clarity")]
    public int Clarity { get; set; }

    /// <summary>Curiosity level 0–100. High = viewer must keep watching.</summary>
    [JsonPropertyName("curiosity")]
    public int Curiosity { get; set; }
}
