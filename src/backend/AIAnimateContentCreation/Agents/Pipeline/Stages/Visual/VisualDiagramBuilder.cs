using System.Text.Json;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Visual;

/// <summary>
/// Default diagram builder for visual direction stage.
/// </summary>
public sealed class VisualDiagramBuilder : IVisualDiagramBuilder
{
    private static readonly string[] ArchitectureTopicKeywords =
    [
        "architecture", "pipeline", "workflow", "system", "data flow", "flow", "lifecycle",
        "process", "microservice", "microservices", "rag", "retrieval", "vector database",
        "vector db", "etl", "ingestion", "serving", "training", "inference", "api",
        "queue", "orchestration", "stream", "batch", "database", "auth", "authentication"
    ];

    private static readonly Dictionary<string, string> RoleToDiagramType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Concept"] = "architecture-flowboard",
        ["Deep Dive"] = "architecture-flowboard",
        ["Mechanics"] = "architecture-flowboard",
        ["Impact"] = "chart-bar",
    };

    public string? ResolveDiagramType(string role, TopicCategory category, bool prefersArchitectureDiagram)
    {
        if (!RoleToDiagramType.TryGetValue(role, out var t)) return null;
        if (t.StartsWith("architecture", StringComparison.OrdinalIgnoreCase) && !prefersArchitectureDiagram)
            return null;
        return t;
    }

    public string? BuildDiagramCode(string? diagramType, NarratedScene scene, string topic) =>
        diagramType switch
        {
            "architecture-flowboard" => BuildFlowboardDiagramJson(topic, scene),
            "infographic-steps" => BuildStepsDiagramJson(topic, scene),
            "infographic-vs" => BuildVsDiagramJson(topic, scene),
            "chart-bar" => BuildChartDiagramJson(topic, scene),
            "architecture" => BuildArchitectureDiagramJson(topic, scene),
            _ => null,
        };

    public string BuildOverviewFlowboardDiagramJson(string topic, OverviewDiagramContext overview, string[] keyConcepts)
    {
        var combined = $"{overview.DiagramDescription} {string.Join(' ', keyConcepts)}";
        var leftRailItems = DetectFlowSourceItems(combined);

        var mainStages = keyConcepts
            .Select(CleanCoreIdea)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();

        if (mainStages.Length == 0)
            mainStages = ["Data Ingestion", "Processing", "Feature Layer", "Serving"];

        var topLaneItems = DetectTopLaneItems(combined);
        var bottomLaneItems = DetectBottomLaneItems(combined);

        var payload = new
        {
            type = "flowboard",
            title = BuildArchitectureTitle(topic),
            subtitle = "Big-picture system flow",
            leftRailTitle = "Inputs",
            leftRailItems,
            mainStages,
            topLaneTitle = topLaneItems.Length > 0 ? "Processing Layer" : "",
            topLaneItems,
            bottomLaneTitle = bottomLaneItems.Length > 0 ? "Serving Layer" : "",
            bottomLaneItems,
            footer = string.IsNullOrWhiteSpace(overview.Title) ? topic : overview.Title
        };

        return JsonSerializer.Serialize(payload);
    }

    public bool ShouldUseArchitectureDiagram(PipelineContext ctx, PipelineIntent intent)
    {
        if (ctx.OverviewDiagram.IsArchitectureDiagram)
            return true;

        var combined = string.Join(' ', new[]
        {
            intent.Topic,
            intent.NarrativeTheme,
            string.Join(' ', intent.CoreConcepts),
            string.Join(' ', intent.KeyEntities)
        });

        return ArchitectureTopicKeywords.Any(keyword =>
            combined.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildFlowboardDiagramJson(string topic, NarratedScene scene)
    {
        var sourceItems = DetectFlowSourceItems($"{topic} {scene.Narration}");
        var mainStages = ExtractSteps(scene.Narration, scene.CoreIdea)
            .Select((text, index) => BuildStepHeading(text, index + 1))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();

        if (mainStages.Length == 0)
            mainStages = [CleanCoreIdea(scene.CoreIdea)];

        var topLaneItems = DetectTopLaneItems(scene.Narration);
        var bottomLaneItems = DetectBottomLaneItems(scene.Narration);

        var payload = new
        {
            type = "flowboard",
            title = BuildArchitectureTitle(topic),
            subtitle = "Big-picture system explanation",
            leftRailTitle = "Data Sources",
            leftRailItems = sourceItems,
            mainStages,
            topLaneTitle = topLaneItems.Length > 0 ? "Processing" : "",
            topLaneItems,
            bottomLaneTitle = bottomLaneItems.Length > 0 ? "Serving" : "",
            bottomLaneItems,
            footer = CleanCoreIdea(scene.CoreIdea)
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildStepsDiagramJson(string topic, NarratedScene scene)
    {
        var steps = ExtractSteps(scene.Narration, scene.CoreIdea)
            .Select((text, index) => new { heading = BuildStepHeading(text, index + 1), detail = text })
            .ToArray();

        return JsonSerializer.Serialize(new { type = "steps", title = $"{topic} Mechanics", footer = CleanCoreIdea(scene.CoreIdea), steps });
    }

    private static string BuildVsDiagramJson(string topic, NarratedScene scene)
    {
        var (leftItems, rightItems) = ExtractVsColumns(scene.Narration, scene.CoreIdea);
        return JsonSerializer.Serialize(new { type = "vs", title = $"{topic} {scene.Role}", leftLabel = "Common Mistake", rightLabel = "Better Approach", left = leftItems, right = rightItems, footer = CleanCoreIdea(scene.CoreIdea) });
    }

    private static string BuildChartDiagramJson(string topic, NarratedScene scene)
    {
        var bars = ExtractChartBars(scene.Narration, scene.CoreIdea)
            .Select((label, index) => new { label, value = Math.Max(40, 90 - (index * 15)) })
            .ToArray();

        return JsonSerializer.Serialize(new
        {
            type = "bar",
            title = $"{topic} Impact",
            xLabel = "Outcomes",
            yLabel = "Relative Effect",
            series = new[] { new { name = "Impact", data = bars } },
            footer = CleanCoreIdea(scene.CoreIdea)
        });
    }

    private static string BuildArchitectureDiagramJson(string topic, NarratedScene scene)
    {
        var nodeLabels = ExtractArchitectureNodes(scene.Narration, scene.CoreIdea);
        var nodes = nodeLabels.Select((label, index) => new { id = $"N{index + 1}", label, icon = "?", color = "#6366f1" }).ToArray();
        var edges = nodes.Skip(1).Select((node, index) => new { from = nodes[index].id, to = node.id, label = index == 0 ? "starts" : "connects" }).ToArray();

        return JsonSerializer.Serialize(new { title = $"{topic} Deep Dive", footer = CleanCoreIdea(scene.CoreIdea), nodes, edges, lanes = Array.Empty<object>(), globals = nodeLabels.Take(3).ToArray() });
    }

    private static string BuildArchitectureTitle(string topic)
    {
        var cleaned = topic.Trim();
        cleaned = StripLeadingPrefix(cleaned, "explain ");
        cleaned = StripLeadingPrefix(cleaned, "understanding ");
        cleaned = StripLeadingPrefix(cleaned, "understand ");
        cleaned = StripLeadingPrefix(cleaned, "learn ");
        cleaned = StripLeadingPrefix(cleaned, "how to ");
        return $"ARCHITECTURE OF {cleaned.ToUpperInvariant()}";
    }

    private static string StripLeadingPrefix(string value, string prefix) => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? value[prefix.Length..].TrimStart() : value;

    private static string[] ExtractSteps(string narration, string coreIdea)
    {
        var steps = narration.Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText).Where(s => !string.IsNullOrWhiteSpace(s)).Take(5).ToList();
        if (steps.Count == 0) steps.Add(CleanCoreIdea(coreIdea));
        return steps.ToArray();
    }

    private static string[] DetectFlowSourceItems(string text)
    {
        var hits = new List<string>();
        var lower = text.ToLowerInvariant();
        if (lower.Contains("request") || lower.Contains("prompt") || lower.Contains("user")) hits.Add("User Request");
        if (lower.Contains("storage") || lower.Contains("file") || lower.Contains("bucket")) hits.Add("Storage");
        if (lower.Contains("database") || lower.Contains("sql") || lower.Contains("db")) hits.Add("Database");
        if (lower.Contains("api") || lower.Contains("http") || lower.Contains("webhook")) hits.Add("API");
        if (lower.Contains("stream") || lower.Contains("kafka") || lower.Contains("event")) hits.Add("Event Stream");
        if (hits.Count == 0) hits.AddRange(["Inputs", "Signals", "Events"]);
        return hits.Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray();
    }

    private static string[] DetectTopLaneItems(string text)
    {
        var hits = new List<string>();
        var lower = text.ToLowerInvariant();
        if (lower.Contains("clean") || lower.Contains("transform") || lower.Contains("etl")) hits.Add("Data Transformation");
        if (lower.Contains("aggregate") || lower.Contains("join") || lower.Contains("merge")) hits.Add("Aggregation");
        if (lower.Contains("feature") || lower.Contains("embedding")) hits.Add("Feature Engineering");
        if (lower.Contains("monitor") || lower.Contains("quality") || lower.Contains("validate")) hits.Add("Monitoring");
        return hits.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
    }

    private static string[] DetectBottomLaneItems(string text)
    {
        var hits = new List<string>();
        var lower = text.ToLowerInvariant();
        if (lower.Contains("store") || lower.Contains("warehouse") || lower.Contains("lake") || lower.Contains("cache")) hits.Add("Feature Store");
        if (lower.Contains("train") || lower.Contains("training") || lower.Contains("model")) hits.Add("Model Training");
        if (lower.Contains("serve") || lower.Contains("inference") || lower.Contains("endpoint") || lower.Contains("api")) hits.Add("Model Serving");
        return hits.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
    }

    private static (string[] leftItems, string[] rightItems) ExtractVsColumns(string narration, string coreIdea)
    {
        var sentences = narration.Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var wrong = new List<string>();
        var right = new List<string>();
        foreach (var sentence in sentences)
        {
            if (sentence.Contains("but actually", StringComparison.OrdinalIgnoreCase))
            {
                var parts = sentence.Split("but actually", 2, StringSplitOptions.TrimEntries);
                wrong.Add(parts[0].Replace("Most people think", "", StringComparison.OrdinalIgnoreCase).Trim(' ', ',', ':'));
                if (parts.Length > 1) right.Add(parts[1].Trim(' ', ',', ':'));
                continue;
            }
            if (wrong.Count <= right.Count) wrong.Add(sentence); else right.Add(sentence);
        }
        if (wrong.Count == 0) wrong.Add(CleanCoreIdea(coreIdea));
        if (right.Count == 0) right.Add("Use the correct mental model");
        return (wrong.Take(4).ToArray(), right.Take(4).ToArray());
    }

    private static string[] ExtractChartBars(string narration, string coreIdea)
    {
        var labels = narration.Split(['.', '!', '?', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(text => { var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3).ToArray(); return words.Length == 0 ? text : string.Join(' ', words); })
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();
        if (labels.Count == 0) labels.Add(CleanCoreIdea(coreIdea));
        return labels.ToArray();
    }

    private static string[] ExtractArchitectureNodes(string narration, string coreIdea)
    {
        var phrases = narration.Split(['.', '!', '?', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CleanStepText).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(text => { var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4).ToArray(); return words.Length == 0 ? text : string.Join(' ', words); })
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        if (phrases.Count == 0) phrases.Add(CleanCoreIdea(coreIdea));
        return phrases.ToArray();
    }

    private static string CleanStepText(string text)
    {
        var cleaned = text.Trim();
        foreach (var prefix in new[] { "First,", "Then,", "Next,", "Finally,", "After that,", "Last," })
        {
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return cleaned[prefix.Length..].Trim();
        }
        return cleaned;
    }

    private static string BuildStepHeading(string text, int stepNumber)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5).ToArray();
        return words.Length == 0 ? $"Step {stepNumber}" : string.Join(' ', words);
    }

    private static string CleanCoreIdea(string coreIdea)
    {
        const string prefix = "The viewer learns:";
        var cleaned = coreIdea.Trim();
        return cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? cleaned[prefix.Length..].Trim() : cleaned;
    }
}
