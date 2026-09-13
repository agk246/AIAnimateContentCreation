namespace AIAnimateContentCreation.Agents.Content;

/// <summary>
/// Loads Content-agent prompt templates from disk and strips markdown comments.
/// </summary>
public sealed class ContentPromptTemplateLoader(IWebHostEnvironment env)
{
    private readonly string _root = Path.Combine(env.ContentRootPath, "Agents", "Content", "Prompts");

    public string Load(string fileName)
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Content prompt template not found: {path}");
        }

        var lines = File.ReadAllLines(path);
        var contentLines = lines.Where(line => !line.TrimStart().StartsWith("#", StringComparison.Ordinal));
        return string.Join(Environment.NewLine, contentLines).Trim();
    }

    /// <summary>
    /// Validates required content prompt files and placeholders at startup.
    /// Throws a descriptive exception when a template is missing or malformed.
    /// </summary>
    public void ValidateTemplates()
    {
        Validate("CHAT_REFINE_SYSTEM_PROMPT.md", "{{TOPIC}}", "{{CURRENT_CONTENT}}");
        Validate("GENERATE_SYSTEM_PROMPT.md");
        Validate("USER_MENTOR_TEMPLATE.md", "{{CTX_PREFIX}}", "{{CONTINUITY_BLOCK}}", "{{TOPIC}}", "{{TARGET_DURATION_SECS}}", "{{TARGET_MINUTES}}", "{{TARGET_WORD_MIN}}", "{{TARGET_WORD_MAX}}", "{{TONE_INSTRUCTION}}", "{{LANGUAGE_INSTRUCTION}}");
        Validate("USER_EDU_STEP_TEMPLATE.md", "{{CTX_PREFIX}}", "{{CONTINUITY_BLOCK}}", "{{SCENE_PLAN_SECTION}}", "{{TOPIC}}", "{{TOTAL_SCENES}}", "{{WORDS_PER_SCENE_MIN}}", "{{WORDS_PER_SCENE_MAX}}", "{{TONE_INSTRUCTION}}", "{{LANGUAGE_INSTRUCTION}}");
        Validate("USER_EDU_GENERAL_TEMPLATE.md", "{{CTX_PREFIX}}", "{{CONTINUITY_BLOCK}}", "{{TOPIC}}", "{{TARGET_DURATION_SECS}}", "{{TARGET_MINUTES}}", "{{TARGET_WORD_MIN}}", "{{TARGET_WORD_MAX}}", "{{TONE_INSTRUCTION}}", "{{LANGUAGE_INSTRUCTION}}");
        Validate("USER_DEFAULT_TEMPLATE.md", "{{CTX_PREFIX}}", "{{CONTINUITY_BLOCK}}", "{{TOPIC}}", "{{SCENES}}", "{{SELECTION_HINT}}", "{{TONE_INSTRUCTION}}", "{{DIAGRAM_INSTRUCTION}}", "{{LANGUAGE_INSTRUCTION}}", "{{IMAGE_STYLE_GUIDANCE}}");
    }

    private void Validate(string fileName, params string[] requiredPlaceholders)
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Missing Content prompt template: {path}");
        }

        var template = Load(fileName);
        foreach (var placeholder in requiredPlaceholders)
        {
            if (!template.Contains(placeholder, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Content prompt '{fileName}' is missing placeholder '{placeholder}'.");
            }
        }
    }
}
