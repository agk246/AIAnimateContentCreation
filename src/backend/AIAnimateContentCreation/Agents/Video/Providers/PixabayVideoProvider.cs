using System.Text.Json.Nodes;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.Video.Providers;

public class PixabayVideoProvider(IHttpClientFactory httpClientFactory, IConfiguration config) : IVideoProvider
{
    public string Name => "pixabay-video";

    public async Task<byte[]> FetchAsync(VideoGenerationRequest request)
    {
        var apiKey = config["Pixabay:ApiKey"]
            ?? throw new InvalidOperationException("Pixabay API key not configured.");

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(2);

        var encoded = Uri.EscapeDataString(request.Prompt);
        var orientation = ResolveOrientation(request.VideoMode);
        var url = $"https://pixabay.com/api/videos/?key={Uri.EscapeDataString(apiKey)}&q={encoded}&per_page=20&orientation={orientation}&safesearch=true";
        var json = await client.GetStringAsync(url);

        var hits = JsonNode.Parse(json)?["hits"]?.AsArray()
            ?? throw new InvalidOperationException("No Pixabay video hits.");
        if (hits.Count == 0)
            throw new InvalidOperationException($"No Pixabay videos for: {request.Prompt}");

        var ranked = hits
            .Select(h => new
            {
                Node = h,
                Id = h?["id"]?.GetValue<int>() ?? 0,
                Duration = h?["duration"]?.GetValue<int>() ?? 0,
                Width = h?["videos"]?["large"]?["width"]?.GetValue<int>()
                    ?? h?["videos"]?["medium"]?["width"]?.GetValue<int>() ?? 0,
                Height = h?["videos"]?["large"]?["height"]?.GetValue<int>()
                    ?? h?["videos"]?["medium"]?["height"]?.GetValue<int>() ?? 0,
            })
            .Where(x => x.Duration >= 4)
            .OrderByDescending(x => (FitsMode(x.Width, x.Height, request.VideoMode) ? 1_000_000_000 : 0) + (x.Width * x.Height))
            .ThenByDescending(x => x.Duration)
            .ThenBy(x => x.Id)
            .Take(12)
            .ToList();

        if (ranked.Count == 0)
            throw new InvalidOperationException("Pixabay returned no valid ranked videos.");

        var pick = ranked[Math.Abs(request.SceneIndex) % ranked.Count].Node;
        var mp4Url =
            pick?["videos"]?["large"]?["url"]?.GetValue<string>() ??
            pick?["videos"]?["medium"]?["url"]?.GetValue<string>() ??
            pick?["videos"]?["small"]?["url"]?.GetValue<string>() ??
            pick?["videos"]?["tiny"]?["url"]?.GetValue<string>();

        if (string.IsNullOrWhiteSpace(mp4Url))
            throw new InvalidOperationException("No playable MP4 URL in Pixabay response.");

        return await client.GetByteArrayAsync(mp4Url);
    }

    private static string ResolveOrientation(string mode) => VideoFormatProfile.Normalize(mode) switch
    {
        VideoFormatProfile.Long16x9 => "horizontal",
        _ => "vertical"
    };

    private static bool FitsMode(int width, int height, string mode) => VideoFormatProfile.Normalize(mode) switch
    {
        VideoFormatProfile.Long16x9 => width >= height,
        VideoFormatProfile.Feed1x1 => Math.Abs(width - height) <= Math.Max(width, height) * 0.25,
        _ => height >= width
    };
}
