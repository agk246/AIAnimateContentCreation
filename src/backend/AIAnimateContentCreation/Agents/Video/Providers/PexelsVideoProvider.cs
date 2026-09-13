using System.Text.Json.Nodes;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.Video.Providers;

public class PexelsVideoProvider(IHttpClientFactory httpClientFactory, IConfiguration config) : IVideoProvider
{
    private static readonly SemaphoreSlim Slim = new(3, 3);
    public string Name => "pexels-video";

    public async Task<byte[]> FetchAsync(VideoGenerationRequest request)
    {
        var apiKey = config["Pexels:ApiKey"]
            ?? throw new InvalidOperationException("Pexels API key not configured.");

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(2);
        client.DefaultRequestHeaders.Remove("Authorization");
        client.DefaultRequestHeaders.Add("Authorization", apiKey);

        var encoded = Uri.EscapeDataString(request.Prompt);

        await Slim.WaitAsync();
        try
        {
            var orientation = ResolveOrientation(request.VideoMode);
            var json = await client.GetStringAsync(
                $"https://api.pexels.com/v1/videos/search?query={encoded}&per_page=20&orientation={orientation}&size=large");

            var videos = JsonNode.Parse(json)?["videos"]?.AsArray()
                ?? throw new InvalidOperationException("No Pexels videos.");
            if (videos.Count == 0)
                throw new InvalidOperationException($"No Pexels videos for: {request.Prompt}");

            var ranked = videos
                .Select(v => new
                {
                    Node = v,
                    Duration = v?["duration"]?.GetValue<int>() ?? 0,
                    Height = v?["height"]?.GetValue<int>() ?? 0,
                    Id = v?["id"]?.GetValue<int>() ?? 0,
                })
                .Where(x => x.Duration >= 4)
                .OrderByDescending(x => x.Height)
                .ThenByDescending(x => x.Duration)
                .ThenBy(x => x.Id)
                .Take(10)
                .ToList();

            if (ranked.Count == 0)
                throw new InvalidOperationException("Pexels returned no valid ranked videos.");

            var pick = ranked[Math.Abs(request.SceneIndex) % ranked.Count].Node;
            var videoFiles = pick?["video_files"]?.AsArray() ?? [];
            var videoFile = videoFiles
                .Where(f => f?["file_type"]?.GetValue<string>() == "video/mp4")
                .OrderByDescending(f =>
                {
                    var h = f?["height"]?.GetValue<int>() ?? 0;
                    var w = f?["width"]?.GetValue<int>() ?? 0;
                    var ratioFit = FitsMode(w, h, request.VideoMode) ? 1_000_000 : 0;
                    return ratioFit + (w * h);
                })
                .FirstOrDefault();

            var url = videoFile?["link"]?.GetValue<string>()
                ?? throw new InvalidOperationException("No video file URL in Pexels response.");
            return await client.GetByteArrayAsync(url);
        }
        finally
        {
            Slim.Release();
        }
    }

    private static string ResolveOrientation(string mode) => VideoFormatProfile.Normalize(mode) switch
    {
        VideoFormatProfile.Long16x9 => "landscape",
        VideoFormatProfile.Feed1x1 => "square",
        _ => "portrait"
    };

    private static bool FitsMode(int width, int height, string mode) => VideoFormatProfile.Normalize(mode) switch
    {
        VideoFormatProfile.Long16x9 => width >= height,
        VideoFormatProfile.Feed1x1 => Math.Abs(width - height) <= Math.Max(width, height) * 0.25,
        _ => height >= width
    };
}
