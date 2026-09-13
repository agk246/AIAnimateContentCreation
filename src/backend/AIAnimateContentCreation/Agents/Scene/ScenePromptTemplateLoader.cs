namespace AIAnimateContentCreation.Agents.Scene;

/// <summary>
/// Loads Scene-agent prompt templates from disk and strips markdown comments.
/// </summary>
public sealed class ScenePromptTemplateLoader(IWebHostEnvironment env)
{
    private readonly string _root = Path.Combine(env.ContentRootPath, "Agents", "Scene", "Prompts");

    public string Load(string fileName)
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Scene prompt template not found: {path}");
        }

        var lines = File.ReadAllLines(path);
        var contentLines = lines.Where(line => !line.TrimStart().StartsWith("#", StringComparison.Ordinal));
        return string.Join(Environment.NewLine, contentLines).Trim();
    }

    /// <summary>
    /// Validates required Scene prompt templates and placeholders.
    /// </summary>
    public void ValidateTemplates()
    {
        Validate("EXTRACT_KEY_POINTS_SYSTEM.md");
        Validate("EXTRACT_KEY_POINTS_USER.md", "{{TOPIC}}", "{{CONTENT}}");
        Validate("GENERATE_OUTLINE_SYSTEM.md");
        Validate("GENERATE_OUTLINE_USER.md", "{{TOPIC}}", "{{TEMPLATE_HINT}}", "{{SCENE_COUNT}}", "{{TARGET_DURATION_SECS}}", "{{WORDS_PER_SCENE}}", "{{VIDEO_MODE}}", "{{VIDEO_RATIO}}", "{{KEY_POINTS_BLOCK}}", "{{CONTENT}}");
        Validate("REFINE_SCENE_SYSTEM.md");
        Validate("REFINE_SCENE_USER.md", "{{TOPIC}}", "{{ROLE}}", "{{CURRENT_NARRATION}}", "{{USER_MESSAGE}}");
    }

    private void Validate(string fileName, params string[] requiredPlaceholders)
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Missing Scene prompt template: {path}");
        }

        var template = Load(fileName);
        foreach (var placeholder in requiredPlaceholders)
        {
            if (!template.Contains(placeholder, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Scene prompt '{fileName}' is missing placeholder '{placeholder}'.");
            }
        }
    }
}
