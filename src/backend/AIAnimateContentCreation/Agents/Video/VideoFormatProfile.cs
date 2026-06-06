namespace AIAnimateContentCreation.Agents.Video;

/// <summary>
/// Canonical video format profiles used across rendering and normalization flows.
/// Keeps mode aliases and target dimensions consistent in one place.
/// </summary>
public static class VideoFormatProfile
{
    public const string Short9x16 = "short";
    public const string Long16x9 = "full_explainer";
    public const string Feed1x1 = "instagram_feed";
    public const string Portrait3x4 = "portrait_3x4";
    /// <summary>
    /// Human-readable list of accepted <c>videoMode</c> values for API clients.
    /// </summary>
    public static string AllowedValuesMessage =>
        "short (or 9:16), full_explainer (or 16:9), instagram_feed (or 1:1), portrait_3x4 (or 3:4)";

    /// <summary>
    /// Human-readable list of accepted ratio values for API clients.
    /// </summary>
    public static string AllowedRatiosMessage => "9:16, 16:9, 1:1, 3:4";

    /// <summary>
    /// Strictly validates and normalizes an incoming mode.
    /// Returns <c>false</c> when input is empty or unsupported.
    /// </summary>
    public static bool TryNormalize(string? mode, out string normalizedMode)
    {
        var value = (mode ?? string.Empty).Trim().ToLowerInvariant();
        normalizedMode = value switch
        {
            "short" or "instagram_reel" or "9:16" => Short9x16,
            "full_explainer" or "youtube" or "youtube_long" or "16:9" or "landscape" => Long16x9,
            "instagram_feed" or "feed" or "1:1" or "square" => Feed1x1,
            "portrait_3x4" or "portrait" or "3:4" or "portrait_cards" => Portrait3x4,
            _ => string.Empty
        };
        return !string.IsNullOrWhiteSpace(normalizedMode);
    }

    /// <summary>
    /// Resolves the final canonical mode from optional ratio and mode inputs.
    /// Ratio takes precedence when provided.
    /// </summary>
    public static bool TryResolveMode(string? ratio, string? mode, out string normalizedMode)
    {
        if (!string.IsNullOrWhiteSpace(ratio))
            return TryNormalize(ratio, out normalizedMode);
        return TryNormalize(mode, out normalizedMode);
    }

    /// <summary>
    /// Normalizes incoming mode aliases into one of the canonical mode keys.
    /// </summary>
    public static string Normalize(string? mode)
    {
        return TryNormalize(mode, out var normalizedMode) ? normalizedMode : Short9x16;
    }

    /// <summary>
    /// Returns target canvas size for the normalized mode.
    /// </summary>
    public static (int Width, int Height) GetCanvas(string? mode)
        => Normalize(mode) switch
        {
            Long16x9 => (1920, 1080),
            Feed1x1 => (1080, 1080),
            Portrait3x4 => (1080, 1440),
            _ => (1080, 1920),
        };

    /// <summary>
    /// Returns a user-facing aspect-ratio label for a canonical/alias video mode.
    /// </summary>
    public static string GetRatioLabel(string? mode)
        => Normalize(mode) switch
        {
            Long16x9 => "16:9",
            Feed1x1 => "1:1",
            Portrait3x4 => "3:4",
            _ => "9:16",
        };
}
