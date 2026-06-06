namespace AIAnimateContentCreation.Agents.Video.Contracts;

/// <summary>
/// Quality score for stock search query validation.
/// </summary>
public sealed class QueryQualityScore
{
    public int VisibleObjectCount { get; init; }
    public int AbstractWordCount { get; init; }
    public bool IsSearchable { get; init; }
}

