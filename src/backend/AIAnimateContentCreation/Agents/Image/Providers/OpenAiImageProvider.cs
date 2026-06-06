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
        var size  = model switch
        {
            "gpt-image-1"      => "1024x1536",
            "gpt-image-1-mini" => "1024x1024",
            "dall-e-3"         => "1024x1792",
            _                  => "1024x1024"
        };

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
}



