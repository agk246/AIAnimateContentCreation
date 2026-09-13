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
            TitleOptions             = BuildTitleOptions(ctx.Intent!.Topic),
            PinnedCommentPrompt      = BuildPinnedComment(ctx.Intent!.Topic),
            YouTubeChapters          = BuildChapters(scenes),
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
        var words = topic
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 0)
            .Take(2)
            .Select(w => w.ToUpperInvariant())
            .ToList();

        while (words.Count < 2)
            words.Add(words.Count == 0 ? "AI" : "EXPLAINED");

        return string.Join(" ", words.Append("NOW").Take(3));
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
        var summary = $"{FirstSentence(concept)} {narrativeTheme}. Watch for the concrete workflow, key timestamps, and the real-world example that makes {topic} clear.";
        var chapters = string.Join(Environment.NewLine, BuildChapters(scenes));
        var hashtags = string.Join(" ", BuildHashtags(topic, scenes).Select(tag => tag.StartsWith('#') ? tag : $"#{tag}"));

        return $"{summary}{Environment.NewLine}{Environment.NewLine}Chapters:{Environment.NewLine}{chapters}{Environment.NewLine}{Environment.NewLine}{hashtags}";
    }

    private static List<string> BuildTitleOptions(string topic)
    {
        var cleanTopic = string.IsNullOrWhiteSpace(topic) ? "AI Explained" : ToTitleCase(topic);
        return
        [
            $"{cleanTopic}: What It Means And Why It Matters",
            $"Is {cleanTopic} The Next Big AI Shift?",
            $"{cleanTopic} Explained With Real Examples"
        ];
    }

    private static string BuildPinnedComment(string topic) =>
        $"Would you use {topic} to replace creative work, or only to assist it? Tell me why.";

    private static List<string> BuildChapters(List<SceneModel> scenes)
    {
        if (scenes.Count == 0)
            return ["00:00 - Introduction"];

        var elapsedSeconds = 0;
        var chapters = new List<string>();
        foreach (var scene in scenes.OrderBy(s => s.SceneNumber))
        {
            var role = string.IsNullOrWhiteSpace(scene.Role) ? $"Scene {scene.SceneNumber}" : scene.Role.Trim();
            chapters.Add($"{elapsedSeconds / 60:00}:{elapsedSeconds % 60:00} - {role}");
            elapsedSeconds += ParseDurationSeconds(scene.Duration);
        }

        return chapters;
    }

    private static int ParseDurationSeconds(string? duration)
    {
        if (string.IsNullOrWhiteSpace(duration))
            return 15;

        var match = System.Text.RegularExpressions.Regex.Match(duration, @"\d+");
        return match.Success && int.TryParse(match.Value, out var seconds) && seconds > 0
            ? seconds
            : 15;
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
        var tags = new List<string>();

        var topicWords = topic
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4)
            .Select(NormalizeHashtagToken)
            .Where(w => w.Length > 0)
            .Take(4)
            .Select(w => $"#{w}");
        tags.AddRange(topicWords);

        if (tags.Count < 3 && scenes.Any(s => s.Role.Equals("Mechanics", StringComparison.OrdinalIgnoreCase)))
            tags.Add("#DataEngineering");
        if (tags.Count < 3 && scenes.Any(s => s.Role.Equals("Examples", StringComparison.OrdinalIgnoreCase)))
            tags.Add("#TechExplained");
        foreach (var fallback in new[] { "#AIExplained", "#AITutorial", "#TechExplained" })
        {
            if (tags.Count >= 3)
                break;

            tags.Add(fallback);
        }

        return tags
            .Where(tag => tag.Length <= 26)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();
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

    private static string ToTitleCase(string value) =>
        string.Join(' ', value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()));
}
