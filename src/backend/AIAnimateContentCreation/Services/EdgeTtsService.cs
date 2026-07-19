using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Free Microsoft Edge neural TTS.
/// Primary: Python edge-tts CLI (pip install edge-tts) — reliable, handles auth automatically.
/// Fallback: WebSocket implementation.
/// </summary>
public class EdgeTtsService(IConfiguration config)
{
    private string Token => config["EdgeTts:TrustedClientToken"]
        ?? throw new InvalidOperationException("EdgeTts:TrustedClientToken is not configured.");
    private const string ChromiumVersion = "130.0.2849.68";
    private string WssBase =>
        "wss://speech.platform.bing.com/consumer/speech/synthesize/" +
        "realtimesynthesis/edge/v1/?TrustedClientToken=" + Token;

    private static readonly Dictionary<string, (string Male, string Female, string Lang)> LanguageVoices =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["english"]              = ("en-US-GuyNeural",      "en-US-JennyNeural",   "en-US"),
            ["english-indian"]       = ("en-IN-PrabhatNeural",  "en-IN-NeerjaNeural",  "en-IN"),
            ["telugu"]               = ("te-IN-MohanNeural",    "te-IN-ShrutiNeural",  "te-IN"),
            ["mixed-english-telugu"] = ("te-IN-MohanNeural",    "te-IN-ShrutiNeural",  "te-IN"),
            ["hindi"]                = ("hi-IN-MadhurNeural",   "hi-IN-SwaraNeural",   "hi-IN"),
            ["tamil"]                = ("ta-IN-ValluvarNeural", "ta-IN-PallaviNeural", "ta-IN"),
        };

    private static readonly HashSet<string> MaleVoiceIds =
        new(StringComparer.OrdinalIgnoreCase) { "echo", "onyx" };

    private static readonly SemaphoreSlim CliSemaphore = new(5, 5);

    public async Task<string> GenerateAndSaveAsync(string text, string outputPath, string voice, string language = "english")
    {
        var voices = LanguageVoices.GetValueOrDefault(language, LanguageVoices["english"]);
        var edgeVoice = MaleVoiceIds.Contains(voice) ? voices.Male : voices.Female;
        var ssmlLang = voices.Lang;

        // Try Python edge-tts CLI first — most reliable, maintained
        var pythonExe = FindPythonExecutable();
        if (pythonExe != null)
        {
            try
            {
                await GenerateViaCliAsync(text, outputPath, edgeVoice, pythonExe);
                return outputPath;
            }
            catch (Exception ex) when (!ex.Message.Contains("No module named"))
            {
                // CLI found but failed for another reason — try WebSocket
            }
            catch
            {
                throw new InvalidOperationException(
                    "edge-tts Python package not installed. Run: pip install edge-tts");
            }
        }

        // WebSocket fallback
        await GenerateViaWebSocketAsync(text, outputPath, edgeVoice, ssmlLang);
        return outputPath;
    }

    // ── Python CLI ───────────────────────────────────────────────────────────

    private static async Task GenerateViaCliAsync(string text, string outputPath, string edgeVoice, string pythonExe)
    {
        var tempTextPath = Path.Combine(Path.GetTempPath(), $"tts_{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(tempTextPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            // edge_tts module: python -m edge_tts --voice X --file input.txt --write-media out.mp3 --write-subtitles out.vtt
            var vttPath = Path.ChangeExtension(outputPath, ".vtt");
            var args = $"-m edge_tts --voice \"{edgeVoice}\" --rate \"+10%\" --file \"{tempTextPath}\" --write-media \"{outputPath}\" --write-subtitles \"{vttPath}\"";
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                Arguments = args,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            await CliSemaphore.WaitAsync();
            try
            {
                using var process = Process.Start(psi)
                    ?? throw new InvalidOperationException("Failed to start Python.");

                var stderrTask = process.StandardError.ReadToEndAsync();
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();
                var stderr = await stderrTask;
                await stdoutTask;

                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"edge-tts CLI (exit {process.ExitCode}): {stderr}");

                if (!File.Exists(outputPath) || new FileInfo(outputPath).Length < 100)
                    throw new InvalidOperationException("edge-tts CLI produced no audio output.");

                // Parse VTT word timestamps → .subs.json sidecar
                if (File.Exists(vttPath))
                {
                    var subs = ParseVttToSubs(vttPath);
                    if (subs.Count > 0)
                    {
                        var subsPath = Path.ChangeExtension(outputPath, ".subs.json");
                        await File.WriteAllTextAsync(subsPath, JsonSerializer.Serialize(subs));
                    }
                    File.Delete(vttPath);
                }
            }
            finally { CliSemaphore.Release(); }
        }
        finally
        {
            if (File.Exists(tempTextPath)) File.Delete(tempTextPath);
        }
    }

    private static List<object> ParseVttToSubs(string vttPath)
    {
        var result = new List<object>();
        try
        {
            var lines = File.ReadAllLines(vttPath);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (!line.Contains("-->")) continue;
                var parts = line.Split("-->", StringSplitOptions.TrimEntries);
                if (parts.Length != 2) continue;
                if (!TryParseVttTime(parts[0], out var start) || !TryParseVttTime(parts[1], out var end)) continue;
                var word = i + 1 < lines.Length ? lines[i + 1].Trim() : "";
                if (!string.IsNullOrWhiteSpace(word))
                    result.Add(new { w = word, s = start, e = end });
            }
        }
        catch { /* non-fatal */ }
        return result;
    }

    private static bool TryParseVttTime(string s, out double seconds)
    {
        seconds = 0;
        var parts = s.Split(':');
        try
        {
            if (parts.Length == 3)
            {
                seconds = int.Parse(parts[0]) * 3600
                        + int.Parse(parts[1]) * 60
                        + double.Parse(parts[2], CultureInfo.InvariantCulture);
                return true;
            }
            if (parts.Length == 2)
            {
                seconds = int.Parse(parts[0]) * 60
                        + double.Parse(parts[1], CultureInfo.InvariantCulture);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static string? FindPythonExecutable()
    {
        // Check well-known absolute paths first (bypasses PATH lookup issues in hosted .NET processes)
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var knownPaths = new[]
        {
            Path.Combine(localAppData, "Programs", "Python", "Launcher", "py.exe"),
            Path.Combine(localAppData, "Programs", "Python", "Python312", "python.exe"),
            Path.Combine(localAppData, "Programs", "Python", "Python311", "python.exe"),
            Path.Combine(localAppData, "Programs", "Python", "Python310", "python.exe"),
            Path.Combine(localAppData, "Programs", "Python", "Python313", "python.exe"),
            @"C:\Python312\python.exe",
            @"C:\Python311\python.exe",
            @"C:\Python310\python.exe",
        };
        foreach (var path in knownPaths)
            if (File.Exists(path)) return path;

        // Fall back to PATH search
        foreach (var exe in new[] { "py", "python", "python3" })
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe, Arguments = "--version",
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    UseShellExecute = false, CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p == null) continue;
                p.WaitForExit(3000);
                if (p.ExitCode == 0) return exe;
            }
            catch { }
        }
        return null;
    }

    // ── WebSocket fallback ───────────────────────────────────────────────────

    private string GetSecMsGec()
    {
        var windowsEpoch = new DateTimeOffset(1601, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var ticks = (DateTimeOffset.UtcNow - windowsEpoch).Ticks;
        var rounded = ticks - (ticks % 3_000_000_000L);
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(rounded.ToString() + Token));
        return Convert.ToHexString(hash);
    }

    private async Task GenerateViaWebSocketAsync(string text, string outputPath, string edgeVoice, string ssmlLang)
    {
        // Word boundary metadata: offset (100-ns ticks) + word text from JSON messages
        var wordMeta = new List<(string Word, long OffsetTicks, long DurationTicks)>();
        var connectionId = Guid.NewGuid().ToString("N").ToUpper();
        var requestId = Guid.NewGuid().ToString("N").ToUpper();
        var timestamp = DateTime.UtcNow.ToString("ddd MMM dd yyyy HH:mm:ss 'GMT+0000 (Coordinated Universal Time)'");
        var secGec = GetSecMsGec();

        var uri = new Uri(
            $"{WssBase}&Sec-MS-GEC={secGec}&Sec-MS-GEC-Version=1-{ChromiumVersion}&ConnectionId={connectionId}");

        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Accept-Encoding", "gzip, deflate, br");
        ws.Options.SetRequestHeader("Accept-Language", "en-US,en;q=0.9");
        ws.Options.SetRequestHeader("Cache-Control", "no-cache");
        ws.Options.SetRequestHeader("Pragma", "no-cache");
        ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        ws.Options.SetRequestHeader("User-Agent",
            $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            $"(KHTML, like Gecko) Chrome/{ChromiumVersion} Safari/537.36 Edg/{ChromiumVersion}");

        await ws.ConnectAsync(uri, CancellationToken.None);

        var configMsg =
            $"X-Timestamp:{timestamp}\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n" +
            "{\"context\":{\"synthesis\":{\"audio\":{" +
            "\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"true\"}," +
            "\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}";

        await SendTextAsync(ws, configMsg);

        var escapedText = SecurityElement.Escape(text) ?? text;
        var ssml =
            $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='{ssmlLang}'>" +
            $"<voice name='{edgeVoice}'><prosody rate='+10%' pitch='0Hz'>{escapedText}</prosody></voice></speak>";

        await SendTextAsync(ws,
            $"X-RequestId:{requestId}\r\nContent-Type:application/ssml+xml\r\nX-Timestamp:{timestamp}\r\nPath:ssml\r\n\r\n{ssml}");

        var audioChunks = new List<byte[]>();
        var receiveBuffer = new byte[32768];

        while (ws.State == WebSocketState.Open)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(receiveBuffer), CancellationToken.None);
                ms.Write(receiveBuffer, 0, result.Count);
            } while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close) break;

            var msg = ms.ToArray();
            if (result.MessageType == WebSocketMessageType.Text)
            {
                var txt = Encoding.UTF8.GetString(msg);
                if (txt.Contains("Path:turn.end")) break;

                // Word boundary event: Path:audio.metadata JSON with WordBoundary type
                if (txt.Contains("WordBoundary") && txt.Contains("Path:audio.metadata"))
                {
                    try
                    {
                        var jsonStart = txt.IndexOf('{');
                        if (jsonStart >= 0)
                        {
                            var root = JsonDocument.Parse(txt[jsonStart..]).RootElement;
                            foreach (var ev in root.GetProperty("Metadata").EnumerateArray())
                            {
                                if (ev.GetProperty("Type").GetString() != "WordBoundary") continue;
                                var data = ev.GetProperty("Data");
                                var word = data.GetProperty("text").GetProperty("Text").GetString() ?? "";
                                var offset = data.GetProperty("Offset").GetInt64();
                                var duration = data.GetProperty("Duration").GetInt64();
                                if (!string.IsNullOrWhiteSpace(word))
                                    wordMeta.Add((word, offset, duration));
                            }
                        }
                    }
                    catch { /* malformed metadata — skip */ }
                }
            }
            else if (result.MessageType == WebSocketMessageType.Binary && msg.Length > 2)
            {
                var headerLen = (msg[0] << 8) | msg[1];
                if (2 + headerLen < msg.Length)
                {
                    var header = Encoding.UTF8.GetString(msg, 2, headerLen);
                    if (header.Contains("Path:audio"))
                    {
                        var audio = msg.Skip(2 + headerLen).ToArray();
                        if (audio.Length > 0) audioChunks.Add(audio);
                    }
                }
            }
        }

        if (audioChunks.Count == 0)
            throw new InvalidOperationException("Edge TTS WebSocket returned no audio data.");

        await File.WriteAllBytesAsync(outputPath, audioChunks.SelectMany(c => c).ToArray());

        // Convert 100-ns ticks → seconds and save sidecar
        if (wordMeta.Count > 0)
        {
            var subs = wordMeta.Select(m => new
            {
                w = m.Word,
                s = m.OffsetTicks / 10_000_000.0,
                e = (m.OffsetTicks + m.DurationTicks) / 10_000_000.0
            });
            var subsPath = Path.ChangeExtension(outputPath, ".subs.json");
            await File.WriteAllTextAsync(subsPath, JsonSerializer.Serialize(subs));
        }
    }

    private static async Task SendTextAsync(ClientWebSocket ws, string message)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
    }
}
