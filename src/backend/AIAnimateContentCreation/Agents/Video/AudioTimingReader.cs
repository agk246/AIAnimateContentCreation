using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.Video;

/// <summary>
/// Default duration reader for scene audio files.
/// Uses ffprobe first, then subtitle sidecar fallback.
/// </summary>
public sealed class AudioTimingReader(IVideoToolResolver videoToolResolver) : IAudioTimingReader
{
    /// <inheritdoc />
    public async Task<double> GetAudioDurationAsync(string audioPath)
    {
        var ffprobePath = videoToolResolver.ResolveFfprobePath();
        if (ffprobePath != null)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = ffprobePath,
                    Arguments = $"-v quiet -show_entries format=duration -of csv=p=0 \"{audioPath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var process = Process.Start(psi)!;
                var output = await process.StandardOutput.ReadToEndAsync();
                await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                if (double.TryParse(output.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0)
                    return d;
            }
            catch
            {
                // fall through
            }
        }

        try
        {
            var subsPath = Path.ChangeExtension(audioPath, ".subs.json");
            if (!File.Exists(subsPath))
                return 0;

            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(subsPath));
            var items = doc.RootElement.EnumerateArray().ToArray();
            if (items.Length == 0)
                return 0;

            var lastEnd = items[^1].GetProperty("e").GetDouble();
            if (lastEnd > 1000) lastEnd /= 1000.0;
            return lastEnd + 0.5;
        }
        catch
        {
            return 0;
        }
    }
}
