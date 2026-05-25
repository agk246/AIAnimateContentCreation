using System.Security.Cryptography;
using System.Text;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Local file-based cache for downloaded images and video clips.
/// Avoids re-downloading the same asset on repeated generations.
/// </summary>
public class AssetCacheService(IWebHostEnvironment env)
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(7);

    private string CacheDir => Path.Combine(env.WebRootPath, "asset-cache");

    public string GetCachePath(string query, string assetType, string extension, int sceneIndex = -1)
    {
        var variant = sceneIndex >= 0 ? $":scene{sceneIndex}" : "";
        var key = $"{assetType}:{query.ToLowerInvariant().Trim()}{variant}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        var dir = Path.Combine(CacheDir, assetType);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{hash}{extension}");
    }

    public bool TryGetCached(string cachePath, out byte[]? bytes)
    {
        bytes = null;
        if (!File.Exists(cachePath)) return false;

        var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath);
        if (age > CacheTtl)
        {
            File.Delete(cachePath);
            return false;
        }

        bytes = File.ReadAllBytes(cachePath);
        return true;
    }

    public async Task SaveAsync(string cachePath, byte[] bytes)
    {
        await File.WriteAllBytesAsync(cachePath, bytes);
    }

    /// <summary>
    /// Returns a permanent path for a company logo PNG keyed by domain.
    /// Logos are stored in the user's local AppData folder so they persist
    /// across app rebuilds, wwwroot cleanups, and redeployments.
    /// Path: %LOCALAPPDATA%\AIAnimateContent\logos\{domain}.png
    /// </summary>
    public string GetLogoCachePath(string domain)
    {
        var safe = string.Concat(domain.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-'));
        var dir  = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AIAnimateContent",
            "logos");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{safe}.png");
    }

    public async Task CopyFromCacheAsync(string cachePath, string outputPath)
    {
        await using var src = File.OpenRead(cachePath);
        await using var dst = File.Create(outputPath);
        await src.CopyToAsync(dst);
    }
}
