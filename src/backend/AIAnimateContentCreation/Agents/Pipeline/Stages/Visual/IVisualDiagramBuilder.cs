using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Visual;

/// <summary>
/// Builds diagram type and diagram payload JSON for visual scenes.
/// </summary>
public interface IVisualDiagramBuilder
{
    string? ResolveDiagramType(string role, TopicCategory category, bool prefersArchitectureDiagram);
    string? BuildDiagramCode(string? diagramType, NarratedScene scene, string topic);
    string BuildOverviewFlowboardDiagramJson(string topic, OverviewDiagramContext overview, string[] keyConcepts);
    bool ShouldUseArchitectureDiagram(PipelineContext ctx, PipelineIntent intent);
}
