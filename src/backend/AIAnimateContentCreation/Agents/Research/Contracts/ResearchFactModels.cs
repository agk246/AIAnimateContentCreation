namespace AIAnimateContentCreation.Agents.Research.Contracts;

/// <summary>
/// Internal normalized fact types used inside the research agent pipeline.
/// </summary>
public enum ResearchSourceType
{
    Definition,
    Fact,
    Statistic,
    News
}

/// <summary>
/// Internal research fact item used to aggregate heterogeneous source outputs.
/// </summary>
public sealed record ResearchFactItem(
    string Label,
    string Text,
    ResearchSourceType Type,
    string Url = "");
