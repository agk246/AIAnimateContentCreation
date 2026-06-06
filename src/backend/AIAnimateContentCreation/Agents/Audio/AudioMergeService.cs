using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace AIAnimateContentCreation.Agents.Audio;

/// <summary>
/// Concatenates per-chunk audio files into a single narration track.
/// Inserts a short silence between each chunk so the merged audio breathes naturally.
/// Falls back to copying the first chunk if FFmpeg is unavailable.
/// Also merges per-chunk word-timing sidecar files (.subs.json) with correct offsets.
/// </summary>
public class AudioMergeService(
    AudioEnhancementService enhancement,
    ILogger<AudioMergeService> logger)
{
    private const double SilenceSecs = 0.35;

    /// <summary>
    /// Merges chunk audio files into <paramref name="outputPath"/>.
    /// Returns per-chunk start offsets (seconds) for subtitle merging.
    /// </summary>
    public async Task<List<double>> MergeChunksAsync(List<string> chunkPaths, string outputPath)
    {
        if (chunkPaths is null || chunkPaths.Count == 0)
            throw new ArgumentException("At least one chunk path is required.", nameof(chunkPaths));
        if (string.IsNullOrWhiteSpace(outputPath))
            throw new ArgumentException("Output path is required.", nameof(outputPath));

        if (chunkPaths.Count == 1)
        {
            logger.LogInformation("[AudioMerge] Single chunk - copying directly, no merge needed.");
            File.Copy(chunkPaths[0], outputPath, overwrite: true);
            return [0.0];
        }

        var ffmpegPath = enhancement.ResolveFfmpegPath();
        if (ffmpegPath == null)
        {
            // FFmpeg not available - fall back to first chunk so audio is still present.
            logger.LogWarning("[AudioMerge] FFmpeg not found - falling back to first chunk only. Install FFmpeg for proper chunk merging.");
            File.Copy(chunkPaths[0], outputPath, overwrite: true);
            return Enumerable.Range(0, chunkPaths.Count).Select(_ => 0.0).ToList();
        }

        var sessionDir = Path.GetDirectoryName(outputPath)!;
        // Use output filename as suffix so concurrent scene tasks never share temp files.
        var uniqueId = Path.GetFileNameWithoutExtension(outputPath);
        var silencePath = Path.Combine(sessionDir, $"_silence_{uniqueId}.mp3");
        var concatPath = Path.Combine(sessionDir, $"_concat_{uniqueId}.txt");

        try
        {
            logger.LogInformation("[AudioMerge] Merging {Count} chunks with {Silence}s silence between each.", chunkPaths.Count, SilenceSecs);

            await RunFfmpegAsync(ffmpegPath,
                $"-y -f lavfi -i anullsrc=r=24000:cl=mono " +
                $"-t {SilenceSecs.ToString("F2", CultureInfo.InvariantCulture)} " +
                $"-c:a libmp3lame -q:a 9 \"{silencePath}\"");

            var sb = new StringBuilder();
            for (int i = 0; i < chunkPaths.Count; i++)
            {
                sb.AppendLine($"file '{chunkPaths[i].Replace("\\", "/")}'");
                if (i < chunkPaths.Count - 1)
                    sb.AppendLine($"file '{silencePath.Replace("\\", "/")}'");
            }
            await File.WriteAllTextAsync(concatPath, sb.ToString());

            await RunFfmpegAsync(ffmpegPath,
                $"-y -f concat -safe 0 -i \"{concatPath}\" -c:a libmp3lame -q:a 4 \"{outputPath}\"");

            var offsets = new List<double>();
            double cursor = 0.0;
            foreach (var path in chunkPaths)
            {
                offsets.Add(cursor);
                cursor += GetChunkDuration(path) + SilenceSecs;
            }

            logger.LogInformation("[AudioMerge] Merged successfully -> {Output}", Path.GetFileName(outputPath));
            return offsets;
        }
        finally
        {
            if (File.Exists(silencePath)) File.Delete(silencePath);
            if (File.Exists(concatPath)) File.Delete(concatPath);
        }
    }

    /// <summary>
    /// Reads each chunk's .subs.json, shifts timings by the chunk's start offset,
    /// and writes a single merged .subs.json next to <paramref name="outputAudioPath"/>.
    /// </summary>
    public async Task MergeSubtitlesAsync(
        List<string> chunkAudioPaths, string outputAudioPath, List<double> offsets)
    {
        var allWords = new List<object>();

        for (int i = 0; i < chunkAudioPaths.Count; i++)
        {
            var subsPath = Path.ChangeExtension(chunkAudioPaths[i], ".subs.json");
            if (!File.Exists(subsPath)) continue;

            try
            {
                var json = await File.ReadAllTextAsync(subsPath);
                using var doc = JsonDocument.Parse(json);
                var offset = i < offsets.Count ? offsets[i] : 0.0;

                foreach (var word in doc.RootElement.EnumerateArray())
                {
                    allWords.Add(new
                    {
                        w = word.GetProperty("w").GetString() ?? "",
                        s = word.GetProperty("s").GetDouble() + offset,
                        e = word.GetProperty("e").GetDouble() + offset
                    });
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[AudioMerge] Failed to merge subtitle sidecar for chunk {ChunkPath}", chunkAudioPaths[i]);
            }
        }

        if (allWords.Count > 0)
        {
            var mergedSubsPath = Path.ChangeExtension(outputAudioPath, ".subs.json");
            await File.WriteAllTextAsync(mergedSubsPath, JsonSerializer.Serialize(allWords));
            logger.LogInformation("[AudioMerge] Subtitle sidecar merged - {Count} word entries.", allWords.Count);
        }
    }

    private static double GetChunkDuration(string chunkAudioPath)
    {
        try
        {
            var subsPath = Path.ChangeExtension(chunkAudioPath, ".subs.json");
            if (!File.Exists(subsPath)) return 3.0;

            using var doc = JsonDocument.Parse(File.ReadAllText(subsPath));
            var lastEnd = doc.RootElement.EnumerateArray()
                .Select(w => w.GetProperty("e").GetDouble())
                .DefaultIfEmpty(3.0)
                .Max();

            return lastEnd + 0.2;
        }
        catch
        {
            return 3.0;
        }
    }

    private static async Task RunFfmpegAsync(string ffmpegPath, string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = arguments,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start FFmpeg.");

        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stderr = await stderrTask;
        await stdoutTask;

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg audio merge failed (exit {process.ExitCode}): {stderr}");
    }
}
