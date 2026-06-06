using System.Globalization;
using System.Text.Json;
using AIAnimateContentCreation.Agents.Video.Contracts;
using AIAnimateContentCreation.Services;

namespace AIAnimateContentCreation.Agents.Video;

/// <summary>
/// Default builder for scene-level FFmpeg video filters.
/// </summary>
public sealed class VideoFilterBuilder : IVideoFilterBuilder
{
    private record WordTiming(string Word, double Start, double End);

    /// <inheritdoc />
    public string? ResolveFontPath(string language = "english")
    {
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

    /// <inheritdoc />
    public string BuildVideoFilter(SceneClipData scene, string? fontPath, double audioDuration, int sceneIndex = 0, BrandConfig? brand = null, string videoMode = "short")
    {
        var filters = new List<string>();
        var normalizedMode = VideoFormatProfile.Normalize(videoMode);
        var isLongVideo = normalizedMode == VideoFormatProfile.Long16x9;
        var (canvasWidth, canvasHeight) = VideoFormatProfile.GetCanvas(normalizedMode);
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
        var isOutro = Path.GetFileNameWithoutExtension(scene.SourcePath).StartsWith("outro_logo", StringComparison.OrdinalIgnoreCase);
        var preserveFrame = scene.PreserveFrame || scene.IsDiagram;

        if (isOutro)
        {
            var outroTargetWidth = isLongVideo ? 1320 : 920;
            var outroTargetHeight = isLongVideo ? 760 : 1360;
            baseFilter = $"scale={outroTargetWidth}:{outroTargetHeight}:force_original_aspect_ratio=decrease,pad={canvasWidth}:{canvasHeight}:(ow-iw)/2:(oh-ih)/2:color=black";
        }
        else if (!scene.IsVideoSource)
        {
            if (scene.IsDiagram)
            {
                baseFilter = $"scale={canvasWidth}:{visibleContentHeight}:force_original_aspect_ratio=decrease,pad={canvasWidth}:{canvasHeight}:(ow-iw)/2:(({visibleContentHeight})-ih)/2:color=black";
            }
            else if (preserveFrame)
            {
                baseFilter = $"split[bg][fg];[bg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase,crop={canvasWidth}:{canvasHeight},boxblur=18:9[bgv];[fg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=decrease[fgv];[bgv][fgv]overlay=(W-w)/2:(({visibleContentHeight})-h)/2";
            }
            else if (isLongVideo)
            {
                var frames = audioDuration > 0 ? Math.Max(75, (int)(audioDuration * 25)) : 300;
                var motionMode = sceneIndex % 3;
                var zp = motionMode switch
                {
                    0 => $"zoompan=z='min(zoom+0.00045,1.06)':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    1 => $"zoompan=z='1.04':x='(iw-iw/zoom)*on/{frames}':y='ih/2-(ih/zoom/2)':d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    _ => $"zoompan=z='1.035':x='(iw-iw/zoom)*on/{frames}':y='(ih-ih/zoom)*on/{frames}':d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                };
                baseFilter = $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase,crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2,{zp}";
            }
            else
            {
                var frames = audioDuration > 0 ? Math.Max(50, (int)(audioDuration * 25)) : 250;
                var motionMode = sceneIndex % 4;
                var zp = motionMode switch
                {
                    0 => $"zoompan=z='min(zoom+0.0009,1.10)':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    1 => $"zoompan=z='max(1.12-on*0.0007,1.02)':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    2 => $"zoompan=z='1.06':x='(iw-iw/zoom)*on/{frames}':y='ih/2-(ih/zoom/2)':d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                    _ => $"zoompan=z='1.05':x='(iw-iw/zoom)*on/{frames}':y='(ih-ih/zoom)*on/{frames}':d={frames}:fps=25:s={canvasWidth}x{canvasHeight}",
                };
                baseFilter = $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase,crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2,{zp}";
            }
        }
        else
        {
            if (preserveFrame)
            {
                baseFilter = $"split[bg][fg];[bg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase,crop={canvasWidth}:{canvasHeight},boxblur=18:9[bgv];[fg]scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=decrease[fgv];[bgv][fgv]overlay=(W-w)/2:(({visibleContentHeight})-h)/2";
            }
            else if (isLongVideo)
            {
                baseFilter = $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase,crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2,scale=iw*1.008:ih*1.008,crop={canvasWidth}:{canvasHeight}";
            }
            else
            {
                baseFilter = $"scale={canvasWidth}:{canvasHeight}:force_original_aspect_ratio=increase,crop={canvasWidth}:{canvasHeight}:(iw-{canvasWidth})/2:(ih-{canvasHeight})/2,scale=iw*1.015:ih*1.015,crop={canvasWidth}:{canvasHeight}";
            }
        }

        if (fontPath == null || isOutro) return baseFilter;

        var fp = fontPath.Replace("\\", "/").Replace(":", "\\:");
        filters.Add($"drawbox=x=0:y={subtitleBarY}:w=iw:h={subtitleBarHeight}:color=black@0.70:t=fill");
        var accentHex = brand?.AccentColor ?? "0xfbbf24";
        filters.Add($"drawbox=x=0:y={accentY}:w=iw:h=3:color={accentHex}@0.9:t=fill");

        if (!string.IsNullOrWhiteSpace(brand?.ChannelName))
        {
            var channelEscaped = Escape(brand.ChannelName);
            filters.Add($"drawtext=fontfile='{fp}':text='{channelEscaped}':fontcolor={accentHex}:fontsize=32:x=w-text_w-20:y=h-text_h-20:shadowcolor=black@0.8:shadowx=2:shadowy=2");
        }

        if (!string.IsNullOrWhiteSpace(scene.HookText))
        {
            var hookLines = SplitLines(scene.HookText, maxChars: 24, maxLines: 2);
            for (int i = 0; i < hookLines.Count; i++)
            {
                var escaped = Escape(hookLines[i]);
                var y = hookBaseY + i * hookLineGap;
                filters.Add($"drawtext=fontfile='{fp}':text='{escaped}':fontcolor=white:fontsize={hookFontSize}:x=(w-text_w)/2:y={y}:box=1:boxcolor=black@0.65:boxborderw=14");
            }
        }

        if (!string.IsNullOrWhiteSpace(scene.SubtitleText))
        {
            const int wordsPerChunk = 5;
            var allWords = scene.SubtitleText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var exactWords = LoadSubsSidecar(scene.AudioPath);
            var useExact = exactWords.Count >= (int)(allWords.Length * 0.9);
            var subsDuration = exactWords.Count > 0 ? exactWords[^1].End + 0.5 : 0;
            var effectiveDur = audioDuration > 0 ? audioDuration : subsDuration > 0 ? subsDuration : allWords.Length * 0.38;
            var exactTimeScale = (audioDuration > 0 && subsDuration > 0) ? audioDuration / subsDuration : 1.0;

            var chunks = useExact
                ? Enumerable.Range(0, (int)Math.Ceiling(exactWords.Count / (double)wordsPerChunk)).Select(c => string.Join(" ", exactWords.Skip(c * wordsPerChunk).Take(wordsPerChunk).Select(w => w.Word))).ToList()
                : Enumerable.Range(0, (int)Math.Ceiling(allWords.Length / (double)wordsPerChunk)).Select(c => string.Join(" ", allWords.Skip(c * wordsPerChunk).Take(wordsPerChunk))).ToList();
            var totalChunks = chunks.Count;
            var totalChars = (double)chunks.Sum(ch => ch.Length);
            double elapsed = 0;

            for (int c = 0; c < totalChunks; c++)
            {
                double start, end;
                if (useExact)
                {
                    var exactChunk = exactWords.Skip(c * wordsPerChunk).Take(wordsPerChunk).ToList();
                    if (exactChunk.Count == 0) break;
                    start = exactChunk[0].Start * exactTimeScale;
                    end = (exactChunk[^1].End + 0.15) * exactTimeScale;
                }
                else
                {
                    var proportion = totalChars > 0 ? chunks[c].Length / totalChars : 1.0 / totalChunks;
                    var chunkDur = Math.Max(0.5, effectiveDur * proportion);
                    start = elapsed;
                    end = Math.Min(elapsed + chunkDur, effectiveDur);
                    elapsed += chunkDur;
                }

                var lines = SplitLines(chunks[c], maxChars: 42, maxLines: 2);
                var baseY = lines.Count == 2 ? subtitleBaseYTwoLines : subtitleBaseYSingleLine;
                for (int li = 0; li < lines.Count; li++)
                {
                    var escaped = Escape(lines[li]);
                    if (string.IsNullOrWhiteSpace(escaped)) continue;
                    filters.Add($"drawtext=fontfile='{fp}':text='{escaped}':fontcolor=white:fontsize={subtitleFontSize}:x=(w-text_w)/2:y={baseY + li * subtitleLineGap}:box=1:boxcolor=black@0.80:boxborderw=14:enable='between(t,{start.ToString("F3", CultureInfo.InvariantCulture)},{end.ToString("F3", CultureInfo.InvariantCulture)})'");
                }
            }
        }

        return $"{baseFilter},{string.Join(",", filters)}";
    }

    private static List<WordTiming> LoadSubsSidecar(string audioPath)
    {
        try
        {
            var subsPath = Path.ChangeExtension(audioPath, ".subs.json");
            if (!File.Exists(subsPath)) return [];

            using var doc = JsonDocument.Parse(File.ReadAllText(subsPath));
            var timings = doc.RootElement.EnumerateArray()
                .Select(el => new WordTiming(el.GetProperty("w").GetString() ?? "", el.GetProperty("s").GetDouble(), el.GetProperty("e").GetDouble()))
                .Where(t => !string.IsNullOrWhiteSpace(t.Word) && t.End > t.Start)
                .ToList();
            if (timings.Count > 0 && timings.Max(t => t.End) > 1000)
                timings = timings.Select(t => t with { Start = t.Start / 1000.0, End = t.End / 1000.0 }).ToList();
            return timings;
        }
        catch { return []; }
    }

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
            else current = candidate;
        }
        if (!string.IsNullOrEmpty(current) && lines.Count < maxLines) lines.Add(current);
        return lines;
    }

    private static string Escape(string text)
        => text.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ")
            .Replace("\\", "\\\\").Replace("'", "\u2019").Replace("\"", " ").Replace("=", " ")
            .Replace(":", "\\:").Replace("[", "\\[").Replace("]", "\\]").Replace("%", "\\%")
            .Replace("{", " ").Replace("}", " ");
}
