using System.Diagnostics;
using System.Globalization;
using System.Text;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Services;

public record SceneClipData(
    string SourcePath,
    string AudioPath,
    string SubtitleText,
    string HookText = "",
    string Language = "english",
    bool IsDiagram = false,
    bool PreserveFrame = false
)
{
    public bool IsVideoSource => Path.GetExtension(SourcePath).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
};

public record BrandConfig(
    string ChannelName,
    string? LogoPath,
    string PrimaryColor,
    string AccentColor,
    int SubtitleFontSize,
    double LogoOpacity,
    int LogoWidthPx
);

public class VideoCreationService(
    IConfiguration config,
    IVideoToolResolver videoToolResolver,
    IAudioTimingReader audioTimingReader,
    IVideoFilterBuilder videoFilterBuilder)
{
    private static readonly string[] SceneColors =
        ["0x6d28d9", "0xdb2777", "0x0284c7", "0x059669", "0xd97706"];

    private BrandConfig ReadBrandConfig()
    {
        var logoPath = config["Brand:LogoPath"];
        if (!string.IsNullOrWhiteSpace(logoPath) && !Path.IsPathRooted(logoPath))
        {
            var root = AppContext.BaseDirectory;
            logoPath = Path.GetFullPath(Path.Combine(root, logoPath));
        }

        return new BrandConfig(
            ChannelName: config["Brand:ChannelName"] ?? "AI Learn",
            LogoPath: File.Exists(logoPath) ? logoPath : null,
            PrimaryColor: config["Brand:PrimaryColor"] ?? "0x6d28d9",
            AccentColor: config["Brand:AccentColor"] ?? "0xfbbf24",
            SubtitleFontSize: config.GetValue<int>("Brand:SubtitleFontSize", 36),
            LogoOpacity: config.GetValue<double>("Brand:LogoOpacity", 0.85),
            LogoWidthPx: config.GetValue<int>("Brand:LogoWidthPx", 160)
        );
    }

    /// <summary>
    /// Creates a brand card image: dark background (1080x1920) with centered logo.
    /// Falls back to a placeholder when FFmpeg fails.
    /// </summary>
    public async Task CreateBrandCardAsync(string outputPath, string logoPath)
    {
        string[] bgColors = ["0x0f0f1a", "0x1a1a2e", "0x0d1117", "0x1a1a1a"];
        var bgColor = bgColors[Random.Shared.Next(bgColors.Length)];
        var tmp = outputPath + ".tmp.png";
        try
        {
            await RunFfmpegAsync(
                $"-y -f lavfi -i \"color=c={bgColor}:s=1080x1920:r=1\" " +
                $"-i \"{logoPath}\" " +
                $"-filter_complex \"[1:v]scale=700:-1,format=rgba[logo];[0:v][logo]overlay=(W-w)/2:(H-h)/2\" " +
                $"-frames:v 1 \"{tmp}\"");

            if (File.Exists(tmp))
            {
                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(tmp, outputPath);
            }
        }
        catch
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            await CreatePlaceholderImageAsync(outputPath, 0);
        }
    }

    /// <summary>
    /// Resizes and crops image to exact target dimensions.
    /// contain=true keeps full image with padding; false fills frame with crop.
    /// </summary>
    public async Task FitToSceneAsync(string imagePath, int width = 1080, int height = 1920, bool contain = false)
    {
        var tmp = imagePath + ".fit.png";
        var vf = contain
            ? $"scale={width}:{height}:force_original_aspect_ratio=decrease,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=0x0f0f1a"
            : $"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}";

        try
        {
            await RunFfmpegAsync($"-y -i \"{imagePath}\" -vf \"{vf}\" \"{tmp}\"");
            if (File.Exists(tmp))
            {
                File.Delete(imagePath);
                File.Move(tmp, imagePath);
            }
        }
        catch
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    public async Task ExtractThumbnailAsync(string videoPath, string thumbPath)
        => await RunFfmpegAsync($"-y -i \"{videoPath}\" -frames:v 1 -q:v 2 \"{thumbPath}\"");

    public async Task CreatePreviewVideoFromImageAsync(string imagePath, string videoPath, string videoMode = "short", int seconds = 4)
    {
        var (width, height) = VideoFormatProfile.GetCanvas(videoMode);

        await RunFfmpegAsync(
            $"-y -loop 1 -i \"{imagePath}\" -t {seconds} " +
            $"-vf \"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}\" " +
            $"-c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p -r 30 -movflags +faststart \"{videoPath}\"");
    }

    public async Task NormalizeSceneVideoAsync(string inputVideoPath, string outputVideoPath, string videoMode = "short", int seconds = 8)
    {
        var (width, height) = VideoFormatProfile.GetCanvas(videoMode);

        await RunFfmpegAsync(
            $"-y -fflags +genpts -avoid_negative_ts make_zero -ss 0 -i \"{inputVideoPath}\" -t {seconds} " +
            $"-vf \"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}\" " +
            $"-an -c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p -r 30 -movflags +faststart \"{outputVideoPath}\"");
    }

    public async Task<string> CreateSilentAudioAsync(string outputPath, int durationSeconds = 4)
    {
        await RunFfmpegAsync($"-y -f lavfi -i \"anullsrc=r=44100:cl=mono\" -t {durationSeconds} -c:a libmp3lame -q:a 9 \"{outputPath}\"");
        return outputPath;
    }

    public async Task<string> CreatePlaceholderImageAsync(string outputPath, int sceneIndex, int width = 1080, int height = 1920)
    {
        var color = SceneColors[sceneIndex % SceneColors.Length];
        await RunFfmpegAsync($"-y -f lavfi -i \"color=c={color}:s={width}x{height}:r=1\" -frames:v 1 \"{outputPath}\"");
        return outputPath;
    }

    /// <summary>
    /// Assembles final video by generating per-scene clips then concatenating.
    /// </summary>
    public async Task<string> CreateAsync(List<SceneClipData> scenes, string outputPath, string videoMode = "short")
    {
        var sessionDir = Path.GetDirectoryName(outputPath)!;
        var tempClips = Enumerable.Range(0, scenes.Count)
            .Select(i => Path.Combine(sessionDir, $"clip_{i}.mkv"))
            .ToList();

        var brand = ReadBrandConfig();

        try
        {
            var sem = new SemaphoreSlim(2, 2);
            var clipTasks = scenes.Select((scene, i) => Task.Run(async () =>
            {
                await sem.WaitAsync();
                try
                {
                    var audioDuration = await audioTimingReader.GetAudioDurationAsync(scene.AudioPath);
                    var fontPath = videoFilterBuilder.ResolveFontPath(scene.Language);
                    var clipPath = tempClips[i];
                    var durationArg = audioDuration > 0
                        ? $"-t {audioDuration.ToString("F3", CultureInfo.InvariantCulture)}"
                        : "-shortest";

                    string ffmpegArgs;
                    if (brand.LogoPath != null)
                    {
                        var vfBase = videoFilterBuilder.BuildVideoFilter(scene, fontPath, audioDuration, i, brand, videoMode);
                        var logoW = brand.LogoWidthPx;
                        var logoAlpha = brand.LogoOpacity.ToString("F2", CultureInfo.InvariantCulture);
                        var filterComplex =
                            $"[0:v]{vfBase}[base];" +
                            $"[2:v]scale={logoW}:-1,format=rgba,colorchannelmixer=aa={logoAlpha}[logo];" +
                            $"[base][logo]overlay=W-w-20:H-h-20[outv]";

                        ffmpegArgs = scene.IsVideoSource
                            ? $"-y -fflags +genpts -avoid_negative_ts make_zero -stream_loop -1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" -i \"{brand.LogoPath}\" -filter_complex \"{filterComplex}\" -map [outv] -map 1:a:0 -af \"aresample=async=1:first_pts=0\" -c:v libx264 -preset veryfast -crf 18 -c:a pcm_s16le -muxpreload 0 -muxdelay 0 -pix_fmt yuv420p {durationArg} \"{clipPath}\""
                            : $"-y -framerate 30 -loop 1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" -i \"{brand.LogoPath}\" -filter_complex \"{filterComplex}\" -map [outv] -map 1:a:0 -c:v libx264 -preset veryfast -crf 18 -tune stillimage -c:a pcm_s16le -pix_fmt yuv420p -r 30 {durationArg} \"{clipPath}\"";
                    }
                    else
                    {
                        var vf = videoFilterBuilder.BuildVideoFilter(scene, fontPath, audioDuration, i, brand, videoMode);
                        ffmpegArgs = scene.IsVideoSource
                            ? $"-y -fflags +genpts -avoid_negative_ts make_zero -stream_loop -1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" -map 0:v:0 -map 1:a:0 -af \"aresample=async=1:first_pts=0\" -c:v libx264 -preset veryfast -crf 18 -c:a pcm_s16le -muxpreload 0 -muxdelay 0 -vf \"{vf}\" -pix_fmt yuv420p {durationArg} \"{clipPath}\""
                            : $"-y -framerate 30 -loop 1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" -map 0:v:0 -map 1:a:0 -c:v libx264 -preset veryfast -crf 18 -tune stillimage -c:a pcm_s16le -vf \"{vf}\" -pix_fmt yuv420p -r 30 {durationArg} \"{clipPath}\"";
                    }

                    await RunFfmpegAsync(ffmpegArgs);
                }
                finally
                {
                    sem.Release();
                }
            }));

            await Task.WhenAll(clipTasks);

            var concatListPath = Path.Combine(sessionDir, "concat.txt");
            var sb = new StringBuilder();
            foreach (var clip in tempClips)
                sb.AppendLine($"file '{clip.Replace("\\", "/")}'");
            await File.WriteAllTextAsync(concatListPath, sb.ToString());

            await RunFfmpegAsync(
                $"-y -f concat -safe 0 -i \"{concatListPath}\" " +
                $"-fflags +genpts -vsync cfr -af \"aresample=async=1:first_pts=0\" " +
                $"-c:v libx264 -preset veryfast -crf 18 -c:a aac -b:a 192k -movflags +faststart \"{outputPath}\"");

            return outputPath;
        }
        finally
        {
            foreach (var clip in tempClips)
                if (File.Exists(clip)) File.Delete(clip);
        }
    }

    private async Task RunFfmpegAsync(string arguments)
    {
        var ffmpegPath = videoToolResolver.ResolveFfmpegPath();
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = arguments,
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
            throw new InvalidOperationException($"FFmpeg failed (exit {process.ExitCode}): {stderr}");
    }
}
