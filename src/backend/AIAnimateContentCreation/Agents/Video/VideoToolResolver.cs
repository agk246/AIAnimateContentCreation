using AIAnimateContentCreation.Agents.Video.Contracts;

namespace AIAnimateContentCreation.Agents.Video;

/// <summary>
/// Default resolver for ffmpeg/ffprobe binaries used by the Video agent.
/// </summary>
public sealed class VideoToolResolver(IConfiguration config) : IVideoToolResolver
{
    /// <inheritdoc />
    public string ResolveFfmpegPath()
    {
        var configPath = config["FFmpeg:Path"];
        if (!string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath))
            return configPath;

        var machinePath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        var userPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        foreach (var dir in (machinePath + ";" + userPath).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetPackages))
        {
            var match = Directory.GetFiles(wingetPackages, "ffmpeg.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (match != null) return match;
        }

        throw new InvalidOperationException("FFmpeg not found. Set 'FFmpeg:Path' in appsettings.json.");
    }

    /// <inheritdoc />
    public string? ResolveFfprobePath()
    {
        try
        {
            var adjacent = Path.Combine(Path.GetDirectoryName(ResolveFfmpegPath())!, "ffprobe.exe");
            if (File.Exists(adjacent)) return adjacent;
        }
        catch
        {
            // fall through to PATH and package lookup
        }

        var machinePath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        var userPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        foreach (var dir in (machinePath + ";" + userPath).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "ffprobe.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetDir = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetDir))
        {
            var match = Directory.GetFiles(wingetDir, "ffprobe.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (match != null) return match;
        }

        return null;
    }
}
