using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIAnimateContentCreation.Agents.Scene.Contracts;

namespace AIAnimateContentCreation.Agents.Scene;

/// <summary>
/// Default OpenAI chat transport for Scene agent operations.
/// </summary>
public sealed class SceneModelClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration config) : ISceneModelClient
{
    /// <inheritdoc />
    public async Task<string> CompleteChatAsync(
        string model,
        int maxTokens,
        IReadOnlyList<object> messages,
        CancellationToken ct = default)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var apiUrl = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            messages
        };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var payload = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8);
        payload.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        var response = await client.PostAsync(apiUrl, payload, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"OpenAI SceneModelClient failed {(int)response.StatusCode}: {body}");

        return JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? string.Empty;
    }
}
