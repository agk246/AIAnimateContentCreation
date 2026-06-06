using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Agents.Pipeline.Stages;

/// <summary>
/// Stage orchestrator for narration generation.
/// Coordinates prompt construction, OpenAI completion, response parsing,
/// and optional long-form expansion.
/// </summary>
public class NarrationWriterService(
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    INarrationPromptBuilder promptBuilder,
    INarrationResponseParser responseParser,
    INarrationExpansionClient expansionClient,
    ILogger<NarrationWriterService> logger) : INarrationWriterStage
{
    public async Task<List<NarratedScene>> WriteAsync(PipelineContext ctx)
    {
        var intent = ctx.Intent!;
        var plan = ctx.Plan!;

        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
                     ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var model = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var maxTokens = config.GetValue<int>("OpenAI:MaxTokens", 8192);
        var apiUrl = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";

        var videoMode = promptBuilder.VideoModeLabel(intent.TargetDurationSecs);
        var systemPrompt = promptBuilder.BuildSystemPrompt(intent.NormalizedTone, ctx.Request.Language, videoMode);
        var userMessage = promptBuilder.BuildUserMessage(ctx, videoMode);

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userMessage },
            }
        };

        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        logger.LogInformation("[NarrationWriter] topic={Topic} tone={Tone} scenes={Scenes}",
            intent.Topic, intent.NormalizedTone, plan.Scenes.Count);

        var response = await client.PostAsync(apiUrl,
            new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json"));
        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"NarrationWriter OpenAI call failed {(int)response.StatusCode}: {body}");

        var text = JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
                   ?? throw new InvalidOperationException("Empty response from OpenAI narration call.");

        var result = responseParser.ParseNarratedScenes(text, plan);

        if (responseParser.NeedsLongFormExpansion(ctx, result))
        {
            logger.LogInformation("[NarrationWriter] expanding long-form narration | topic={Topic} scenes={Scenes}",
                intent.Topic, result.Count);

            result = await expansionClient.ExpandLongFormAsync(ctx, result, apiKey, model, maxTokens, apiUrl);
        }

        ctx.Log("NarrationWriter", $"wrote narration for {result.Count} scenes");
        return result;
    }
}
