using AIAnimateContentCreation.Agents.Image.Contracts;
using System.Text.Json.Nodes;

namespace AIAnimateContentCreation.Agents.Image.Providers;

public class PexelsImageProvider(IHttpClientFactory httpClientFactory, IConfiguration config) : IImageProvider
{
    private static readonly SemaphoreSlim Slim = new(3, 3);

    public async Task<byte[]> FetchAsync(ImageGenerationRequest request)
    {
        var apiKey = config["Pexels:ApiKey"]
            ?? throw new InvalidOperationException("Pexels API key not configured.");

        var query   = string.Join(" ", request.Prompt.Split(' ').Take(8));
        var encoded = Uri.EscapeDataString(query);

        await Slim.WaitAsync();
        try
        {
            var client = CreateClient(apiKey);
            var json   = await client.GetStringAsync(
                $"https://api.pexels.com/v1/search?query={encoded}&per_page=10&orientation=portrait");

            var photos = JsonNode.Parse(json)?["photos"]?.AsArray()
                ?? throw new InvalidOperationException("No Pexels photos.");

            if (photos.Count == 0)
                throw new InvalidOperationException($"No Pexels results for: {query}");

            var pick = photos[Random.Shared.Next(Math.Min(5, photos.Count))];
            var url  = pick?["src"]?["large"]?.GetValue<string>()
                    ?? pick?["src"]?["medium"]?.GetValue<string>()
                    ?? throw new InvalidOperationException("No URL in Pexels response.");

            return await client.GetByteArrayAsync(url);
        }
        finally { Slim.Release(); }
    }

    private HttpClient CreateClient(string apiKey)
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.Add("Authorization", apiKey);
        return client;
    }
}



