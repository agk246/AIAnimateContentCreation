using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Agents.Scene.Contracts;

/// <summary>
/// Parses and normalizes Scene agent model responses.
/// </summary>
public interface ISceneResponseParser
{
    /// <summary>
    /// Parses key-point extraction response.
    /// Falls back to line-based extraction when JSON parsing fails.
    /// </summary>
    List<string> ParseKeyPoints(string raw);

    /// <summary>
    /// Parses scene outline response into <see cref="SceneOutlineItem"/> list.
    /// Returns empty list on parsing failure.
    /// </summary>
    List<SceneOutlineItem> ParseOutline(string raw);

    /// <summary>
    /// Parses scene-refinement response and returns narration + visual description.
    /// Falls back to current narration when parsing fails.
    /// </summary>
    (string Narration, string VisualDescription) ParseRefinedScene(string raw, string currentNarration);
}
