using AIAnimateContentCreation.Models;
using Microsoft.Extensions.Caching.Memory;

namespace AIAnimateContentCreation.Services;

/// <summary>
/// Stores the result of an image analysis so the user can adjust
/// tone/language/length options before generating the video.
/// Entries expire after 2 hours of inactivity.
/// </summary>
public class ImageSessionStore(IMemoryCache cache)
{
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(2);
    private const string Prefix = "img_session:";

    public string Save(ImageSessionEntry entry)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        entry.ImageSessionId = id;
        cache.Set(Prefix + id, entry, Ttl);
        return id;
    }

    public ImageSessionEntry? Get(string imageSessionId) =>
        cache.TryGetValue(Prefix + imageSessionId, out ImageSessionEntry? entry) ? entry : null;
}
