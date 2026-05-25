using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Temporarily backed by OpenAI — same public interface as the Anthropic version.
/// Swap back to Anthropic by restoring the original implementation.
/// </summary>
public class OpenAiArtifactService(
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    ILogger<OpenAiArtifactService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    // ── Main generation method ────────────────────────────────────────────────

    public async Task<string> GenerateAsync(
        string systemPrompt,
        string userPrompt,
        int maxTokens = 8192)
    {
        var (apiKey, model, apiUrl) = ResolveConfig();

        var body = new
        {
            model,
            max_tokens = maxTokens,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user",   content = userPrompt  }
            }
        };

        var client   = CreateClient(apiKey);
        var json     = JsonSerializer.Serialize(body);
        var response = await client.PostAsync(apiUrl,
            new StringContent(json, Encoding.UTF8, "application/json"));

        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("[OpenAiArtifactService→OpenAI] API error {Code}: {Body}", (int)response.StatusCode, responseBody);
            throw new InvalidOperationException(
                $"OpenAI API failed ({(int)response.StatusCode}): {responseBody}");
        }

        return JsonNode.Parse(responseBody)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? throw new InvalidOperationException("OpenAI returned no text content.");
    }

    public async Task<T> GenerateJsonAsync<T>(
        string systemPrompt,
        string userPrompt,
        int maxTokens = 8192)
    {
        var (apiKey, model, apiUrl) = ResolveConfig();

        var jsonSystemPrompt = systemPrompt +
            "\n\nCRITICAL: Return ONLY valid JSON. No markdown fences, no explanation — raw JSON only.";

        var body = new
        {
            model,
            max_tokens      = maxTokens,
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new { role = "system", content = jsonSystemPrompt },
                new { role = "user",   content = userPrompt       }
            }
        };

        var client   = CreateClient(apiKey);
        var json     = JsonSerializer.Serialize(body);
        var response = await client.PostAsync(apiUrl,
            new StringContent(json, Encoding.UTF8, "application/json"));

        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("[OpenAiArtifactService→OpenAI] JSON error {Code}: {Body}", (int)response.StatusCode, responseBody);
            throw new InvalidOperationException(
                $"OpenAI API failed ({(int)response.StatusCode}): {responseBody}");
        }

        var raw = JsonNode.Parse(responseBody)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? throw new InvalidOperationException("OpenAI returned no content.");

        return JsonSerializer.Deserialize<T>(raw, JsonOptions)
            ?? throw new InvalidOperationException("OpenAI returned invalid JSON.");
    }

    public async Task<string> GenerateSvgAsync(string description, int widthPx = 1080, int heightPx = 1920)
    {
        var system = $"""
            You are an SVG diagram generator for vertical short-form video (9:16 format).
            Generate a single, complete, self-contained SVG with viewBox="0 0 {widthPx} {heightPx}".
            RULES:
            - Dark background (#0f0f1a or similar)
            - Clean, readable fonts (embed via <style> with system fonts)
            - High contrast text — white or bright accent colours
            - No external dependencies — everything inline
            - Return ONLY the SVG markup starting with <svg and ending with </svg>
            - No explanation, no markdown, no comments outside the SVG
            """;

        var svg = await GenerateAsync(system, $"Create an SVG diagram for: {description}", maxTokens: 4096);

        var start = svg.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        var end   = svg.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
        if (start >= 0 && end >= 0)
            return svg[start..(end + 6)];

        return svg;
    }

    public async Task<string> GenerateHtmlAsync(string description)
    {
        var system = """
            You are an HTML card generator for YouTube Shorts / Reels overlays.
            Generate a single self-contained HTML page (no external CDN) with inline CSS.
            RULES:
            - Dark theme (#0f0f1a background)
            - Mobile-first, vertical layout (375×812 viewport)
            - Return ONLY the complete HTML starting with <!DOCTYPE html>
            - No markdown, no explanation
            """;

        return await GenerateAsync(system, $"Create an HTML card for: {description}", maxTokens: 2048);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private (string apiKey, string model, string apiUrl) ResolveConfig()
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured. Set OpenAI:ApiKey.");
        var model  = config["OpenAI:TextModel"] ?? "gpt-4o";
        var apiUrl = config["OpenAI:ApiUrl"]    ?? "https://api.openai.com/v1/chat/completions";
        return (apiKey, model, apiUrl);
    }

    private HttpClient CreateClient(string apiKey)
    {
        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }
}
