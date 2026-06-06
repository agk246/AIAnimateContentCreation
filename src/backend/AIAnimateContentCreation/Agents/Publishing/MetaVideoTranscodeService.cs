using System.Diagnostics;
using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.Publishing;

/// <summary>
/// Centralized FFmpeg/FFprobe transcode and probe logic shared by Meta publishers.
/// </summary>
public sealed class MetaVideoTranscodeService(IVideoToolResolver videoToolResolver) : IMetaVideoTranscodeService
{
    /// <inheritdoc />
    public async Task<string> TranscodeForInstagramAsync(string inputPath)
    {
        var outputPath = Path.Combine(
            Path.GetDirectoryName(inputPath)!,
            Path.GetFileNameWithoutExtension(inputPath) + "_ig.mp4");

        var ffmpeg = videoToolResolver.ResolveFfmpegPath();
        var hasAudio = await ProbeHasAudioAsync(inputPath);
        var srcDur = await ProbeDurationAsync(inputPath);
        var trimArg = srcDur > 90 ? "-t 90 " : string.Empty;

        string args;
        if (hasAudio)
        {
            args =
                $"-y -i \"{inputPath}\" " +
                "-filter_complex \"[0:v]scale=1080:1920:force_original_aspect_ratio=decrease," +
                "pad=1080:1920:(ow-iw)/2:(oh-ih)/2:color=black,fps=30,format=yuv420p[vout]\" " +
                "-map \"[vout]\" -map 0:a:0 " +
                "-c:v libx264 -profile:v main -level:v 4.0 -preset veryfast " +
                "-b:v 3500k -maxrate 5000k -bufsize 5000k " +
                "-c:a aac -ar 48000 -ac 2 -b:a 128k " +
                $"-movflags +faststart {trimArg}" +
                $"\"{outputPath}\"";
        }
        else
        {
            args =
                $"-y -i \"{inputPath}\" -f lavfi -i \"anullsrc=r=48000:cl=stereo\" " +
                "-filter_complex \"[0:v]scale=1080:1920:force_original_aspect_ratio=decrease," +
                "pad=1080:1920:(ow-iw)/2:(oh-ih)/2:color=black,fps=30,format=yuv420p[vout]\" " +
                "-map \"[vout]\" -map 1:a " +
                "-c:v libx264 -profile:v main -level:v 4.0 -preset veryfast " +
                "-b:v 3500k -maxrate 5000k -bufsize 5000k " +
                "-c:a aac -ar 48000 -ac 2 -b:a 128k " +
                $"-shortest -movflags +faststart {trimArg}" +
                $"\"{outputPath}\"";
        }

        await RunFfmpegAsync(ffmpeg, args, "Instagram");
        return outputPath;
    }

    /// <inheritdoc />
    public async Task<string> TranscodeForFacebookAsync(string inputPath)
    {
        var outputPath = Path.Combine(
            Path.GetDirectoryName(inputPath)!,
            Path.GetFileNameWithoutExtension(inputPath) + "_fb.mp4");

        var ffmpeg = videoToolResolver.ResolveFfmpegPath();
        var args =
            $"-y -i \"{inputPath}\" " +
            "-filter_complex \"[0:v]scale=1080:1920:force_original_aspect_ratio=decrease," +
            "pad=1080:1920:(ow-iw)/2:(oh-ih)/2:color=black,fps=30,format=yuv420p[vout]\" " +
            "-map \"[vout]\" -map 0:a:0 " +
            "-c:v libx264 -profile:v baseline -level:v 4.0 -preset veryfast " +
            "-c:a aac -ar 48000 -ac 2 -b:a 128k " +
            "-movflags +faststart " +
            $"\"{outputPath}\"";

        await RunFfmpegAsync(ffmpeg, args, "Facebook");
        return outputPath;
    }

    /// <inheritdoc />
    public async Task<double> ProbeDurationAsync(string videoPath, double fallbackSeconds = 30)
    {
        try
        {
            var ffprobePath = videoToolResolver.ResolveFfprobePath();
            if (ffprobePath == null) return fallbackSeconds;

            var psi = new ProcessStartInfo
            {
                FileName = ffprobePath,
                Arguments = $"-v error -show_entries format=duration -of csv=p=0 \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi)!;
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return double.TryParse(output.Trim(), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : fallbackSeconds;
        }
        catch
        {
            return fallbackSeconds;
        }
    }

    private async Task<bool> ProbeHasAudioAsync(string videoPath)
    {
        try
        {
            var ffprobePath = videoToolResolver.ResolveFfprobePath();
            if (ffprobePath == null) return true;

            var psi = new ProcessStartInfo
            {
                FileName = ffprobePath,
                Arguments = $"-v error -select_streams a:0 -show_entries stream=codec_type -of csv=p=0 \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi)!;
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return output.Trim().Equals("audio", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    private static async Task RunFfmpegAsync(string ffmpegPath, string args, string target)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)!;
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg transcode for {target} failed: {stderr}");
    }
}
