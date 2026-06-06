using AIAnimateContentCreation.Agents.Image.Contracts;
using System.Text.Json.Nodes;

namespace AIAnimateContentCreation.Agents.Image.Providers;

/// <summary>
/// Openverse provider (openly licensed media index).
/// No API key required for basic anonymous usage.
/// </summary>
public class OpenverseImageProvider(IHttpClientFactory httpClientFactory) : IImageProvider
{
    private static readonly SemaphoreSlim Slim = new(3, 3);

    public async Task<byte[]> FetchAsync(ImageGenerationRequest request)
    {
        var query = string.Join(" ", request.Prompt.Split(' ').Take(8));
        var encoded = Uri.EscapeDataString(query);

        await Slim.WaitAsync();
        try
        {
            var client = CreateClient();
            var json = await client.GetStringAsync(
                $"https://api.openverse.org/v1/images?q={encoded}&page_size=20");

            var results = JsonNode.Parse(json)?["results"]?.AsArray()
                ?? throw new InvalidOperationException("No Openverse results.");

            if (results.Count == 0)
                throw new InvalidOperationException($"No Openverse results for: {query}");

            var shuffled = results.OrderBy(_ => Guid.NewGuid()).Take(Math.Min(8, results.Count));
            foreach (var item in shuffled)
            {
                var url = item?["url"]?.GetValue<string>()
                    ?? item?["thumbnail"]?.GetValue<string>();

                if (string.IsNullOrWhiteSpace(url)) continue;

                try
                {
                    return await client.GetByteArrayAsync(url);
                }
                catch
                {
                    // Try another candidate if this one fails/hotlink blocks.
                }
            }

            throw new InvalidOperationException("Openverse results found, but no downloadable image URL succeeded.");
        }
        finally { Slim.Release(); }
    }

    private HttpClient CreateClient()
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(25);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "AIAnimateContentCreation/1.0");
        return client;
    }
}



