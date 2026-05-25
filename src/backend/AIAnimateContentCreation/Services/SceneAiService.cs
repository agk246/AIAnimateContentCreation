using System.Text.Json;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Handles scene-outline AI operations: key point extraction, outline generation, and scene refinement.
/// </summary>
public class SceneAiService(IHttpClientFactory httpClientFactory, IConfiguration config)
{
    public async Task<List<string>> ExtractKeyPointsAsync(string topic, string content)
    {
        const string systemPrompt =
            "You are an expert at analysing educational content. " +
            "Extract the key concepts/points from the text the user provides. " +
            "Return ONLY a valid JSON array of short strings, e.g. [\"Git init\",\"Branching\"]. " +
            "No markdown fences, no extra text — raw JSON array only.";

        var userPrompt = $"Topic: {topic}\n\nContent:\n{content}";
        var raw = await CompleteAsync(systemPrompt, userPrompt, maxTokens: 600);

        try
        {
            var cleaned = raw.Trim().TrimStart('`');
            if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned[4..].Trim();
            cleaned = cleaned.TrimEnd('`').Trim();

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

    public async Task<List<SceneOutlineItem>> GenerateOutlineAsync(
        string topic,
        string content,
        List<string> selectedKeyPoints,
        string template = "")
    {
        var templateHint = template.ToLowerInvariant() switch
        {
            "tutorial"  => "Hook → Problem → Concept × N (one per key point) → Examples → CTA",
            "news"      => "Hook → Context → Deep Dive → Impact → What's Next → CTA",
            "explainer" => "Hook → Analogy → Mechanics → Mistakes → Takeaways → CTA",
            "story"     => "Hook → Real Story → Conflict → Resolution → Takeaways → CTA",
            _           => "Hook → [roles that best serve the topic] → CTA"
        };

        var keyPointsBlock = selectedKeyPoints.Count > 0
            ? "KEY POINTS THAT MUST BE COVERED:\n" +
              string.Join("\n", selectedKeyPoints.Select((p, i) => $"  {i + 1}. {p}"))
            : string.Empty;

        const string systemPrompt =
            "You are a video script architect. Given educational content and key points, " +
            "produce a scene-by-scene outline. " +
            "Return ONLY a valid JSON array with objects: " +
            "{\"scene_number\":1,\"role\":\"Hook\",\"description\":\"one sentence describing this scene\"}. " +
            "No markdown, no extra text — raw JSON array only.";

        var userPrompt =
            $"Topic: {topic}\n\n" +
            $"Structure template: {templateHint}\n\n" +
            (keyPointsBlock.Length > 0 ? keyPointsBlock + "\n\n" : "") +
            $"Approved content:\n{content}\n\n" +
            "Generate the scene outline. Every key point must appear in at least one scene. " +
            "First scene MUST be Hook, last MUST be CTA.";

        var raw = await CompleteAsync(systemPrompt, userPrompt, maxTokens: 1000);

        try
        {
            var cleaned = raw.Trim().TrimStart('`');
            if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned[4..].Trim();
            cleaned = cleaned.TrimEnd('`').Trim();

            using var doc = JsonDocument.Parse(cleaned);
            return doc.RootElement.EnumerateArray().Select(el => new SceneOutlineItem(
                el.GetProperty("scene_number").GetInt32(),
                el.GetProperty("role").GetString() ?? "Concept",
                el.GetProperty("description").GetString() ?? "")).ToList();
        }
        catch { return []; }
    }

    public async Task<(string Narration, string VisualDescription)> RefineSceneAsync(
        string topic, string role, string currentNarration, string userMessage)
    {
        const string systemPrompt =
            "You are a video script editor. The user wants to refine one scene. " +
            "Return ONLY valid JSON: {\"narration\":\"...\",\"visual_description\":\"...\"}. " +
            "Narration must be TTS-safe (no symbols, no markdown). No extra text.";

        var userPrompt =
            $"Topic: {topic}\nScene role: {role}\n\n" +
            $"Current narration:\n{currentNarration}\n\n" +
            $"User instruction: {userMessage}";

        var raw = await CompleteAsync(systemPrompt, userPrompt, maxTokens: 500);

        try
        {
            var cleaned = raw.Trim().TrimStart('`');
            if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned[4..].Trim();
            cleaned = cleaned.TrimEnd('`').Trim();

            using var doc = JsonDocument.Parse(cleaned);
            var narration = doc.RootElement.GetProperty("narration").GetString() ?? currentNarration;
            var visual    = doc.RootElement.GetProperty("visual_description").GetString() ?? "";
            return (narration, visual);
        }
        catch { return (currentNarration, ""); }
    }

    private async Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens = 500)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var model  = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var apiUrl = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user",   content = userPrompt  }
            }
        };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(
            new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));

        var json     = JsonSerializer.Serialize(requestBody);
        var content  = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync(apiUrl, content);
        var body     = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"OpenAI SceneAiService failed {(int)response.StatusCode}: {body}");

        return System.Text.Json.Nodes.JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? string.Empty;
    }
}
