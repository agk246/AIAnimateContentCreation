using System.Diagnostics;
using System.Runtime.Versioning;
using System.Speech.Synthesis;
using System.Text.Json;

namespace AIAnimateContentCreation.Services;

[SupportedOSPlatform("windows")]
public class SapiTtsService(IConfiguration config)
{
    private static readonly Dictionary<string, (VoiceGender Gender, string? NameHint)> VoiceMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["echo"]    = (VoiceGender.Male,   null),
        ["alloy"]   = (VoiceGender.Female, null),
        ["fable"]   = (VoiceGender.Female, null),
        ["onyx"]    = (VoiceGender.Male,   null),
        ["nova"]    = (VoiceGender.Female, null),
        ["shimmer"] = (VoiceGender.Female, null),
    };

    public async Task<string> GenerateAndSaveAsync(string text, string outputPath, string voice)
    {
        var wavPath = Path.ChangeExtension(outputPath, ".wav");
        var (gender, _) = VoiceMap.GetValueOrDefault(voice, (VoiceGender.Neutral, null));

        // Collect per-word start times from SpeakProgress events
        var wordStarts = new List<(string Word, double StartSec)>();

        await Task.Run(() =>
        {
            using var synth = new SpeechSynthesizer();
            synth.SelectVoiceByHints(gender, VoiceAge.Adult);
            synth.Rate = 1;
            synth.Volume = 100;
            synth.SetOutputToWaveFile(wavPath);

            // SpeakProgress fires synchronously on the synthesis thread for each word boundary
            synth.SpeakProgress += (_, e) =>
            {
                if (e.CharacterCount <= 0) return;
                var end = Math.Min(e.CharacterPosition + e.CharacterCount, text.Length);
                var word = text[e.CharacterPosition..end].Trim();
                if (!string.IsNullOrWhiteSpace(word))
                    wordStarts.Add((word, e.AudioPosition.TotalSeconds));
            };

            synth.Speak(text);
            synth.SetOutputToDefaultAudioDevice();
        });

        // Read total duration from WAV header before converting
        var totalSec = ReadWavDurationSeconds(wavPath);

        await ConvertWavToMp3Async(wavPath, outputPath);
        if (File.Exists(wavPath)) File.Delete(wavPath);

        // Save word-level sidecar: word N ends where word N+1 starts
        if (wordStarts.Count > 0 && totalSec > 0)
        {
            var subs = wordStarts.Select((w, i) => new
            {
                w = w.Word,
                s = w.StartSec,
                e = i + 1 < wordStarts.Count ? wordStarts[i + 1].StartSec : totalSec
            });
            var subsPath = Path.ChangeExtension(outputPath, ".subs.json");
            await File.WriteAllTextAsync(subsPath, JsonSerializer.Serialize(subs));
        }

        return outputPath;
    }

    private static double ReadWavDurationSeconds(string wavPath)
    {
        try
        {
            using var fs = File.OpenRead(wavPath);
            if (fs.Length < 44) return 0;
            using var br = new BinaryReader(fs);
            br.BaseStream.Seek(24, SeekOrigin.Begin);
            var sampleRate = br.ReadInt32();
            br.BaseStream.Seek(32, SeekOrigin.Begin);
            var blockAlign = br.ReadInt16();
            br.BaseStream.Seek(40, SeekOrigin.Begin);
            var dataSize = br.ReadInt32();
            return sampleRate > 0 && blockAlign > 0 ? (double)dataSize / (sampleRate * blockAlign) : 0;
        }
        catch { return 0; }
    }

    private async Task ConvertWavToMp3Async(string wavPath, string mp3Path)
    {
        var ffmpegPath = ResolveFfmpegPath();
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = $"-y -i \"{wavPath}\" -codec:a libmp3lame -qscale:a 4 \"{mp3Path}\"",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start FFmpeg.");
        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stderr = await stderrTask;
        await stdoutTask;

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg WAV→MP3 failed: {stderr}");
    }

    private string ResolveFfmpegPath()
    {
        var configPath = config["FFmpeg:Path"];
        if (!string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath)) return configPath;

        var machinePath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        var userPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        foreach (var dir in (machinePath + ";" + userPath).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var match = Directory.GetFiles(
            Path.Combine(localAppData, "Microsoft", "WinGet", "Packages"),
            "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (match != null) return match;

        throw new InvalidOperationException("FFmpeg not found.");
    }
}
