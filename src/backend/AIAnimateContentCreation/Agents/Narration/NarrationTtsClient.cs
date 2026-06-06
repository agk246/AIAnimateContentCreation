using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using AIAnimateContentCreation.Agents.Narration.Contracts;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Narration;

/// <summary>
/// Resolves the configured TTS provider (Edge, SAPI, OpenAI) and generates chunk audio.
/// </summary>
public class NarrationTtsClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    EdgeTtsService edgeTts,
    IServiceProvider serviceProvider) : INarrationTtsClient
{
    private static readonly HashSet<string> EnglishVariants =
        new(StringComparer.OrdinalIgnoreCase) { "english", "english-indian" };

    /// <summary>
    /// Generates a single chunk audio file with the current TTS provider strategy.
    /// </summary>
    public async Task GenerateChunkAsync(string text, string outputPath, string voice, string language)
    {
        var isEnglish = EnglishVariants.Contains(language);
        var ttsModel = isEnglish ? (config["OpenAI:VoiceModel"] ?? "edge-tts") : "edge-tts";

        if (ttsModel.Equals("sapi", StringComparison.OrdinalIgnoreCase))
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("SAPI TTS is only supported on Windows.");
            }

            var sapiTts = serviceProvider.GetRequiredService<SapiTtsService>();
            await GenerateWithSapiAsync(sapiTts, text, outputPath, voice);
            return;
        }

        if (ttsModel.Equals("edge-tts", StringComparison.OrdinalIgnoreCase))
        {
            await edgeTts.GenerateAndSaveAsync(text, outputPath, voice, language);
            return;
        }

        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.StartsWith("__set_", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("OpenAI API key not configured.");
        }

        var requestBody = new { model = ttsModel, input = text, voice };
        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var json = JsonSerializer.Serialize(requestBody);
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await client.PostAsync("https://api.openai.com/v1/audio/speech", content);

        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException(
                $"TTS generation failed [{voice}] ({(int)response.StatusCode}): {err}");
        }

        await File.WriteAllBytesAsync(outputPath, await response.Content.ReadAsByteArrayAsync());
    }

    [SupportedOSPlatform("windows")]
    private static Task GenerateWithSapiAsync(
        SapiTtsService sapiTts,
        string text,
        string outputPath,
        string voice) =>
        sapiTts.GenerateAndSaveAsync(text, outputPath, voice);
}
