using AIAnimateContentCreation.Agents.Image.Contracts;
using System.Text.Json.Nodes;

namespace AIAnimateContentCreation.Agents.Image.Providers;

public class PixabayImageProvider(IHttpClientFactory httpClientFactory, IConfiguration config) : IImageProvider
{
    public async Task<byte[]> FetchAsync(ImageGenerationRequest request)
    {
        var apiKey = config["Pixabay:ApiKey"]
            ?? throw new InvalidOperationException("Pixabay API key not configured.");

        // Derive image type from model suffix: pixabay-3d → "all" + category "3d-printing"
        var (imageType, category) = request.Model.ToLowerInvariant() switch
        {
            "pixabay-3d"           => ("all", "3d-printing"),
            "pixabay-illustration" => ("illustration", ""),
            _                      => ("illustration", "")
        };

        var query   = string.Join("+", request.Prompt.Split(' ').Take(6));
        var encoded = Uri.EscapeDataString(string.Join(" ", request.Prompt.Split(' ').Take(4)));
        var catParam = string.IsNullOrEmpty(category) ? "" : $"&category={category}";

        var client = CreateClient();
        var json = await client.GetStringAsync(
            $"https://pixabay.com/api/?key={apiKey}&q={encoded}&image_type={imageType}" +
            $"{catParam}&per_page=10&orientation=vertical&safesearch=true&min_width=800");

        var hits = JsonNode.Parse(json)?["hits"]?.AsArray()
            ?? throw new InvalidOperationException("No Pixabay results.");

        if (hits.Count == 0)
            throw new InvalidOperationException($"No Pixabay results for: {query}");

        var pick = hits[Random.Shared.Next(Math.Min(5, hits.Count))];
        var url  = pick?["largeImageURL"]?.GetValue<string>()
                ?? pick?["webformatURL"]?.GetValue<string>()
                ?? throw new InvalidOperationException("No URL in Pixabay response.");

        return await client.GetByteArrayAsync(url);
    }

    private HttpClient CreateClient()
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        return client;
    }
}



