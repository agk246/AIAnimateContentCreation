namespace AIAnimateContentCreation.Agents.Video.Contracts;

/// <summary>
/// Multi-query strategy for stock retrieval.
/// </summary>
public sealed record SceneQueryVariants(
    string PrimaryQuery,
    string FallbackQuery,
    string AlternativeQuery);

