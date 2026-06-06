using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace AIAnimateContentCreation.Agents.Audio;

/// <summary>
/// Post-processes a TTS audio file with three broadcast-quality FFmpeg filters:
///   volume      — lifts level so voice cuts through background music
///   acompressor — evens out peaks/valleys like a broadcast limiter
///   loudnorm    — EBU R128 target (-14 LUFS) used by YouTube and Instagram
/// Enhancement is non-fatal: if FFmpeg is unavailable the file is returned unchanged.
/// </summary>
public class AudioEnhancementService(IConfiguration config, ILogger<AudioEnhancementService> logger)
{
    private const string AudioFilter =
        "volume=1.8,acompressor=threshold=-18dB:ratio=2.5:attack=20:release=200,loudnorm";

    public async Task EnhanceAsync(string audioPath)
    {
        if (string.IsNullOrWhiteSpace(audioPath))
            throw new ArgumentException("Audio path is required.", nameof(audioPath));
        if (!File.Exists(audioPath))
            throw new FileNotFoundException("Audio file not found.", audioPath);

        var ffmpegPath = ResolveFfmpegPath();
        if (ffmpegPath == null)
        {
            logger.LogWarning("[AudioEnhancement] FFmpeg not found — skipping enhancement for {Path}", audioPath);
            return;
        }

        var tmpPath = audioPath + ".enhanced.mp3";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName               = ffmpegPath,
                Arguments              = $"-y -i \"{audioPath}\" -af \"{AudioFilter}\" \"{tmpPath}\"",
                RedirectStandardError  = true,
                RedirectStandardOutput = true,
                UseShellExecute        = false,
                CreateNoWindow         = true
            };

            using var process = Process.Start(psi);
            if (process == null) return;

            var stderrTask = process.StandardError.ReadToEndAsync();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            var stderr = await stderrTask;
            await stdoutTask;

            if (process.ExitCode == 0 && File.Exists(tmpPath) && new FileInfo(tmpPath).Length > 1000)
            {
                ReplaceAudioFile(tmpPath, audioPath);
                logger.LogInformation("[AudioEnhancement] Enhanced {Path}", Path.GetFileName(audioPath));
            }
            else
            {
                logger.LogWarning("[AudioEnhancement] FFmpeg exited {Code}: {Err}", process.ExitCode, stderr[..Math.Min(200, stderr.Length)]);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("[AudioEnhancement] Skipped — {Msg}", ex.Message);
        }
        finally
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }
    }

    private static void ReplaceAudioFile(string sourcePath, string destinationPath)
    {
        var backupPath = destinationPath + ".bak";
        try
        {
            File.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors: true);
            if (File.Exists(backupPath))
                File.Delete(backupPath);
        }
        catch (PlatformNotSupportedException)
        {
            File.Copy(sourcePath, destinationPath, overwrite: true);
            File.Delete(sourcePath);
            if (File.Exists(backupPath))
                File.Delete(backupPath);
        }
    }

    // Matches VideoCreationService path resolution exactly — includes WinGet install location
    internal string? ResolveFfmpegPath()
    {
        var configPath = config["FFmpeg:Path"];
        if (!string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath)) return configPath;

        var machinePath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        var userPath    = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)    ?? "";
        foreach (var dir in (machinePath + ";" + userPath).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }

        // WinGet install path (common on Windows 11)
        var localAppData   = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetPackages))
        {
            var match = Directory.GetFiles(wingetPackages, "ffmpeg.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (match != null) return match;
        }

        return null;
    }
}
