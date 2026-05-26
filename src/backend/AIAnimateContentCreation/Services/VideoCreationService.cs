using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AIAnimateContentCreation.Services;

public record SceneClipData(
    string SourcePath,
    string AudioPath,
    string SubtitleText,
    string HookText = "",
    string Language = "english",
    bool IsDiagram = false,         // true → skip zoompan, letterbox instead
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

public class VideoCreationService(IConfiguration config)
{
    private static readonly string[] SceneColors =
        ["0x6d28d9", "0xdb2777", "0x0284c7", "0x059669", "0xd97706"];

    private BrandConfig ReadBrandConfig()
    {
        var logoPath = config["Brand:LogoPath"];
        // Resolve relative to content root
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
    /// Creates a brand card image: dark background (1080×1920) with the given logo
    /// scaled large and centered. Replaces any existing file at outputPath.
    /// Falls back to a plain placeholder if FFmpeg fails.
    /// </summary>
    public async Task CreateBrandCardAsync(string outputPath, string logoPath)
    {
        // Rotate through a few dark background colours so repeated videos look varied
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
    /// Resizes and crops any uploaded image in-place to the standard scene size (1080×1920).
    /// Uses scale-to-cover so the frame is always filled with no letterbox bars.
    /// No-ops silently if FFmpeg fails so the original file is preserved.
    /// </summary>
    /// <summary>
    /// Resizes and crops the image to exactly <paramref name="width"/>×<paramref name="height"/>.
    /// Defaults to 1080×1920 (portrait / Reels). Pass 1920×1080 for landscape / YouTube.
    /// </summary>
    /// <param name="contain">
    /// true  → scale-to-fit with dark padding (use for diagrams/infographics — preserves full image).
    /// false → scale-to-fill then crop (use for photos — fills frame edge-to-edge).
    /// </param>
    public async Task FitToSceneAsync(string imagePath, int width = 1080, int height = 1920, bool contain = false)
    {
        var tmp = imagePath + ".fit.png";
        // contain: scale down to fit inside the frame, pad the rest with a dark background
        // cover:   scale up to fill the frame, crop what spills over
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
    {
        await RunFfmpegAsync($"-y -i \"{videoPath}\" -frames:v 1 -q:v 2 \"{thumbPath}\"");
    }

    public async Task CreatePreviewVideoFromImageAsync(string imagePath, string videoPath, string videoMode = "short", int seconds = 4)
    {
        var (width, height) = string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase)
            ? (1920, 1080)
            : (1080, 1920);
        await RunFfmpegAsync(
            $"-y -loop 1 -i \"{imagePath}\" -t {seconds} " +
            $"-vf \"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}\" " +
            $"-c:v libx264 -pix_fmt yuv420p -r 25 -movflags +faststart \"{videoPath}\""
        );
    }

    public async Task NormalizeSceneVideoAsync(string inputVideoPath, string outputVideoPath, string videoMode = "short", int seconds = 8)
    {
        var (width, height) = string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase)
            ? (1920, 1080)
            : (1080, 1920);
        await RunFfmpegAsync(
            $"-y -fflags +genpts -avoid_negative_ts make_zero -ss 0 -i \"{inputVideoPath}\" -t {seconds} " +
            $"-vf \"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}\" " +
            $"-an -c:v libx264 -pix_fmt yuv420p -r 25 -movflags +faststart \"{outputVideoPath}\""
        );
    }

    public async Task<string> CreateSilentAudioAsync(string outputPath, int durationSeconds = 4)
    {
        await RunFfmpegAsync(
            $"-y -f lavfi -i \"anullsrc=r=44100:cl=mono\" -t {durationSeconds} -c:a libmp3lame -q:a 9 \"{outputPath}\""
        );
        return outputPath;
    }

    public async Task<string> CreatePlaceholderImageAsync(string outputPath, int sceneIndex)
    {
        var color = SceneColors[sceneIndex % SceneColors.Length];
        await RunFfmpegAsync(
            $"-y -f lavfi -i \"color=c={color}:s=1080x1920:r=1\" -frames:v 1 \"{outputPath}\""
        );
        return outputPath;
    }

    public async Task<string> CreateAsync(List<SceneClipData> scenes, string outputPath, string videoMode = "short")
    {
        var sessionDir = Path.GetDirectoryName(outputPath)!;
        var tempClips = Enumerable.Range(0, scenes.Count)
            .Select(i => Path.Combine(sessionDir, $"clip_{i}.mkv"))
            .ToList();

        var brand = ReadBrandConfig();

        try
        {
            // Encode all scene clips in parallel (max 2 concurrent — each ffmpeg is already multi-threaded)
            var sem = new SemaphoreSlim(2, 2);
            var clipTasks = scenes.Select((scene, i) => Task.Run(async () =>
            {
                await sem.WaitAsync();
                try
                {
                    var audioDuration = await GetAudioDurationAsync(scene.AudioPath);
                    var fontPath = ResolveFontPath(scene.Language);
                    var clipPath = tempClips[i];

                    var durationArg = audioDuration > 0
                        ? $"-t {audioDuration.ToString("F3", CultureInfo.InvariantCulture)}"
                        : "-shortest";

                    string ffmpegArgs;

                    if (brand.LogoPath != null)
                    {
                        // With logo: use filter_complex to overlay logo on top of the video filter chain
                        var vfBase = BuildVideoFilter(scene, fontPath, audioDuration, i, brand, videoMode);
                        var logoW = brand.LogoWidthPx;
                        var logoAlpha = brand.LogoOpacity.ToString("F2", CultureInfo.InvariantCulture);
                        // [0:v] → base filter chain → [base]; [2:v] logo scaled → [logo]; overlay bottom-right edge above brand bar
                        var filterComplex =
                            $"[0:v]{vfBase}[base];" +
                            $"[2:v]scale={logoW}:-1,format=rgba,colorchannelmixer=aa={logoAlpha}[logo];" +
                            $"[base][logo]overlay=W-w-20:H-h-20[outv]";

                        if (scene.IsVideoSource)
                            ffmpegArgs =
                                $"-y -fflags +genpts -avoid_negative_ts make_zero -stream_loop -1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" -i \"{brand.LogoPath}\" " +
                                $"-filter_complex \"{filterComplex}\" " +
                                $"-map [outv] -map 1:a:0 " +
                                $"-af \"aresample=async=1:first_pts=0\" -c:v libx264 -preset ultrafast -c:a pcm_s16le -muxpreload 0 -muxdelay 0 " +
                                $"-pix_fmt yuv420p {durationArg} \"{clipPath}\"";
                        else
                            ffmpegArgs =
                                $"-y -framerate 25 -loop 1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" -i \"{brand.LogoPath}\" " +
                                $"-filter_complex \"{filterComplex}\" " +
                                $"-map [outv] -map 1:a:0 " +
                                $"-c:v libx264 -preset ultrafast -tune stillimage -c:a pcm_s16le " +
                                $"-pix_fmt yuv420p -r 25 {durationArg} \"{clipPath}\"";
                    }
                    else
                    {
                        // No logo — use simple -vf
                        var vf = BuildVideoFilter(scene, fontPath, audioDuration, i, brand, videoMode);
                        if (scene.IsVideoSource)
                            ffmpegArgs =
                                $"-y -fflags +genpts -avoid_negative_ts make_zero -stream_loop -1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" " +
                                $"-map 0:v:0 -map 1:a:0 " +
                                $"-af \"aresample=async=1:first_pts=0\" -c:v libx264 -preset ultrafast -c:a pcm_s16le -muxpreload 0 -muxdelay 0 " +
                                $"-vf \"{vf}\" -pix_fmt yuv420p {durationArg} \"{clipPath}\"";
                        else
                            ffmpegArgs =
                                $"-y -framerate 25 -loop 1 -i \"{scene.SourcePath}\" -i \"{scene.AudioPath}\" " +
                                $"-map 0:v:0 -map 1:a:0 " +
                                $"-c:v libx264 -preset ultrafast -tune stillimage -c:a pcm_s16le " +
                                $"-vf \"{vf}\" -pix_fmt yuv420p -r 25 {durationArg} \"{clipPath}\"";
                    }

                    await RunFfmpegAsync(ffmpegArgs);
                }
                finally { sem.Release(); }
            }));

            await Task.WhenAll(clipTasks);

            var concatListPath = Path.Combine(sessionDir, "concat.txt");
            var sb = new StringBuilder();
            foreach (var clip in tempClips)
                sb.AppendLine($"file '{clip.Replace("\\", "/")}'");
            await File.WriteAllTextAsync(concatListPath, sb.ToString());

            // Re-encode concat — normalises timestamps so every scene starts exactly on time
            await RunFfmpegAsync(
                $"-y -f concat -safe 0 -i \"{concatListPath}\" " +
                $"-fflags +genpts -vsync cfr -af \"aresample=async=1:first_pts=0\" " +
                $"-c:v libx264 -preset veryfast -c:a aac -b:a 128k -movflags +faststart \"{outputPath}\""
            );

            return outputPath;
        }
        finally
        {
            foreach (var clip in tempClips)
                if (File.Exists(clip)) File.Delete(clip);
        }
    }

    // ── Audio duration ────────────────────────────────────────────────────────

    private async Task<double> GetAudioDurationAsync(string audioPath)
    {
        // 1. Try ffprobe (most accurate)
        var ffprobePath = ResolveFfprobePath();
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
            catch { /* fall through */ }
        }

        // 2. Fallback: read end time of last word from subtitle sidecar (saved by TTS engine).
        //    All TTS engines save timestamps in seconds already — no conversion needed.
        try
        {
            var subsPath = Path.ChangeExtension(audioPath, ".subs.json");
            if (File.Exists(subsPath))
            {
                using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(subsPath));
                var items = doc.RootElement.EnumerateArray().ToArray();
                if (items.Length > 0)
                {
                    var lastEnd = items[^1].GetProperty("e").GetDouble();
                    // Auto-detect ms vs s: if > 1000, it's in milliseconds
                    if (lastEnd > 1000) lastEnd /= 1000.0;
                    return lastEnd + 0.5;  // +500 ms tail for the last word to breathe
                }
            }
        }
        catch { /* fall through */ }

        return 0;
    }

    private string? ResolveFfprobePath()
    {
        try
        {
            var adjacent = Path.Combine(Path.GetDirectoryName(ResolveFfmpegPath())!, "ffprobe.exe");
            if (File.Exists(adjacent)) return adjacent;
        }
        catch { }

        var machinePath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        var userPath    = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        foreach (var dir in (machinePath + ";" + userPath).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffprobe.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var localAppData  = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetDir = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetDir))
        {
            var match = Directory.GetFiles(wingetDir, "ffprobe.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (match != null) return match;
        }

        return null;
    }

    // ── Video filter chain ────────────────────────────────────────────────────

    private static string BuildVideoFilter(SceneClipData scene, string? fontPath, double audioDuration, int sceneIndex = 0, BrandConfig? brand = null, string videoMode = "short")
    {
        var filters = new List<string>();
        var isLongVideo = string.Equals(videoMode, "full_explainer", StringComparison.OrdinalIgnoreCase);
        var canvasWidth = isLongVideo ? 1920 : 1080;
        var canvasHeight = isLongVideo ? 1080 : 1920;
        var subtitleBarHeight = isLongVideo ? 180 : 300;
        var subtitleBarY = canvasHeight - subtitleBarHeight;
        var visibleContentHeight = canvasHeight - subtitleBarHeight;
        var accentY = subtitleBarY - 2;
        var hookBaseY = isLongVideo ? 72 : 110;
        var hookLineGap = isLongVideo ? 58 : 68;
        var hookFontSize = isLongVideo ? 40 : 46;
        var subtitleBaseYTwoLines = isLongVideo ? 920 : 1620;
        var subtitleBaseYSingleLine = isLongVideo ? 965 : 1700;
        var subtitleLineGap = isLongVideo ? 50 : 58;
        var subtitleFontSize = isLongVideo ? 38 : 44;
        string baseFilter;
        var isOutro = Path.GetFileNameWithoutExtension(scene.SourcePath)
            .StartsWith("outro_logo", StringComparison.OrdinalIgnoreCase);
        var preserveFrame = scene.PreserveFrame || scene.IsDiagram;

        // ── Base layer: zoompan for still images, standard scale+pad for video clips ──
        if (isOutro)
        {
            var outroTargetWidth = isLongVideo ? 1320 : 920;
            var outroTargetHeight = isLongVideo ? 760 : 1360;
            baseFilter =
                $"scale={outroTargetWidth}:{outroTargetHeight}:force_original_aspect_ratio=decrease," +
                $"pad={canvasWidth}:{canvasHeight}:(ow-iw)/2:(oh-ih)/2:color=black";
        }
        else if (!scene.IsVideoSource)
        {
            if (scene.IsDiagram)
            {
                // Diagram images are landscape (wide) — letterbox into portrait without any pan/zoom
                // so all content stays visible and nothing shakes.
                baseFilter =
                    $"scale={canvasWidth}:{visibleContentHeight}:force_original_aspect_ratio=decrease," +
                    $"pad={canvasWidth}:{canvasHeight}:(ow-iw)/2:((" + visibleContentHeight + $")-ih)/2:color=black";
            }
            else if (preserveFrame)
            {
                baseFilter =
                    $"split[bg][fg];" +
                    $"[bg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase," +
                    $"crop={canvasWidth}:{canvasHeight},boxblur=18:9[bgv];" +
                    $"[fg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=decrease[fgv];" +
                    $"[bgv][fgv]overlay=(W-w)/2:((" + visibleContentHeight + $")-h)/2";
            }
            else if (isLongVideo)
            {
                // Long explainers still need motion to avoid "audio-only feel".
                // Use a gentle cinematic drift that is slower than Shorts mode.
                var frames = audioDuration > 0 ? Math.Max(75, (int)(audioDuration * 25)) : 300;
                var motionMode = sceneIndex % 3;
                var zp = motionMode switch
                {
                    0 => $"zoompan=z='min(zoom+0.00045,1.06)'" +
                         $":x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)'" +
                         $":d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    1 => $"zoompan=z='1.04'" +
                         $":x='(iw-iw/zoom)*on/{frames}':y='ih/2-(ih/zoom/2)'" +
                         $":d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    _ => $"zoompan=z='1.035'" +
                         $":x='(iw-iw/zoom)*on/{frames}':y='(ih-ih/zoom)*on/{frames}'" +
                         $":d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                };

                baseFilter =
                    $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase," +
                    $"crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2," +
                    zp;
            }
            else
            {
                // Stronger cinematic motion for still images:
                // mix push-in / push-out / horizontal glide / diagonal drift.
                var frames = audioDuration > 0 ? Math.Max(50, (int)(audioDuration * 25)) : 250;
                var motionMode = sceneIndex % 4;
                var zp = motionMode switch
                {
                    // Push in (center)
                    0 => $"zoompan=z='min(zoom+0.0009,1.10)'" +
                         $":x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)'" +
                         $":d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    // Push out (center)
                    1 => $"zoompan=z='max(1.12-on*0.0007,1.02)'" +
                         $":x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)'" +
                         $":d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    // Left-to-right pan
                    2 => $"zoompan=z='1.06'" +
                         $":x='(iw-iw/zoom)*on/{frames}':y='ih/2-(ih/zoom/2)'" +
                         $":d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    // Diagonal drift
                    _ => $"zoompan=z='1.05'" +
                         $":x='(iw-iw/zoom)*on/{frames}':y='(ih-ih/zoom)*on/{frames}'" +
                         $":d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                };

                // Scale image to fill the target canvas before zoompan so there are no black bars
                baseFilter =
                    $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase," +
                    $"crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2," +
                    zp;
            }
        }
        else  // video source
        {
            if (preserveFrame)
            {
                baseFilter =
                    $"split[bg][fg];" +
                    $"[bg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase," +
                    $"crop={canvasWidth}:{canvasHeight},boxblur=18:9[bgv];" +
                    $"[fg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=decrease[fgv];" +
                    $"[bgv][fgv]overlay=(W-w)/2:((" + visibleContentHeight + $")-h)/2";
            }
            else if (isLongVideo)
            {
                // Long mode: keep source quality but add subtle push-in so frames are alive.
                baseFilter =
                    $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase," +
                    $"crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2," +
                    $"scale=iw*1.008:ih*1.008,crop={canvasWidth}:{canvasHeight}";
            }
            else
            {
                baseFilter =
                    $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase," +
                    $"crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2," +
                    // Subtle live-feel for stock/AI videos too (barely perceptible push-in).
                    $"scale=iw*1.015:ih*1.015,crop={canvasWidth}:{canvasHeight}";
            }
        }

        if (fontPath == null || isOutro) return baseFilter;

        var fp = fontPath.Replace("\\", "/").Replace(":", "\\:");

        // ── Dark semi-transparent bar (subtitle zone — no brand colour bleed) ──
        filters.Add(
            $"drawbox=x=0:y={subtitleBarY}:w=iw:h={subtitleBarHeight}:color=black@0.70:t=fill"
        );

        // ── Thin accent line above the bar ──
        var accentHex = brand?.AccentColor ?? "0xfbbf24";
        filters.Add(
            $"drawbox=x=0:y={accentY}:w=iw:h=3:color={accentHex}@0.9:t=fill"
        );

        // ── Channel name — bottom-right corner only, larger font ──
        if (!string.IsNullOrWhiteSpace(brand?.ChannelName) && fontPath != null)
        {
            var channelEscaped = Escape(brand.ChannelName);
            filters.Add(
                $"drawtext=fontfile='{fp}':text='{channelEscaped}':" +
                $"fontcolor={accentHex}:fontsize=32:" +
                $"x=w-text_w-20:y=h-text_h-20:" +
                $"shadowcolor=black@0.8:shadowx=2:shadowy=2"
            );
        }

        // ── Hook overlay: static text at top, scene 1 only ──
        if (!string.IsNullOrWhiteSpace(scene.HookText))
        {
            var hookLines = SplitLines(scene.HookText, maxChars: 24, maxLines: 2);
            for (int i = 0; i < hookLines.Count; i++)
            {
                var escaped = Escape(hookLines[i]);
                var y = hookBaseY + i * hookLineGap;
                filters.Add(
                    $"drawtext=fontfile='{fp}':text='{escaped}':" +
                    $"fontcolor=white:fontsize={hookFontSize}:" +
                    $"x=(w-text_w)/2:y={y}:" +
                    $"box=1:boxcolor=black@0.65:boxborderw=14"
                );
            }
        }

        // ── Timed subtitle chunks ─────────────────────────────────────────────────
        // Always chunk the FULL subtitle text so every word appears on screen.
        // Root-cause of missing subtitles: the old code chunked by exactWords.Count,
        // so words that SAPI skipped (hyphens, punctuation-attached tokens, compound
        // words) were simply never rendered. Now we chunk the full narration text and
        // only use subs.json timings when they cover ≥ 90 % of the words.
        if (!string.IsNullOrWhiteSpace(scene.SubtitleText))
        {
            const int wordsPerChunk = 5;

            var allWords    = scene.SubtitleText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var exactWords  = LoadSubsSidecar(scene.AudioPath);

            // Decide timing strategy:
            //   exact  — subs.json covers ≥ 90 % of words → use per-word timestamps
            //   proportional — subs.json absent or incomplete → divide audio duration evenly
            var useExact = exactWords.Count >= (int)(allWords.Length * 0.9);

            // Best available total duration: ffprobe → subs.json tail → word-rate estimate
            var subsDuration    = exactWords.Count > 0 ? exactWords[^1].End + 0.5 : 0;
            var effectiveDur    = audioDuration > 0 ? audioDuration
                                : subsDuration  > 0 ? subsDuration
                                : allWords.Length * 0.38;
            var exactTimeScale  = (audioDuration > 0 && subsDuration > 0)
                ? audioDuration / subsDuration
                : 1.0;

            var chunks = useExact
                ? Enumerable.Range(0, (int)Math.Ceiling(exactWords.Count / (double)wordsPerChunk))
                    .Select(c => string.Join(" ", exactWords.Skip(c * wordsPerChunk).Take(wordsPerChunk).Select(w => w.Word)))
                    .ToList()
                : Enumerable.Range(0, (int)Math.Ceiling(allWords.Length / (double)wordsPerChunk))
                    .Select(c => string.Join(" ", allWords.Skip(c * wordsPerChunk).Take(wordsPerChunk)))
                    .ToList();
            var totalChunks = chunks.Count;
            var totalChars  = (double)chunks.Sum(ch => ch.Length);
            double elapsed  = 0;

            for (int c = 0; c < totalChunks; c++)
            {
                double start, end;

                if (useExact)
                {
                    // Map chunk index → exact word timings (may be fewer entries than allWords
                    // but we guarded with the 90 % threshold above)
                    var exactChunk = exactWords.Skip(c * wordsPerChunk).Take(wordsPerChunk).ToList();
                    if (exactChunk.Count == 0) break;   // ran out of exact entries — stop here
                    start = exactChunk[0].Start * exactTimeScale;
                    end   = (exactChunk[^1].End + 0.15) * exactTimeScale;
                }
                else
                {
                    // Proportional: distribute each chunk across effectiveDur by character count
                    var proportion = totalChars > 0 ? chunks[c].Length / totalChars : 1.0 / totalChunks;
                    var chunkDur   = Math.Max(0.5, effectiveDur * proportion);
                    start = elapsed;
                    end   = Math.Min(elapsed + chunkDur, effectiveDur);
                    elapsed += chunkDur;
                }

                var lines = SplitLines(chunks[c], maxChars: 42, maxLines: 2);
                var baseY = lines.Count == 2 ? subtitleBaseYTwoLines : subtitleBaseYSingleLine;
                for (int li = 0; li < lines.Count; li++)
                {
                    var escaped = Escape(lines[li]);
                    if (string.IsNullOrWhiteSpace(escaped)) continue;
                    filters.Add(
                        $"drawtext=fontfile='{fp}':text='{escaped}':" +
                        $"fontcolor=white:fontsize={subtitleFontSize}:x=(w-text_w)/2:y={baseY + li * subtitleLineGap}:" +
                        $"box=1:boxcolor=black@0.80:boxborderw=14:" +
                        $"enable='between(t,{start.ToString("F3", CultureInfo.InvariantCulture)},{end.ToString("F3", CultureInfo.InvariantCulture)})'"
                    );
                }
            }
        }

        return $"{baseFilter},{string.Join(",", filters)}";
    }

    // ── Subtitle sidecar loader ───────────────────────────────────────────────

    private record WordTiming(string Word, double Start, double End);

    private static List<WordTiming> LoadSubsSidecar(string audioPath)
    {
        try
        {
            var subsPath = Path.ChangeExtension(audioPath, ".subs.json");
            if (!File.Exists(subsPath)) return [];

            using var doc = JsonDocument.Parse(File.ReadAllText(subsPath));
            var timings = doc.RootElement.EnumerateArray()
                .Select(el => new WordTiming(
                    el.GetProperty("w").GetString() ?? "",
                    el.GetProperty("s").GetDouble(),   // already in seconds (SAPI + EdgeTTS both save seconds)
                    el.GetProperty("e").GetDouble()))  // already in seconds
                .Where(t => !string.IsNullOrWhiteSpace(t.Word) && t.End > t.Start)
                .ToList();

            // Sanity-check: if max end time looks like milliseconds (> 1000 s for a short clip),
            // the sidecar was saved in ms — convert automatically.
            if (timings.Count > 0 && timings.Max(t => t.End) > 1000)
                timings = timings.Select(t => t with { Start = t.Start / 1000.0, End = t.End / 1000.0 }).ToList();

            return timings;
        }
        catch { return []; }
    }

    // ── Text helpers ──────────────────────────────────────────────────────────

    private static List<string> SplitLines(string text, int maxChars, int maxLines)
    {
        var words = text.Split(' ');
        var lines = new List<string>();
        var current = string.Empty;

        foreach (var word in words)
        {
            if (lines.Count == maxLines) break;
            var candidate = string.IsNullOrEmpty(current) ? word : current + " " + word;
            if (candidate.Length > maxChars && !string.IsNullOrEmpty(current))
            {
                lines.Add(current);
                current = word;
            }
            else { current = candidate; }
        }

        if (!string.IsNullOrEmpty(current) && lines.Count < maxLines)
            lines.Add(current);

        return lines;
    }

    private static string Escape(string text)
    {
        // FFmpeg drawtext filter is extremely sensitive to special characters.
        // Order matters: escape backslash first, then everything else.
        return text
            .Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ")  // newlines crash the filter
            .Replace("\\", "\\\\")   // backslash must come first
            .Replace("'",  "\u2019")  // replace apostrophe with typographic quote — avoids breaking FFmpeg's single-quote filter parsing
            .Replace("\"", " ")      // double-quote can break surrounding shell context
            .Replace("=",  " ")      // = breaks key=value filter syntax — very common in news
            .Replace(":",  "\\:")    // colon is drawtext's key separator
            .Replace("[",  "\\[")
            .Replace("]",  "\\]")
            .Replace("%",  "\\%")
            .Replace("{",  " ")
            .Replace("}",  " ");
    }

    // ── Font resolution ───────────────────────────────────────────────────────

    private static string? ResolveFontPath(string language = "english")
    {
        // Nirmala UI supports Telugu, Hindi, Tamil and all Latin scripts
        if (language.ToLowerInvariant() is "telugu" or "mixed-english-telugu" or "hindi" or "tamil")
        {
            var indic = new[]
            {
                @"C:\Windows\Fonts\NirmalaUI.ttf",
                @"C:\Windows\Fonts\Nirmala.ttf",
                @"C:\Windows\Fonts\NirmalaS.ttf",
            };
            var indicFont = indic.FirstOrDefault(File.Exists);
            if (indicFont != null) return indicFont;
        }

        var candidates = new[]
        {
            @"C:\Windows\Fonts\arialbd.ttf",
            @"C:\Windows\Fonts\arial.ttf",
            @"C:\Windows\Fonts\calibrib.ttf",
            @"C:\Windows\Fonts\calibri.ttf",
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    // ── FFmpeg process ────────────────────────────────────────────────────────

    private async Task RunFfmpegAsync(string arguments)
    {
        var ffmpegPath = ResolveFfmpegPath();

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
            throw new InvalidOperationException($"FFmpeg failed (exit {process.ExitCode}): {stderr}");
    }

    private string ResolveFfmpegPath()
    {
        var configPath = config["FFmpeg:Path"];
        if (!string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath))
            return configPath;

        var machinePath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        var userPath    = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        foreach (var dir in (machinePath + ";" + userPath).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var localAppData  = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetPackages))
        {
            var match = Directory.GetFiles(wingetPackages, "ffmpeg.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (match != null) return match;
        }

        throw new InvalidOperationException("FFmpeg not found. Set 'FFmpeg:Path' in appsettings.json.");
    }
}
