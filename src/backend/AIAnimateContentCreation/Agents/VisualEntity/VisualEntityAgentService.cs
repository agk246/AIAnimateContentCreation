using AIAnimateContentCreation.Agents.VisualEntity.Contracts;

namespace AIAnimateContentCreation.Agents.VisualEntity;

/// <summary>
/// Rule-based visual entity extractor.
/// Converts abstract concepts into concrete, camera-visible objects.
/// </summary>
public sealed class VisualEntityAgentService : IVisualEntityAgent
{
    private static readonly Dictionary<string, string[]> ConceptToObjects = new(StringComparer.OrdinalIgnoreCase)
    {
        ["prompt security"] = ["laptop", "ai chatbot screen", "security shield icon", "developer"],
        ["prompt injection"] = ["developer", "terminal", "chatbot screen", "warning indicator"],
        ["ai safety"] = ["ai dashboard", "security alert panel", "monitor", "developer"],
        ["dynamic prompting"] = ["laptop", "chat interface", "developer", "keyboard"],
        ["prompt engineering"] = ["developer", "code editor", "laptop", "chat window"],
        ["ai interaction"] = ["person", "laptop", "chatbot screen", "typing hands"],
        ["ai conversation"] = ["chat bubbles", "phone screen", "laptop", "user"],
        ["real-time adaptation"] = ["dashboard", "live graph", "monitor", "developer"],
        ["rag"] = ["server rack", "monitor", "data flow diagram", "developer"],
        ["vector database"] = ["server room", "database dashboard", "monitor", "network cables"],
        ["api"] = ["code editor", "terminal", "developer", "monitor"],
        ["json"] = ["code screen", "json file", "developer", "monitor"],
        ["git"] = ["terminal", "code editor", "developer", "repository screen"]
    };

    private static readonly HashSet<string> KnownCompanies = new(StringComparer.OrdinalIgnoreCase)
    {
        "OpenAI","Google","Microsoft","Meta","Amazon","GitHub","Anthropic","NVIDIA","Apple","Tesla"
    };

    private static readonly HashSet<string> KnownTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "VS Code","Visual Studio Code","GitHub","Terminal","Docker","Kubernetes","Postman","Jupyter"
    };

    private static readonly HashSet<string> KnownProducts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Codex","ChatGPT","Gemini","Copilot","Claude","Azure OpenAI","Polymarket"
    };

    public VisualEntityResult Extract(VisualEntityRequest request)
    {
        var source = $"{request.Topic} {request.Narration} {request.VisualIntent} {request.ExistingStockQuery} {request.AiImagePrompt} {request.ResearchContext} {string.Join(" ", request.ResearchSources)}";
        var companies = ExtractFromSet(source, KnownCompanies);
        var products = ExtractFromSet(source, KnownProducts);
        var tools = ExtractFromSet(source, KnownTools);
        var people = ExtractLikelyPeople(source);
        var locations = ExtractLikelyLocations(source);

        foreach (var kv in ConceptToObjects)
        {
            if (source.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))
            {
                var visible = kv.Value
                    .Concat(MapEntitiesToVisibleObjects(companies, products, tools, people, locations))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(6)
                    .ToList();
                return new VisualEntityResult(kv.Key, visible, companies, products, tools, people, locations);
            }
        }

        var fallback = BuildFallbackObjects(source)
            .Concat(MapEntitiesToVisibleObjects(companies, products, tools, people, locations))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();
        return new VisualEntityResult(request.Topic, fallback, companies, products, tools, people, locations);
    }

    private static List<string> BuildFallbackObjects(string source)
    {
        var s = source.ToLowerInvariant();
        if (s.Contains("chat") || s.Contains("prompt") || s.Contains("ai"))
            return ["laptop", "chat interface", "developer", "keyboard"];
        if (s.Contains("security") || s.Contains("cyber"))
            return ["developer", "security dashboard", "monitor", "warning icon"];
        if (s.Contains("code") || s.Contains("api") || s.Contains("json"))
            return ["code editor", "monitor", "developer", "terminal"];
        if (s.Contains("cloud") || s.Contains("database") || s.Contains("server"))
            return ["server rack", "monitor", "datacenter", "network cables"];
        return ["developer", "laptop", "monitor", "workspace"];
    }

    private static List<string> ExtractFromSet(string source, HashSet<string> candidates) =>
        candidates.Where(c => source.Contains(c, StringComparison.OrdinalIgnoreCase)).ToList();

    private static List<string> ExtractLikelyPeople(string source)
    {
        // Light heuristic: capture "X CEO" / "X founder" style person mentions.
        var tokens = source.Split([' ', ',', '.', ':', ';', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        var people = new List<string>();
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var next = tokens[i + 1].ToLowerInvariant();
            if (next is "ceo" or "founder" or "engineer")
                people.Add(tokens[i]);
        }
        return people.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> ExtractLikelyLocations(string source)
    {
        var known = new[] { "San Francisco", "New York", "London", "Seattle", "Bangalore", "Tokyo" };
        return known.Where(l => source.Contains(l, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static IEnumerable<string> MapEntitiesToVisibleObjects(
        List<string> companies,
        List<string> products,
        List<string> tools,
        List<string> people,
        List<string> locations)
    {
        var visible = new List<string>();
        if (companies.Count > 0) visible.Add("company office");
        if (products.Count > 0) visible.Add("product dashboard");
        if (tools.Any(t => t.Contains("VS Code", StringComparison.OrdinalIgnoreCase))) visible.Add("vscode editor");
        if (tools.Any(t => t.Contains("GitHub", StringComparison.OrdinalIgnoreCase))) visible.Add("repository screen");
        if (tools.Any(t => t.Contains("Terminal", StringComparison.OrdinalIgnoreCase))) visible.Add("terminal window");
        if (people.Count > 0) visible.Add("professional portrait office");
        if (locations.Count > 0) visible.Add("city office building");
        return visible;
    }
}
