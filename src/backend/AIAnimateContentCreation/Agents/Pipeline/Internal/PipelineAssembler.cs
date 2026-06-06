using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;
using SceneModel = AIAnimateContentCreation.Models.Scene;

namespace AIAnimateContentCreation.Agents.Pipeline.Internal;

/// <summary>
/// Shared content assembly logic — used by both ShortVideoPipeline and LongVideoPipeline.
/// Converts directed scenes + scene plan into the final ContentResponse.
/// </summary>
internal static class PipelineAssembler
{
    public static ContentResponse Assemble(PipelineContext ctx)
    {
        var directed = ctx.DirectedScenes
            ?? throw new InvalidOperationException("DirectedScenes is null — Visual stage must run before Assemble.");
        var plan = ctx.Plan!;

        var scenes = directed.Select(d => new SceneModel
        {
            SceneNumber       = d.SceneNumber,
            Role              = d.Role,
            Narration         = d.Narration,
            VisualDescription = d.VisualDescription,
            VisualIntent      = d.VisualDescription,
            StockSearchQuery  = d.StockQuery,
            AiImagePrompt     = d.AiImagePrompt,
            DiagramType       = d.DiagramType,
            DiagramCode       = d.DiagramCode,
            ViewerEmotion     = d.ViewerEmotion,
            RetentionGoal     = d.RetentionGoal,
            Pace              = d.PacingHint,
            SceneDisplayText  = d.SceneDisplayText,
        }).ToList();

        return new ContentResponse
        {
            SceneBreakdown           = scenes,
            ViralHook                = FirstSentence(scenes.FirstOrDefault()?.Narration ?? string.Empty),
            ShortStoryExplanation    = plan.NarrativeTheme,
            InstagramCaption         = BuildInstagramCaption(ctx.Intent!.Topic, scenes, plan.NarrativeTheme),
            YouTubeShortsDescription = BuildYouTubeDescription(ctx.Intent!.Topic, scenes, plan.NarrativeTheme),
            AnalogyDescription       = BuildAnalogyDescription(scenes),
            Hashtags                 = BuildHashtags(ctx.Intent!.Topic, scenes),
            BackgroundMusicMood      = MapMoodFromArc(plan.StoryArc),
            ThumbnailText            = BuildThumbnailText(ctx.Intent!.Topic),
        };
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string MapMoodFromArc(string arc) => arc switch
    {
        var a when a.Contains("tension") => "dramatic and tense",
        var a when a.Contains("empathy") => "warm and emotional",
        var a when a.Contains("mastery") => "confident and inspiring",
        _                                => "upbeat and engaging",
    };

    private static string BuildThumbnailText(string topic)
    {
        var words = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 3
            ? topic.ToUpperInvariant()
            : string.Join(" ", words.Take(3)).ToUpperInvariant() + "…";
    }

    private static string BuildInstagramCaption(string topic, List<SceneModel> scenes, string narrativeTheme)
    {
        var hook = scenes.FirstOrDefault(s => s.Role.Equals("Hook", StringComparison.OrdinalIgnoreCase))?.Narration
            ?? $"Understanding {topic} changes how you think about it.";
        return $"{FirstSentence(hook)} {narrativeTheme}. Save this for your next deep dive into {topic}.";
    }

    private static string BuildYouTubeDescription(string topic, List<SceneModel> scenes, string narrativeTheme)
    {
        var concept = scenes.FirstOrDefault(s => s.Role.Equals("Concept", StringComparison.OrdinalIgnoreCase))?.Narration
            ?? $"This video explains {topic}.";
        return $"{FirstSentence(concept)} {narrativeTheme}. Watch to see the flow, the key mistake to avoid, and the real-world example that makes it click.";
    }

    private static string? BuildAnalogyDescription(List<SceneModel> scenes)
    {
        var narration = scenes.FirstOrDefault(s => s.Role.Equals("Analogy", StringComparison.OrdinalIgnoreCase))?.Narration;
        if (string.IsNullOrWhiteSpace(narration)) return null;
        var sentences = SplitSentences(narration).Take(3).ToList();
        return sentences.Count == 0 ? null : string.Join(" ", sentences);
    }

    private static List<string> BuildHashtags(string topic, List<SceneModel> scenes)
    {
        var tags = new List<string> { "#AI", "#MachineLearning" };

        var topicWords = topic
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4)
            .Select(NormalizeHashtagToken)
            .Where(w => w.Length > 0)
            .Take(3)
            .Select(w => $"#{w}");
        tags.AddRange(topicWords);

        if (scenes.Any(s => s.Role.Equals("Mechanics", StringComparison.OrdinalIgnoreCase)))
            tags.Add("#DataEngineering");
        if (scenes.Any(s => s.Role.Equals("Examples", StringComparison.OrdinalIgnoreCase)))
            tags.Add("#TechExplained");

        return tags.Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
    }

    private static string FirstSentence(string text) =>
        SplitSentences(text).FirstOrDefault() ?? text.Trim();

    private static IEnumerable<string> SplitSentences(string text) =>
        text.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.EndsWith('.') ? s : $"{s}.");

    private static string NormalizeHashtagToken(string token)
    {
        var chars = token.Where(char.IsLetterOrDigit).ToArray();
        return chars.Length == 0 ? string.Empty : new string(chars);
    }
}
