using AIAnimateContentCreation.Agents.Image.Contracts;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace AIAnimateContentCreation.Agents.Image.Providers;

public class UnsplashImageProvider(IHttpClientFactory httpClientFactory, IConfiguration config) : IImageProvider
{
    private static readonly SemaphoreSlim Slim = new(3, 3);

    public async Task<byte[]> FetchAsync(ImageGenerationRequest request)
    {
        var accessKey = config["Unsplash:AccessKey"]
            ?? throw new InvalidOperationException("Unsplash access key not configured.");

        var query   = string.Join(" ", request.Prompt.Split(' ').Take(8));
        var encoded = Uri.EscapeDataString(query);

        await Slim.WaitAsync();
        try
        {
            var client = CreateClient(accessKey);
            var json   = await client.GetStringAsync(
                $"https://api.unsplash.com/search/photos?query={encoded}&per_page=10&orientation=portrait");

            var results = JsonNode.Parse(json)?["results"]?.AsArray()
                ?? throw new InvalidOperationException("No Unsplash results.");

            if (results.Count == 0)
                throw new InvalidOperationException($"No Unsplash results for: {query}");

            var pick = results[Random.Shared.Next(Math.Min(5, results.Count))];
            var url  = pick?["urls"]?["regular"]?.GetValue<string>()
                    ?? throw new InvalidOperationException("No URL in Unsplash response.");

            return await client.GetByteArrayAsync(url);
        }
        finally { Slim.Release(); }
    }

    private HttpClient CreateClient(string accessKey)
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Client-ID", accessKey);
        return client;
    }
}



