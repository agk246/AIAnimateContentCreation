namespace AIAnimateContentCreation.Services.Images;

/// <summary>
/// Optimises a raw scene prompt before it is sent to an image provider.
/// Stock-photo providers get short 3-5 keyword queries.
/// AI providers get rich style-injected prompts with vertical composition guidance.
/// </summary>
public class ImagePromptBuilderService
{
    // ── Style prefixes injected for AI providers ──────────────────────────────

    private const string Studio3DPrefix =
        "Professional CGI 3D animation render, Hollywood studio quality, Blue Sky Studios style, " +
        "volumetric studio lighting with soft fill shadows, physically-based rendering, " +
        "expressive appealing character with large eyes and smooth round features, " +
        "rich vivid saturated colors, sharp depth of field, ultra-detailed textures, 8K anti-aliased, " +
        "vertical 9:16 composition, no text, no watermark -- ";

    private const string CinematicPrefix =
        "Award-winning cinematic photography, dramatic Rembrandt side lighting, " +
        "anamorphic 35mm lens with shallow depth of field and creamy bokeh, " +
        "professional cinematic color grade, film grain texture, movie still frame, " +
        "ultra-sharp focused subject, editorial photojournalism, RED camera 6K, " +
        "vertical 9:16 portrait composition, no text, no watermark -- ";

    private const string IllustrationPrefix =
        "Bold digital concept art, graphic illustration style, vibrant saturated palette, " +
        "dramatic high-contrast lighting, crisp semi-flat shading, strong visual metaphor, " +
        "editorial magazine quality, ultra-clear focal subject, " +
        "vertical 9:16 composition, no text, no watermark -- ";

    private const string AiSuffix =
        " | vertical 9:16 YouTube Shorts frame, clear subject, high contrast, professional composition";

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns a provider-optimised prompt.
    /// Stock providers receive a clean keyword query (≤ 8 words).
    /// AI providers receive a full style-injected prompt with composition guidance.
    /// </summary>
    public string Build(string rawPrompt, string model)
    {
        var trimmed = rawPrompt.Trim();
        return model.ToLowerInvariant() switch
        {
            "studio-3d" or "pixar-3d" => BuildAiPrompt(Studio3DPrefix, trimmed, 400),
            "cinematic" or "cinematic-fast" => BuildAiPrompt(CinematicPrefix, trimmed, 400),
            var m when m.StartsWith("pollinations") => BuildPollinationsPrompt(trimmed),
            var m when m is "gpt-image-1" or "gpt-image-1-mini" or "dall-e-3" => BuildOpenAiPrompt(trimmed),
            _ => BuildStockQuery(trimmed)   // pexels, unsplash, pixabay
        };
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string BuildAiPrompt(string prefix, string raw, int maxLen)
    {
        var full = prefix + raw + AiSuffix;
        return full.Length > maxLen ? full[..maxLen] : full;
    }

    private static string BuildPollinationsPrompt(string raw)
    {
        var prompt = IllustrationPrefix + raw + AiSuffix;
        return prompt.Length > 500 ? prompt[..500] : prompt;
    }

    private static string BuildOpenAiPrompt(string raw) =>
        $"Vertical 9:16 portrait illustration. Bold digital concept art style, vibrant saturated colors, " +
        $"dramatic high-contrast lighting, strong visual metaphor, uncluttered focal composition. {raw}. " +
        "No text, no watermark. Ultra-high quality.";

    // Stock photo query: take first 8 meaningful words, skip common filler
    private static string BuildStockQuery(string raw) =>
        string.Join(" ", raw.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8));
}
