namespace AIAnimateContentCreation.Models.Pipeline;

/// <summary>
/// Carries architecture-detection metadata from image analysis through the pipeline.
/// Populated by PrepareFromImageSession and consumed by Stage4b (overview scene injection).
/// </summary>
public class OverviewDiagramContext
{
    /// <summary>
    /// True when the uploaded image is itself an architecture/flow/system diagram (boxes, arrows, swimlanes).
    /// False for photos, slides, screenshots, or non-diagram images.
    /// </summary>
    public bool IsArchitectureDiagram { get; set; }

    /// <summary>
    /// GPT Vision extracted component and edge description.
    /// - If IsArchitectureDiagram=true: "COMPONENTS: [A,B,C]. EDGES: [A→B:label...]"
    /// - If false: concept described as architecture (5-7 components + connections).
    ///</summary>
    public string DiagramDescription { get; set; } = string.Empty;

    /// <summary>Topic title used as the diagram heading.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Whether to insert an overview scene. True when DiagramDescription is non-empty.</summary>
    public bool ShouldInsertOverviewScene => !string.IsNullOrWhiteSpace(DiagramDescription);

    public static OverviewDiagramContext Empty => new();
}
