namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;

/// <summary>
/// Loads narration prompt templates from disk and strips markdown comment lines.
/// </summary>
public sealed class NarrationPromptTemplateLoader(IWebHostEnvironment env)
{
    private readonly string _root = Path.Combine(env.ContentRootPath, "Agents", "Pipeline", "Prompts", "Narration");

    public string Load(string fileName)
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Narration prompt template not found: {path}");
        }

        var lines = File.ReadAllLines(path);
        // Prompt files may include human-readable markdown comments; strip those before sending to model.
        var contentLines = lines.Where(line => !line.TrimStart().StartsWith("#", StringComparison.Ordinal));
        return string.Join(Environment.NewLine, contentLines).Trim();
    }

    /// <summary>
    /// Validates required Narration prompt templates and placeholders.
    /// </summary>
    public void ValidateTemplates()
    {
        Validate("EDUCATION_SYSTEM_PROMPT.md", "{{VIDEO_MODE}}", "{{LANGUAGE_INSTRUCTION}}");
        Validate("NEWS_SYSTEM_PROMPT.md", "{{VIDEO_MODE}}", "{{LANGUAGE_INSTRUCTION}}");
        Validate("USER_PROMPT_TEMPLATE.md", "{{CONTINUITY_BLOCK}}", "{{RESEARCH_SNIPPET}}", "{{TOPIC}}", "{{TONE}}", "{{VIDEO_MODE}}", "{{TARGET_DURATION_SECS}}", "{{TARGET_SCENE_COUNT}}", "{{TOTAL_TARGET_WORDS}}", "{{MAX_TOTAL_WORDS}}", "{{SCENE_PLAN_JSON}}");
        Validate("EXPANSION_SYSTEM_PROMPT.md");
        Validate("EXPANSION_USER_PROMPT.md", "{{TOPIC}}", "{{TARGET_DURATION_SECS}}", "{{CURRENT_SCENES_JSON}}");
    }

    private void Validate(string fileName, params string[] requiredPlaceholders)
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Missing Narration prompt template: {path}");
        }

        var template = Load(fileName);
        foreach (var placeholder in requiredPlaceholders)
        {
            if (!template.Contains(placeholder, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Narration prompt '{fileName}' is missing placeholder '{placeholder}'.");
            }
        }
    }
}
