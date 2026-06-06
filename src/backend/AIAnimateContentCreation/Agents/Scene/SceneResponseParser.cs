using System.Text.Json;
using AIAnimateContentCreation.Agents.Scene.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Scene;

/// <summary>
/// Default parser for Scene agent responses, with safe fallbacks.
/// </summary>
public sealed class SceneResponseParser : ISceneResponseParser
{
    /// <inheritdoc />
    public List<string> ParseKeyPoints(string raw)
    {
        try
        {
            var cleaned = CleanJsonLike(raw);
            return JsonSerializer.Deserialize<List<string>>(cleaned) ?? [];
        }
        catch
        {
            return raw
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.TrimStart('-', '*', '•', ' ').Trim())
                .Where(l => l.Length > 0)
                .ToList();
        }
    }

    /// <inheritdoc />
    public List<SceneOutlineItem> ParseOutline(string raw)
    {
        try
        {
            var cleaned = CleanJsonLike(raw);
            using var doc = JsonDocument.Parse(cleaned);
            return doc.RootElement.EnumerateArray()
                .Select(el => new SceneOutlineItem(
                    el.GetProperty("scene_number").GetInt32(),
                    el.GetProperty("role").GetString() ?? "Concept",
                    el.GetProperty("description").GetString() ?? string.Empty))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <inheritdoc />
    public (string Narration, string VisualDescription) ParseRefinedScene(string raw, string currentNarration)
    {
        try
        {
            var cleaned = CleanJsonLike(raw);
            using var doc = JsonDocument.Parse(cleaned);
            var narration = doc.RootElement.GetProperty("narration").GetString() ?? currentNarration;
            var visual = doc.RootElement.GetProperty("visual_description").GetString() ?? string.Empty;
            return (narration, visual);
        }
        catch
        {
            return (currentNarration, string.Empty);
        }
    }

    /// <summary>
    /// Normalizes typical LLM JSON wrappers (e.g., fenced blocks) into raw JSON text.
    /// </summary>
    private static string CleanJsonLike(string raw)
    {
        var cleaned = raw.Trim().TrimStart('`');
        if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[4..].Trim();

        return cleaned.TrimEnd('`').Trim();
    }
}
