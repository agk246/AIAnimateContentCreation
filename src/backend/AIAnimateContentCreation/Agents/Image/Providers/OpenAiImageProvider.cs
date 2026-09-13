using AIAnimateContentCreation.Agents.Image.Contracts;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIAnimateContentCreation.Agents.Image.Providers;

public class OpenAiImageProvider(IHttpClientFactory httpClientFactory, IConfiguration config) : IImageProvider
{
    private static readonly HashSet<string> Base64Models =
        ["gpt-image-1", "gpt-image-1-mini"];

    public async Task<byte[]> FetchAsync(ImageGenerationRequest request)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");

        var model = request.Model;
        var size = ResolveSize(model, request.AspectRatio);

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var body     = JsonSerializer.Serialize(new { model, prompt = request.Prompt, n = 1, size });
        var response = await client.PostAsync(
            "https://api.openai.com/v1/images/generations",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException(
                $"OpenAI image generation failed [{model}] ({(int)response.StatusCode}): {err}");
        }

        var json     = await response.Content.ReadAsStringAsync();
        var dataNode = JsonNode.Parse(json)?["data"]?[0];

        if (Base64Models.Contains(model))
        {
            var b64 = dataNode?["b64_json"]?.GetValue<string>()
                ?? throw new InvalidOperationException($"No b64_json from {model}.");
            return Convert.FromBase64String(b64);
        }

        var imageUrl = dataNode?["url"]?.GetValue<string>()
            ?? throw new InvalidOperationException($"No URL from {model}.");

        return await client.GetByteArrayAsync(imageUrl);
    }

    private static string ResolveSize(string model, string aspectRatio)
    {
        if (model == "gpt-image-1-mini")
            return "1024x1024";

        return aspectRatio switch
        {
            "16:9" => model == "dall-e-3" ? "1792x1024" : "1536x1024",
            "1:1" => "1024x1024",
            "3:4" => "1024x1536",
            _ => model == "dall-e-3" ? "1024x1792" : "1024x1536"
        };
    }
}



