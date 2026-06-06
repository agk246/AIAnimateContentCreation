namespace AIAnimateContentCreation.Agents.VisualEntity.Contracts;

/// <summary>
/// Extracts camera-visible entities from text context so stock queries
/// are grounded in concrete objects instead of abstract concepts.
/// </summary>
public interface IVisualEntityAgent
{
    VisualEntityResult Extract(VisualEntityRequest request);
}

