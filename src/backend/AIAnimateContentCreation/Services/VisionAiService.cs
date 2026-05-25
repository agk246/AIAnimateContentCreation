using System.Text.Json;
using System.Text.Json.Nodes;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

public class VisionAiService(IHttpClientFactory httpClientFactory, IConfiguration config)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Sends an image (as base64) to GPT-4o Vision and returns a structured
    /// explanation suitable for use as a video research context.
    /// </summary>
    public async Task<ImageAnalysisResult> AnalyzeImageAsync(byte[] imageBytes, string mimeType)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var apiUrl      = config["OpenAI:ApiUrl"]      ?? "https://api.openai.com/v1/chat/completions";
        var visionModel = config["OpenAI:VisionModel"] ?? "gpt-4o";

        var base64  = Convert.ToBase64String(imageBytes);
        var dataUrl = $"data:{mimeType};base64,{base64}";

        var requestBody = new
        {
            model      = visionModel,
            max_tokens = 1500,
            messages   = new[]
            {
                new
                {
                    role    = "user",
                    content = new object[]
                    {
                        new { type = "image_url", image_url = new { url = dataUrl } },
                        new
                        {
                            type = "text",
                            text = """
                                You are a world-class technical educator analyzing an image for the purpose of creating an educational video script.
                                Your analysis MUST be thorough enough that a scriptwriter who cannot see the image can write a perfectly accurate, deeply explained video about it.

                                Analyze this image and respond with a JSON object containing:
                                {
                                  "title": "Short descriptive title of the concept shown (max 10 words)",
                                  "topic": "The exact topic to use as a YouTube video topic - specific and searchable",
                                  "description": "2-3 sentence plain-English summary of what the image shows and what concept it teaches",
                                  "key_concepts": ["List EVERY numbered step or component as its own item. If the image has 9 steps, return 9 strings. Use exact label from the image. Do NOT merge."],
                                  "detailed_explanation": "COMPREHENSIVE explanation (400-600 words minimum). REQUIRED structure:\n1. WHAT IS SHOWN: Describe the full diagram/image layout.\n2. EVERY STEP: If it shows a numbered process or flow, list EVERY step with its exact label, the arrows/connections, and what happens at each step.\n3. CONCEPT EXPLANATION: Explain what the concept IS, why it works this way, and what problem it solves.\n4. REAL-WORLD EXAMPLE: Give a concrete real example.\n5. BEGINNER MISTAKES: What do most people get wrong?\n6. WHY IT MATTERS: Who uses this and what breaks without it?",
                                  "suggested_tone": "eli5 | educational | feynman | mentor | news | youtube",
                                  "source": "Detected source/brand/course name if visible, otherwise null",
                                  "is_architecture_diagram": true,
                                  "diagram_description": "COMPONENTS: [list every box/node]. EDGES: [A→B:label, B→C:label — every arrow]"
                                }

                                For is_architecture_diagram: set true ONLY if this image IS itself an architecture/flow/system-design diagram (boxes, arrows, swimlanes, components, data-flow). Set false for photos, screenshots, slides with no flow.
                                For diagram_description:
                                  - If is_architecture_diagram=true: list every component (box/node) and every arrow/edge with its label. Format: COMPONENTS: [A, B, C]. EDGES: [A→B: label, B→C: label].
                                  - If is_architecture_diagram=false: describe the concept visually as an architecture — list 5-7 key components of this topic and how they connect to form the whole concept.

                                STRICT RULES:
                                - Extract EVERY piece of visible text - labels, titles, annotations, numbers, arrows.
                                - key_concepts MUST list every individual step/component as a separate item. If the diagram has 9 numbered steps, key_concepts has exactly 9 items.
                                - Do NOT merge steps or summarize to fewer items than visible in the image.
                                - For flow diagrams: describe each numbered step in order including what flows into/out of it.
                                - Never summarize - be exhaustive. A scriptwriter must teach this without seeing the image.
                                - Return ONLY valid JSON, no markdown fences.
                                """
                        }
                    }
                }
            }
        };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(
            new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        client.Timeout = TimeSpan.FromSeconds(60);

        var json     = JsonSerializer.Serialize(requestBody);
        var content  = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync(apiUrl, content);
        var body     = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"GPT-4o Vision failed {(int)response.StatusCode}: {body}");

        var text = JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Unexpected vision response structure.");

        try
        {
            var result = JsonSerializer.Deserialize<ImageAnalysisResult>(text, JsonOptions)
                ?? throw new InvalidOperationException("Failed to deserialize vision response.");

            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("is_architecture_diagram", out var archProp))
                result.IsArchitectureDiagram = archProp.ValueKind == JsonValueKind.True;
            if (doc.RootElement.TryGetProperty("diagram_description", out var ddProp))
                result.DiagramDescription = ddProp.GetString() ?? string.Empty;

            return result;
        }
        catch
        {
            return new ImageAnalysisResult
            {
                Title               = "Image Analysis",
                Topic               = "Content from uploaded image",
                Description         = text[..Math.Min(300, text.Length)],
                DetailedExplanation = text,
                KeyConcepts         = [],
                SuggestedTone       = "educational",
                Source              = null,
            };
        }
    }

    public async Task<string> ExplainContentAsync(ImageAnalysisResult analysis, string contentText)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var apiUrl = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";
        var model  = config["OpenAI:MiniModel"] ?? "gpt-4o-mini";

        var prompt = $"""
            You are a video scriptwriter. The user provided the content below, which may be technical or brief. Using the content and the image analysis, write a plain-English explanation (3-4 sentences) that a complete beginner would understand.

            USER CONTENT:
            {contentText[..Math.Min(contentText.Length, 2000)]}

            IMAGE TOPIC: {analysis.Topic}
            IMAGE DESCRIPTION: {analysis.Description}
            KEY CONCEPTS: {string.Join(", ", analysis.KeyConcepts.Take(5))}

            Rules:
            - 3-4 sentences max
            - Plain language — no jargon unless explained
            - Conversational tone a narrator would say naturally
            - Focus on WHAT it is and WHY it matters
            - No bullet points, no headers, just flowing text
            """;

        var requestBody = new
        {
            model,
            max_tokens = 200,
            messages   = new[] { new { role = "user", content = prompt } }
        };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(
            new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        client.Timeout = TimeSpan.FromSeconds(30);

        var json        = JsonSerializer.Serialize(requestBody);
        var httpContent = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response    = await client.PostAsync(apiUrl, httpContent);
        var body        = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode) return string.Empty;

        return JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()?.Trim()
            ?? string.Empty;
    }

    public async Task<string> GenerateAnalogyAsync(ImageAnalysisResult analysis, string contentText)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var apiUrl = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";
        var model  = config["OpenAI:MiniModel"] ?? "gpt-4o-mini";

        var prompt = $"""
            You are a video scriptwriter. Using the content and image analysis below, write ONE real-world analogy or concrete example that explains the core idea simply.

            USER CONTENT:
            {contentText[..Math.Min(contentText.Length, 2000)]}

            IMAGE TOPIC: {analysis.Topic}
            IMAGE DESCRIPTION: {analysis.Description}
            KEY CONCEPTS: {string.Join(", ", analysis.KeyConcepts.Take(5))}

            Rules:
            - 2-3 sentences max
            - Conversational tone — something a narrator says naturally mid-video
            - No bullet points, no headers, just plain flowing text
            - Start with a natural lead-in like "Think of it like...", "It's similar to...", or "Imagine..."
            """;

        var requestBody = new
        {
            model,
            max_tokens = 150,
            messages   = new[] { new { role = "user", content = prompt } }
        };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(
            new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        client.Timeout = TimeSpan.FromSeconds(30);

        var json        = JsonSerializer.Serialize(requestBody);
        var httpContent = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response    = await client.PostAsync(apiUrl, httpContent);
        var body        = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode) return string.Empty;

        return JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()?.Trim()
            ?? string.Empty;
    }
}
