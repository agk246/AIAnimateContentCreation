using System.Text.Json;
using AIAnimateContentCreation.Agents.Publishing.Contracts;

namespace AIAnimateContentCreation.Agents.Publishing;

/// <summary>
/// Default JSON file token store for social publishing integrations.
/// </summary>
public sealed class SocialTokenStore(IWebHostEnvironment env) : ISocialTokenStore
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true
    };

    /// <inheritdoc />
    public T? Load<T>(string fileName) where T : class
    {
        var path = ResolvePath(fileName);
        if (!File.Exists(path)) return null;

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), ReadOptions);
        }
        catch
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Save<T>(string fileName, T payload) where T : class
    {
        var path = ResolvePath(fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(payload, WriteOptions));
    }

    /// <inheritdoc />
    public void Disconnect(string fileName)
    {
        var path = ResolvePath(fileName);
        if (File.Exists(path))
            File.Delete(path);
    }

    private string ResolvePath(string fileName) => Path.Combine(env.ContentRootPath, fileName);
}
