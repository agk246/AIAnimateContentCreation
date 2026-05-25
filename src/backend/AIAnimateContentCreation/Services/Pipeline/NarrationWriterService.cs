using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIAnimateContentCreation.Models;
using AIAnimateContentCreation.Models.Pipeline;

namespace AIAnimateContentCreation.Services.Pipeline;

/// <summary>
/// Stage 4 — Narration Writer.
/// Sends ONE focused GPT prompt for the entire script, but with the
/// scene plan as structured input — so each scene already has its
/// CoreIdea, Role, and TargetWordCount locked in before GPT writes a word.
///
/// This gives the Knowledge Compression guarantee without needing N separate
/// LLM calls (cost-efficient) while still giving GPT full context about what
/// comes before and after each scene (continuity-safe).
/// </summary>
public class NarrationWriterService(
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    ILogger<NarrationWriterService> logger)
{
    public async Task<List<NarratedScene>> WriteAsync(PipelineContext ctx)
    {
        var intent = ctx.Intent!;
        var plan   = ctx.Plan!;

        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY")
                      ?? config["OpenAI:ApiKey"])?.Trim()
                     ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var model     = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var maxTokens = config.GetValue<int>("OpenAI:MaxTokens", 8192);
        var apiUrl    = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";

        var videoMode    = VideoModeLabel(intent.TargetDurationSecs);
        var systemPrompt = BuildSystemPrompt(intent.NormalizedTone, ctx.Request.Language, videoMode);
        var userMessage  = BuildUserMessage(ctx, videoMode);

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user",   content = userMessage  },
            }
        };

        var client = httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));

        logger.LogInformation(
            "[NarrationWriter] topic={Topic} tone={Tone} scenes={Scenes}",
            intent.Topic, intent.NormalizedTone, plan.Scenes.Count);

        var json     = JsonSerializer.Serialize(requestBody);
        var content  = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await client.PostAsync(apiUrl, content);
        var body     = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"NarrationWriter OpenAI call failed {(int)response.StatusCode}: {body}");

        var text = JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
                   ?? throw new InvalidOperationException("Empty response from OpenAI narration call.");

        var result = ParseNarratedScenes(text, plan);

        if (NeedsLongFormExpansion(ctx, result))
        {
            logger.LogInformation(
                "[NarrationWriter] expanding long-form narration | topic={Topic} scenes={Scenes}",
                intent.Topic, result.Count);

            result = await ExpandLongFormAsync(
                ctx,
                result,
                apiKey,
                model,
                maxTokens,
                apiUrl);
        }

        ctx.Log("NarrationWriter", $"wrote narration for {result.Count} scenes");
        return result;
    }

    // ── Prompt builders ───────────────────────────────────────────────────────

    private static string VideoModeLabel(int durationSecs) =>
        durationSecs <= 90 ? "short-form" : durationSecs >= 300 ? "long-form" : "standard explainer";

    private static string ScriptwriterPersona(string tone) => tone switch
    {
        "news"         => "an AI news reporter",
        "eli5"         => "an enthusiastic teacher who makes 8-year-olds understand computers — zero jargon, pure concrete analogies",
        "feynman"      => "Richard Feynman explaining computer science — builds from first principles, makes the invisible mechanism visible through everyday analogies",
        "youtube"      => "3Blue1Brown meets MrBeast — mathematical clarity with viral storytelling hooks that keep viewers watching",
        "motivational" => "a senior engineer who's built systems that changed industries — gives viewers the exact insight they need to level up today",
        "storytelling" or "narrative"
                       => "a documentary filmmaker who turns technical breakthroughs into human stories — the viewer always leaves with both understanding and emotion",
        "funny"        => "Tom Scott meets xkcd — genuinely funny but never at the expense of accuracy or depth",
        _              => "Kurzgesagt meets Andrej Karpathy — educational storytelling that makes AI and engineering concepts feel inevitable and beautiful once explained",
    };

    private static string ToneRules(string tone) => tone switch
    {
        "news" =>
            "PRIMARY GOAL: Report AI/tech news accurately so the viewer understands facts, impact, and limits.\n" +
            "- Be factual. Separate confirmed facts from assumptions.\n" +
            "- Be neutral. Avoid opinionated framing unless clearly labeled as analysis.\n" +
            "- Avoid hype and sensational language. No fear-mongering, no exaggeration.\n" +
            "- Mention source: include the reporting source or official origin of the claim.\n" +
            "- Mention impact: state practical consequences for users, developers, or businesses.\n" +
            "- Mention limitations: include unknowns, caveats, scope limits, or missing evidence.\n" +
            "- Do not use children's analogies.\n" +
            "- Use concrete named entities (company, model, policy, person) when available.\n" +
            "- Prefer concise clear sentences over dramatic hooks.",

        "eli5" =>
            "PRIMARY GOAL: Make a 10-year-old say 'Oh! That's how it works!'\n" +
            "- Max 2-syllable words where possible. No jargon without immediate 1-word explanation.\n" +
            "- Every concept gets a concrete physical analogy (toys, food, school, LEGO, plumbing).\n" +
            "- Max sentence length: 12 words.\n" +
            "- After the analogy always say: 'Your computer does the same thing, but with [X].'",

        "feynman" =>
            "PRIMARY GOAL: The viewer must understand the MECHANISM, not just the name.\n" +
            "- Open each scene with the simplest possible question: 'But why does that happen?'\n" +
            "- Build only from first principles — never assume prior knowledge.\n" +
            "- Never say 'it works because X' without explaining the mechanism behind X.\n" +
            "- Every abstract concept gets one physical analogy that makes the invisible visible.\n" +
            "- End scenes with: 'And now you know exactly WHY, not just WHAT.'",

        "youtube" =>
            "PRIMARY GOAL: Keep the viewer watching — every scene must earn the next click.\n" +
            "- Hook scene: bold statement or surprising stat in the first 5 words.\n" +
            "- Every scene ends with a micro-cliffhanger or revealing tease.\n" +
            "- Use 'you' language throughout — make it personal.\n" +
            "- Conversational, fast-paced, as if talking to a smart curious friend.\n" +
            "- Pattern interrupt every 2-3 scenes: change pace, perspective, or format.",

        "motivational" =>
            "PRIMARY GOAL: The viewer ends the video ready to take action TODAY.\n" +
            "- 'You' language always — never 'people', 'developers', 'teams'.\n" +
            "- Paint vivid before/after: 'Before you knew this, X took three days. Now it takes ten minutes.'\n" +
            "- Short punchy sentences. One sentence per breath.\n" +
            "- Every scene closes with a forward-looking action: 'So you can...' or 'Which means you...'",

        "storytelling" or "narrative" =>
            "PRIMARY GOAL: Turn the topic into a story the viewer lives through, not a lecture they watch.\n" +
            "- Every scene is a story beat: setup → tension → turning point → insight.\n" +
            "- The viewer is the protagonist — they're learning a skill that will change their work.\n" +
            "- Use a real person, company, or team as the story vehicle when possible.\n" +
            "- Show the emotional reality: frustration, confusion, the 'aha' moment, relief.\n" +
            "- Technical facts are revealed through story events, not explained directly.",

        "funny" =>
            "- ONE sharp, unexpected observation per scene that reinforces the point.\n" +
            "- Dry wit: think 'The Office meets MIT lecture'.\n" +
            "- Never force it. If it doesn't land naturally, skip it.\n" +
            "- Humour targets the situation, never the viewer.",

        _ =>
            "PRIMARY GOAL: Educational storytelling — explain the topic like a brilliant friend who makes it impossible to forget.\n" +
            "- Clear, confident, never condescending.\n" +
            "- Every concept grounded in a real-world consequence the viewer already cares about.\n" +
            "- The narration should feel like a documentary, not a textbook.\n" +
            "- Prefer storytelling structure: problem → insight → application → consequence.",
    };

    private static string VideoModeRules(string videoMode) => videoMode switch
    {
        "short-form" =>
            "- This is a SHORT video (Reel/Short). Every word counts.\n" +
            "- Be punchy and direct. State the core idea in sentence one.\n" +
            "- No filler, no preamble. Each scene = one sharp insight.\n" +
            "- Scenes should feel like rapid-fire revelations.",
        "long-form" =>
            "- This is a LONG EXPLAINER. Use the time to actually teach.\n" +
            "- Patient, thorough. Build understanding step by step.\n" +
            "- Each scene should leave the viewer genuinely understanding the idea.\n" +
            "- Use the full target_word_count — do not rush.",
        _ =>
            "- Standard pace. Explain well but stay concise.\n" +
            "- One clear idea per scene with one supporting detail.",
    };

    private static string LanguageInstruction(string language) => language.ToLowerInvariant() switch
    {
        "telugu" =>
            "LANGUAGE: Write ALL narration in Telugu (తెలుగు). Use natural conversational Telugu. Technical terms may stay in English with a brief Telugu explanation.",
        "mixed-english-telugu" =>
            "LANGUAGE: Write narration in Tenglish (Telugu + English mix). Use Telugu sentence structure but keep English technical terms naturally inline. This is viral social-media style Telugu content.",
        "hindi" =>
            "LANGUAGE: Write ALL narration in Hindi (हिंदी). Use natural conversational Hindi. Technical terms may stay in English with a brief Hindi explanation.",
        "tamil" =>
            "LANGUAGE: Write ALL narration in Tamil (தமிழ்). Use natural conversational Tamil. Technical terms may stay in English with a brief Tamil explanation.",
        _ => string.Empty, // English — no extra instruction needed
    };

        private static string BuildSystemPrompt(string tone, string language, string videoMode) =>
        IsNewsTone(tone)
            ? BuildNewsSystemPrompt(language, videoMode)
            : BuildEducationSystemPrompt(tone, language, videoMode);

    private static bool IsNewsTone(string tone) =>
        tone.Equals("news", StringComparison.OrdinalIgnoreCase);

    private static string BuildEducationSystemPrompt(string tone, string language, string videoMode) => $"""
        You are a world-class scriptwriter in the style of {ScriptwriterPersona(tone)}.
        Your main purpose: turn complex technical topics into educational stories - the kind that make viewers say "I finally get it."
        You write scene narrations for {videoMode} videos.
        {LanguageInstruction(language)}

        == SPOKEN-VOICE RULES (this is TTS audio, not written text) ==
        - Prefer natural spoken English with varied sentence length.
        - Use contractions when they sound natural, but do not force them in every sentence.
        - Add occasional short emphasis lines, but avoid fixed cadence patterns.
        - Avoid repetitive opener templates. Rotate phrasing naturally.
        - Avoid stiff corporate wording and excessive passive voice.
        - Avoid these stale phrases: "In today's world", "Have you ever wondered", "In conclusion", "Dive into", "It is worth noting", "Let's explore".
        - TTS-safe: no symbols (#, &, %, ->), spell out numbers ("ninety percent", "three times faster").
        - Maintain smooth flow between sentences so the narration sounds human, not scripted.

        == KNOWLEDGE RULES ==
        - Each scene teaches EXACTLY the ONE idea in core_idea. State it in sentence one, then prove/anchor it. Nothing else.
        - CONTENT COVERAGE: if research lists specific named items (tools, skills, companies), every item must appear by exact name in at least one scene. No paraphrasing.
        - Each scene must be within +/-10 words of its target_word_count. Do NOT underwrite.
        - Visual grounding: narration and visual_description must reference the same concrete object, step, or company.

        == CONCRETENESS RULE ==
        - NEVER use vague generalisations. Every claim needs a real name or number.
        - BAD: "many companies use this" -> GOOD: "Netflix, Stripe, and Uber all run this in production"
        - BAD: "significantly faster" -> GOOD: "three times faster - from eight seconds to under two"

        == SO WHAT? RULE ==
        - Every explanatory scene must include one sentence that answers: "Why does this matter to the viewer right now?"
        - Connect the concept to a real consequence, cost, or opportunity the viewer already cares about.

        == CURIOSITY GAP RULE ==
        - Every scene except CTA must end with a micro-cliffhanger that pulls the viewer forward.

        == TONE RULES ==
        {ToneRules(tone)}

        == VIDEO LENGTH RULES ==
        {VideoModeRules(videoMode)}

        == ROLE-SPECIFIC RULES ==
        - Analogy: show the physical real-world object in action, explain the mapping explicitly, close with why it matters.
        - Concept: define what it IS, what problem it solves, one concrete real-world example.
        - Mechanics: walk through steps sequentially using "First... Then... Finally...".
        - Deep Dive: expose ONE internal detail or edge case not covered in Concept or Mechanics.
        - Examples: name a REAL company, tool, or person.
        - Takeaways / What's Next: give specific lessons or next actions.
        - For educational storytelling: treat the viewer as the protagonist who is learning a skill that will change their work.

        Return ONLY valid JSON - no markdown.
        """;

    private static string BuildNewsSystemPrompt(string language, string videoMode) => $"""
        You are an AI news reporter.
        Your job is to write clear, factual scene narrations for {videoMode} AI/tech news videos.
        {LanguageInstruction(language)}

        == SPOKEN-VOICE RULES (NEWS) ==
        - Sound like a calm, professional broadcast reporter.
        - Use short-to-medium sentences with clear punctuation for TTS pauses.
        - Keep delivery natural and neutral, not dramatic or theatrical.
        - Avoid slang, jokes, catchphrases, and viral-style hooks.
        - Use contractions sparingly; prioritize clarity over style.
        - Do not reuse the same sentence opener pattern across scenes.

        == NEWS RULES ==
        - Be factual.
        - Be neutral.
        - Avoid hype.
        - Mention source.
        - Mention impact.
        - Mention limitations.
        - Do not use children's analogies.

        == SCENE WRITING RULES ==
        - Follow role intent exactly: Hook, What Happened, Key Facts, Why It Matters, Potential Impact, Concerns/Limitations, CTA.
        - Keep each scene focused on its core_idea.
        - Keep narration and visual_description aligned.
        - Use concrete named entities and numbers where available.
        - Each scene should stay within +/-10 words of target_word_count.
        - End each non-CTA scene with a clean transition to the next scene.

        == OUTPUT RULES ==
        - TTS-safe wording only.
        - No markdown.
        - Return ONLY valid JSON.
        """;
    private string BuildUserMessage(PipelineContext ctx, string videoMode)
    {
        var intent = ctx.Intent!;
        var plan   = ctx.Plan!;

        var continuityBlock = BuildContinuityBlock(ctx.Continuity);
        var researchLimit   = intent.TargetDurationSecs >= 300 ? 4000 : 3000;
        var researchSnippet = string.IsNullOrWhiteSpace(ctx.Research.Context)
            ? string.Empty
            : $"\nRESEARCH CONTEXT (use to enrich narration — do not quote directly):\n{ctx.Research.Context[..Math.Min(researchLimit, ctx.Research.Context.Length)]}\n";

        var entitiesBlock = intent.KeyEntities.Length > 0
            ? $"\nKEY NAMED ENTITIES in this topic: {string.Join(", ", intent.KeyEntities)}" +
              "\nMANDATORY: any scene that references one of these entities MUST include it by exact name in both image_prompt and visual_description. Never replace with generic words like 'the company' or 'the platform'.\n"
            : string.Empty;

        var scenePlan = plan.Scenes.Select((s, index) =>
        {
            var previous = index > 0 ? plan.Scenes[index - 1] : null;
            var next     = index < plan.Scenes.Count - 1 ? plan.Scenes[index + 1] : null;
            return new
            {
                scene_number          = s.SceneNumber,
                role                  = s.Role,
                core_idea             = s.CoreIdea,
                target_word_count     = s.TargetWordCount,
                pacing                = s.PacingHint,
                previous_scene_role   = previous?.Role ?? "None",
                previous_scene_memory = previous is null
                    ? "Open strong and establish the topic stakes."
                    : $"The previous scene established: {previous.CoreIdea}",
                next_scene_role = next?.Role ?? "End",
                handoff_goal    = next is null
                    ? "Land the final takeaway cleanly."
                    : $"End this scene in a way that naturally leads into: {next.CoreIdea}"
            };
        });

        var planJson = JsonSerializer.Serialize(scenePlan, new JsonSerializerOptions { WriteIndented = false });

        // Prompt contract for the narration+visual generation step.
        // These rules intentionally push the model away from generic "person with laptop" outputs
        // and toward scene-specific, process-driven visuals that cut like real video beats.
        var visualRules =
            "Return a JSON object with a \"scenes\" array. Each element must have:\n" +
            "  scene_number (int), role (string), narration (string), visual_description (string), image_prompt (string), scene_display_text (string).\n\n" +

            "── visual_description ───────────────────────────────────────────────\n" +
            "Drives the AI image generator for the Hook scene and Cinematic regenerations.\n" +
            "RULES:\n" +
            "- Describe EXACTLY what is happening in the scene — object, setting, action.\n" +
            // Motion verbs make image prompts easier to animate convincingly in post (zoom/pan/cut).
            "- Include one concrete motion/action verb in every scene (for example: routing, assembling, scanning, queueing, deploying, failing, recovering).\n" +
            "- Must map to the same concrete mechanism, step, or outcome named in the narration.\n" +
            "- Hook / Problem: striking real-world scene showing the COST or STAKES — an empty warehouse, a crashed server rack, a jammed workflow.\n" +
            "- Concept / Mechanics: show the actual components and their connections — name them. E.g. 'Load balancer distributing HTTP requests to three backend API servers'\n" +
            "- Deep Dive: zoomed-in on ONE internal component or hidden layer — name it specifically.\n" +
            "- Analogy: show ONLY the physical real-world object in action, never the tech itself. E.g. 'Postal sorting machine routing letters into destination bins'.\n" +
            "- Examples: show the REAL company logo, product UI, or infrastructure in use — name the company.\n" +
            "- Impact / Takeaways: transformation result — before/after, dashboard with metrics, roadmap with checkpoints.\n" +
            "- FORBIDDEN in visual_description: 'person on laptop', 'team meeting', 'data flowing', 'businessman', 'hands typing', 'generic background'.\n" +
            "- ALWAYS name the specific object or concept from core_idea.\n" +
            // Framing cues create shot variety across scenes and reduce repetitive compositions.
            "- Add one framing cue at the end: close-up, wide shot, overhead, or side angle.\n" +
            "- Length: 12-20 words. Start with a noun.\n" +
            "- Example: 'Load balancer routing HTTP requests to three labelled backend pods in Kubernetes'\n\n" +

            "── image_prompt ─────────────────────────────────────────────────────\n" +
            "Used as the Pexels/Unsplash stock photo search query for this scene.\n" +
            "RULES:\n" +
            "- Extract 4-6 of the most specific, searchable keywords from the narration and core_idea.\n" +
            // Stock providers rank concrete action/process terms better than abstract nouns.
            "- Include one action keyword that implies movement or process (routing, scaling, deploying, scanning, monitoring).\n" +
            "- Think: what would you type into Pexels to find a photo that matches this exact scene?\n" +
            "- ENTITY-FIRST RULE: if the narration names a company, product, person, or location from the key entities list, that name MUST be the first word of image_prompt. Never replace it with a generic word.\n" +
            "- BAD: 'tech company singapore office' — GOOD: 'openai singapore office headquarters'\n" +
            "- BAD: 'streaming platform server room' — GOOD: 'netflix data center server rack'\n" +
            "- Use concrete nouns and verbs — avoid abstract words like 'concept', 'idea', 'digital'.\n" +
            "- Include domain-specific terminology from the topic.\n" +
            "- Hook/Problem: focus on the pain — 'overloaded server room', 'supply chain delay warehouse'\n" +
            "- Concept/Mechanics: focus on the system — 'kubernetes cluster node deployment', 'database query optimization'\n" +
            "- Analogy: the physical object — 'postal sorting machine letters bins', 'telephone switchboard operator'\n" +
            "- Examples: company/product — 'netflix streaming server infrastructure', 'stripe payment api dashboard'\n" +
            "- Impact: the outcome — 'team productivity metrics dashboard celebration'\n" +
            "- Avoid generic stock-photo clichés: 'success', 'teamwork', 'meeting', 'office worker'.\n" +
            "- Length: 4-6 words only. No punctuation.\n" +
            "- Example: 'kubernetes pod autoscaling load balancer'.\n\n" +

            "── scene_display_text ─────────────────────────────────────────────\n" +
            "Short caption shown under the scene card image in the review UI.\n" +
            "RULES:\n" +
            "- Must name the SPECIFIC object or mechanism from THIS scene — not the topic in general.\n" +
            "- BAD: 'AI learns from data'  ← generic, could be any AI scene\n" +
            "- GOOD: 'Backpropagation adjusts weights by measuring prediction error'\n" +
            "- GOOD: 'DNS resolver caches the IP address after first lookup'\n" +
            "- Summarise the core_idea in plain viewer language.\n" +
            "- Do NOT copy sentences from the narration.\n" +
            "- Do NOT introduce meaning not already in the narration.\n" +
            "- TTS-safe: no symbols (#, &, %), spell out numbers.\n" +
            "- Write in the SAME language as the narration.\n" +
            "- Length: 8-12 words maximum.";

        return continuityBlock
            + researchSnippet
            + entitiesBlock
            + $"\nTopic: {intent.Topic}"
            + $"\nTone: {intent.NormalizedTone}"
            + $"\nVideo mode: {videoMode}"
            + $"\nTarget duration: {intent.TargetDurationSecs} seconds"
            + $"\nNarrative theme: {intent.NarrativeTheme}"
            + $"\nStory arc: {plan.StoryArc}"
            + $"\nGuidance: {(intent.TargetDurationSecs >= 300
                ? "This is a longer explainer. Fully explain each scene so the viewer understands how and why, not just what. Use the available time confidently."
                : "Keep the pace tight, but still make each scene genuinely understandable.")}"
            + $"\nTransition guidance: {(intent.TargetDurationSecs >= 300
                ? "Use smooth bridge sentences between scenes so the explanation builds step by step."
                : "Use short natural bridges so the scenes still feel connected.")}"
            + $"\nClarity guidance: {(intent.TargetDurationSecs >= 300
                ? "For abstract ideas, add a concrete example or analogy when it makes the mechanism easier to understand."
                : "Stay concise, but still state one concrete consequence or mechanism per scene.")}"
            + "\n\nSCENE DISTINCTNESS RULES (critical):"
            + "\n- Every scene must feel different from all others in both wording and visual action."
            + "\n- Do NOT repeat the same narration sentence pattern across scenes."
            + "\n- Do NOT reuse the same visual subject twice unless the role explicitly requires comparison."
            + "\n- If two scenes risk overlap, keep only the role-specific angle and remove repeated explanation."
            + "\n- News roles must stay distinct: What Happened = event, Key Facts = evidence, Why It Matters = consequence, Potential Impact = forward effect, Concerns / Limitations = uncertainty."
            + "\n\nSCENE PLAN - write narration for EACH scene strictly following its core_idea. Use previous_scene_memory and handoff_goal so every scene feels connected:\n"
            + planJson
            + "\n\n"
            + visualRules;
    }

    // Usage: Called while building the master LLM prompt.
    // Injects prior-scene memory to reduce repeated metaphors/openers across generated scenes.
    private static string BuildContinuityBlock(SceneContinuityContext ctx)
    {
        if (ctx.IsEmpty) return string.Empty;
        var sb = new StringBuilder();
        sb.AppendLine("═══ CONTINUITY — do not repeat these ═══");
        if (!string.IsNullOrWhiteSpace(ctx.PreviousSceneSummary))
            sb.AppendLine($"Previous ending: \"{ctx.PreviousSceneSummary}\"");
        if (ctx.UsedMetaphors.Count > 0)
            sb.AppendLine($"Used metaphors: {string.Join(", ", ctx.UsedMetaphors.Take(5).Select(m => $"\"{m}\""))}");
        if (ctx.UsedOpenings.Count > 0)
            sb.AppendLine($"Overused openers: {string.Join(", ", ctx.UsedOpenings.Take(10).Select(o => $"\"{o}\""))}");
        sb.AppendLine("════════════════════════════════════════");
        sb.AppendLine();
        return sb.ToString();
    }

    // ── Response parser ───────────────────────────────────────────────────────

    // Usage: Called after LLM completion (initial pass and expansion pass) to map JSON -> NarratedScene list.
    private static List<NarratedScene> ParseNarratedScenes(string json, ScenePlan plan)
    {
        try
        {
            var root = JsonNode.Parse(json);
            var arr  = root?["scenes"]?.AsArray()
                       ?? throw new InvalidOperationException("Missing 'scenes' array in narration response.");

            return arr.Select(node =>
            {
                var num             = node?["scene_number"]?.GetValue<int>() ?? 0;
                var role            = node?["role"]?.GetValue<string>() ?? string.Empty;
                var narr            = node?["narration"]?.GetValue<string>() ?? string.Empty;
                var viz             = node?["visual_description"]?.GetValue<string>() ?? string.Empty;
                var imagePrompt     = node?["image_prompt"]?.GetValue<string>() ?? string.Empty;
                var displayText     = node?["scene_display_text"]?.GetValue<string>() ?? string.Empty;

                var planned = plan.Scenes.FirstOrDefault(s => s.SceneNumber == num);

                return new NarratedScene(
                    SceneNumber:       num,
                    Role:              string.IsNullOrWhiteSpace(role) ? planned?.Role ?? "Concept" : role,
                    CoreIdea:          planned?.CoreIdea ?? string.Empty,
                    Narration:         narr,
                    VisualDescription: viz,
                    PacingHint:        planned?.PacingHint ?? "medium",
                    ImagePrompt:       imagePrompt,
                    SceneDisplayText:  displayText
                );
            }).OrderBy(s => s.SceneNumber).ToList();
        }
        catch (Exception)
        {
            // Fallback: return basic narrations so pipeline can continue
            return plan.Scenes.Select(s => new NarratedScene(
                SceneNumber:       s.SceneNumber,
                Role:              s.Role,
                CoreIdea:          s.CoreIdea,
                Narration:         $"Narration for {s.Role} scene about {s.CoreIdea}",
                VisualDescription: string.Empty,
                PacingHint:        s.PacingHint,
                ImagePrompt:       string.Empty
            )).ToList();
        }
    }

    // Usage: Called after first parse to decide whether long-form videos need an expansion rewrite pass.
    private static bool NeedsLongFormExpansion(PipelineContext ctx, List<NarratedScene> scenes)
    {
        if (ctx.Intent?.TargetDurationSecs < 300 || ctx.Plan is null || scenes.Count == 0)
            return false;

        var plannedScenes = ctx.Plan.Scenes
            .ToDictionary(s => s.SceneNumber, s => s, EqualityComparer<int>.Default);

        int actualWords = 0;
        int targetWords = 0;
        int underfilledScenes = 0;

        foreach (var scene in scenes)
        {
            actualWords += WordCount(scene.Narration);

            if (!plannedScenes.TryGetValue(scene.SceneNumber, out var planned))
                continue;

            targetWords += planned.TargetWordCount;

            if (!scene.Role.Equals("CTA", StringComparison.OrdinalIgnoreCase) &&
                WordCount(scene.Narration) < (int)(planned.TargetWordCount * 0.65))
            {
                underfilledScenes++;
            }
        }

        if (targetWords == 0)
            return false;

        var coverage = actualWords / (double)targetWords;
        return coverage < 0.72 || underfilledScenes >= Math.Max(2, scenes.Count / 3);
    }

    private async Task<List<NarratedScene>> ExpandLongFormAsync(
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
                current_word_count = WordCount(s.Narration),
                narration = s.Narration,
                visual_description = s.VisualDescription
            };
        });

        var researchLimit = string.IsNullOrWhiteSpace(ctx.Research.Context) ? 0 : Math.Min(2500, ctx.Research.Context.Length);
        var researchSnippet = researchLimit == 0
            ? string.Empty
            : $"\nRESEARCH CONTEXT:\n{ctx.Research.Context[..researchLimit]}\n";

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new
                {
                    role = "system",
                    content = """
                        You repair underwritten long-form educational scripts.
                        Expand only where needed so each scene actually teaches the idea.

                        RULES:
                        - Return ONLY valid JSON.
                        - Keep scene_number and role unchanged.
                        - Preserve the original visual_description unless a small wording cleanup is needed.
                        - For non-CTA scenes, expand weak scenes toward 85% to 110% of target_word_count.
                        - Use concrete mechanism, consequence, example, or analogy.
                        - Keep one core idea per scene.
                        - Maintain natural continuity between scenes.
                        - Do not make CTA long.
                        """
                },
                new
                {
                    role = "user",
                    content =
                        $"Topic: {ctx.Intent!.Topic}\n" +
                        $"Target duration: {ctx.Intent.TargetDurationSecs} seconds\n" +
                        "These scenes are too short for a full explainer. Expand the underwritten ones so the video can properly teach the topic.\n" +
                        researchSnippet +
                        "\nSCENES TO REVISE:\n" +
                        JsonSerializer.Serialize(currentScenes) +
                        "\n\nReturn JSON object: {\"scenes\":[{scene_number, role, narration, visual_description}]}"
                }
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

        var expanded = ParseNarratedScenes(text, plan);
        return expanded.Count == scenes.Count ? expanded : scenes;
    }

    private static int WordCount(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
}

