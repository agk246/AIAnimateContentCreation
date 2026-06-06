namespace AIAnimateContentCreation.Agents.VisualEntity.Contracts;

/// <summary>
/// Inputs used to infer visible objects for a scene.
/// </summary>
public sealed record VisualEntityRequest(
    string Topic,
    string Narration,
    string VisualIntent,
    string ExistingStockQuery,
    string AiImagePrompt,
    string ResearchContext,
    List<string> ResearchSources);

/// <summary>
/// Output from visual entity extraction.
/// </summary>
public sealed record VisualEntityResult(
    string Concept,
    List<string> VisibleObjects,
    List<string> Companies,
    List<string> Products,
    List<string> Tools,
    List<string> People,
    List<string> Locations);
