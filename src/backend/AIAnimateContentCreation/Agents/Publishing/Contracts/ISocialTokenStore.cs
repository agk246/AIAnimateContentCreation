namespace AIAnimateContentCreation.Agents.Publishing.Contracts;

/// <summary>
/// Shared persistence contract for social platform token files.
/// </summary>
public interface ISocialTokenStore
{
    /// <summary>
    /// Loads token payload from a JSON file under the backend content root.
    /// Returns null when file does not exist or cannot be parsed.
    /// </summary>
    T? Load<T>(string fileName) where T : class;

    /// <summary>
    /// Saves token payload to a JSON file under the backend content root.
    /// </summary>
    void Save<T>(string fileName, T payload) where T : class;

    /// <summary>
    /// Removes the token file if it exists.
    /// </summary>
    void Disconnect(string fileName);
}
