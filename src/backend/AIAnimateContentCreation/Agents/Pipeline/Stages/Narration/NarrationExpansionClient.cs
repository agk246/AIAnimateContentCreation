using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;

/// <summary>
/// Executes long-form narration expansion through OpenAI when needed.
/// </summary>
public sealed class NarrationExpansionClient(
    IHttpClientFactory httpClientFactory,
    NarrationPromptTemplateLoader templateLoader,
    INarrationResponseParser parser,
    ILogger<NarrationExpansionClient> logger) : INarrationExpansionClient
{
    public async Task<List<NarratedScene>> ExpandLongFormAsync(
        PipelineContext ctx,
        List<NarratedScene> scenes,
        string apiKey,
        string model,
        int maxTokens,
        string apiUrl)
    {
        var plan = ctx.Plan!;
        var currentScenes = scenes.Select(s =>
        {
            var planned = plan.Scenes.FirstOrDefault(p => p.SceneNumber == s.SceneNumber);
            return new
            {
                scene_number = s.SceneNumber,
                role = s.Role,
                core_idea = planned?.CoreIdea ?? s.CoreIdea,
                target_word_count = planned?.TargetWordCount ?? 0,
                current_word_count = parser.WordCount(s.Narration),
                narration = s.Narration,
                visual_description = s.VisualDescription
            };
        });

        var systemPrompt = templateLoader.Load("EXPANSION_SYSTEM_PROMPT.md");
        var userPromptTemplate = templateLoader.Load("EXPANSION_USER_PROMPT.md");
        var userPrompt = userPromptTemplate
            .Replace("{{TOPIC}}", ctx.Intent!.Topic, StringComparison.Ordinal)
            .Replace("{{TARGET_DURATION_SECS}}", ctx.Intent.TargetDurationSecs.ToString(), StringComparison.Ordinal)
            .Replace("{{CURRENT_SCENES_JSON}}", JsonSerializer.Serialize(currentScenes), StringComparison.Ordinal);

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };

        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var json = JsonSerializer.Serialize(requestBody);
        var response = await client.PostAsync(apiUrl, new StringContent(json, Encoding.UTF8, "application/json"));
        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("[NarrationWriter] long-form expansion failed {Status}: {Body}", (int)response.StatusCode, body);
            return scenes;
        }

        var text = JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(text))
            return scenes;

        var expanded = parser.ParseNarratedScenes(text, plan);
        return expanded.Count == scenes.Count ? expanded : scenes;
    }
}
