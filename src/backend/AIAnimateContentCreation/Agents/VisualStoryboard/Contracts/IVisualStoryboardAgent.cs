namespace AIAnimateContentCreation.Agents.VisualStoryboard.Contracts;

/// <summary>
/// Creates a visual storyboard per scene so the pipeline knows what to show,
/// not only what to narrate.
/// </summary>
public interface IVisualStoryboardAgent
{
    Task<VisualStoryboardResponse> CreateAsync(
        VisualStoryboardRequest request);
}

