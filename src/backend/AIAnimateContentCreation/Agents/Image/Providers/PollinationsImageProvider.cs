using AIAnimateContentCreation.Agents.Image.Contracts;
namespace AIAnimateContentCreation.Agents.Image.Providers;

/// <summary>
/// Pollinations.ai free image generation.
/// Quality pool (flux-realism / flux-3d / flux) — 1 concurrent, 3 s minimum gap.
/// Turbo pool (flux / turbo) — 2 concurrent, 2 s minimum gap.
/// </summary>
public class PollinationsImageProvider(IHttpClientFactory httpClientFactory) : IImageProvider
{
    // ── Quality pool ─────────────────────────────────────────────────────────
    private static readonly SemaphoreSlim QualitySlim = new(1, 1);
    private static DateTime _qualityLastEnd = DateTime.MinValue;
    private static readonly Lock _qualityLock = new();

    // ── Turbo pool ────────────────────────────────────────────────────────────
    private static readonly SemaphoreSlim TurboSlim = new(2, 2);
    private static DateTime _turboLastEnd = DateTime.MinValue;
    private static readonly Lock _turboLock = new();

    public async Task<byte[]> FetchAsync(ImageGenerationRequest request)
    {
        var (width, height) = ResolveSize(request.AspectRatio);
        return request.Model.ToLowerInvariant() switch
        {
            "studio-3d" or "pixar-3d" => await FetchQualityAsync(request.Prompt, ["flux-3d", "flux-realism", "flux"], width, height),
            "cinematic"               => await FetchQualityAsync(request.Prompt, ["flux-realism", "flux"], width, height),
            "cinematic-fast"          => await FetchTurboAsync(request.Prompt, width, height),
            _                         => await FetchQualityAsync(request.Prompt, [ParseModel(request.Model)], width, height)
        };
    }

    // ── Quality pool path ─────────────────────────────────────────────────────

    private async Task<byte[]> FetchQualityAsync(string prompt, string[] models, int width, int height)
    {
        await EnterQualityAsync();
        try
        {
            var client  = CreateClient();
            var encoded = Uri.EscapeDataString(prompt.Length > 400 ? prompt[..400] : prompt);

            foreach (var model in models)
            {
                var url = BuildUrl(encoded, model, width, height);
                try
                {
                    var bytes = await client.GetByteArrayAsync(url);
                    if (IsValid(bytes)) return bytes;
                }
                catch { }
                await Task.Delay(500);
            }
            throw new InvalidOperationException("Pollinations quality pool: all models exhausted.");
        }
        finally { ExitQuality(); }
    }

    // ── Turbo pool path ───────────────────────────────────────────────────────

    private async Task<byte[]> FetchTurboAsync(string prompt, int width, int height)
    {
        await EnterTurboAsync();
        try
        {
            var client  = CreateClient();
            var encoded = Uri.EscapeDataString(prompt.Length > 350 ? prompt[..350] : prompt);

            foreach (var model in new[] { "flux", "turbo" })
            {
                var url = BuildUrl(encoded, model, width, height);
                try
                {
                    var bytes = await client.GetByteArrayAsync(url);
                    if (IsValid(bytes)) return bytes;
                }
                catch { }
                await Task.Delay(500);
            }
            throw new InvalidOperationException("Pollinations turbo pool: all models exhausted.");
        }
        finally { ExitTurbo(); }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string BuildUrl(string encodedPrompt, string model, int w, int h) =>
        $"https://image.pollinations.ai/prompt/{encodedPrompt}" +
        $"?width={w}&height={h}&model={model}&nologo=true&seed={Random.Shared.Next()}";

    private static (int Width, int Height) ResolveSize(string aspectRatio) => aspectRatio switch
    {
        "16:9" => (1920, 1080),
        "1:1" => (1080, 1080),
        "3:4" => (1080, 1440),
        _ => (1080, 1920)
    };

    private static string ParseModel(string fullModel) =>
        fullModel.Contains(':') ? fullModel.Split(':')[1] : "flux";

    private static bool IsValid(byte[] b) => b.Length >= 2048;

    private HttpClient CreateClient()
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(25);
        return client;
    }

    // ── Rate-limit guards ─────────────────────────────────────────────────────

    private static async Task EnterQualityAsync()
    {
        await QualitySlim.WaitAsync();
        TimeSpan gap;
        lock (_qualityLock)
        {
            var elapsed = DateTime.UtcNow - _qualityLastEnd;
            gap = elapsed < TimeSpan.FromSeconds(3) ? TimeSpan.FromSeconds(3) - elapsed : TimeSpan.Zero;
        }
        if (gap > TimeSpan.Zero) await Task.Delay(gap);
    }

    private static void ExitQuality()
    {
        lock (_qualityLock) _qualityLastEnd = DateTime.UtcNow;
        QualitySlim.Release();
    }

    private static async Task EnterTurboAsync()
    {
        await TurboSlim.WaitAsync();
        TimeSpan gap;
        lock (_turboLock)
        {
            var elapsed = DateTime.UtcNow - _turboLastEnd;
            gap = elapsed < TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) - elapsed : TimeSpan.Zero;
        }
        if (gap > TimeSpan.Zero) await Task.Delay(gap);
    }

    private static void ExitTurbo()
    {
        lock (_turboLock) _turboLastEnd = DateTime.UtcNow;
        TurboSlim.Release();
    }
}



