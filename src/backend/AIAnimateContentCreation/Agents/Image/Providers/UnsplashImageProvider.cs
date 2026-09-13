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
            var orientation = ResolveOrientation(request.AspectRatio);
            var json   = await client.GetStringAsync(
                $"https://api.unsplash.com/search/photos?query={encoded}&per_page=20&orientation={orientation}");

            var results = JsonNode.Parse(json)?["results"]?.AsArray()
                ?? throw new InvalidOperationException("No Unsplash results.");

            if (results.Count == 0)
                throw new InvalidOperationException($"No Unsplash results for: {query}");

            var ranked = results
                .OrderByDescending(p => p?["width"]?.GetValue<int>() ?? 0)
                .ThenByDescending(p => p?["height"]?.GetValue<int>() ?? 0)
                .Take(Math.Min(8, results.Count))
                .ToArray();

            var pick = ranked[Random.Shared.Next(ranked.Length)];
            var url  = pick?["urls"]?["full"]?.GetValue<string>()
                    ?? pick?["urls"]?["regular"]?.GetValue<string>()
                    ?? throw new InvalidOperationException("No URL in Unsplash response.");

            return await client.GetByteArrayAsync(url);
        }
        finally { Slim.Release(); }
    }

    private static string ResolveOrientation(string aspectRatio) => aspectRatio switch
    {
        "16:9" => "landscape",
        "1:1" => "squarish",
        _ => "portrait"
    };

    private HttpClient CreateClient(string accessKey)
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Client-ID", accessKey);
        return client;
    }
}



