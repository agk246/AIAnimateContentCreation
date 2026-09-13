using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using AIAnimateContentCreation.Agents.Content;
using AIAnimateContentCreation.Agents.Content.Contracts;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

public class ContentAiService(
    IConfiguration config,
    ILogger<ContentAiService> logger,
    IContentModelClient contentModelClient,
    ContentPromptTemplateLoader contentPromptTemplateLoader)
{
    // Generation prompt is externalized to keep prompt iteration separate from service logic.
    private string GetGenerateSystemPrompt()
        => contentPromptTemplateLoader.Load("GENERATE_SYSTEM_PROMPT.md");

    // ── Per-request user message with scene count guidance ────────────────────

    private string BuildUserMessage(
        string topic, int sceneCount, string contentTone,
        string language, string? researchContext = null,
        VerifiedResearchPayload? verifiedPayload = null,
        string imageModel = "unsplash",
        int targetDurationSecs = 180,
        SceneContinuityContext? continuity = null)
    {
        var groundedResearchContext = contentTone.Equals("news", StringComparison.OrdinalIgnoreCase)
            ? BuildNewsFactGroundingContext(topic, researchContext, verifiedPayload)
            : researchContext;
        // ── Continuity block injected at the top of every user message ────────
        var continuityBlock = BuildContinuityBlock(continuity);
        var targetWords = Math.Max(60, targetDurationSecs * 150 / 60);
        var targetWordMin = Math.Max(40, (int)Math.Round(targetWords * 0.9));
        var targetWordMax = Math.Max(targetWordMin + 20, (int)Math.Round(targetWords * 1.1));
        var targetMinutes = targetDurationSecs / 60.0;

        // Mentor tone always generates a fixed 13-scene deep-teaching structure
        if (contentTone.Equals("mentor", StringComparison.OrdinalIgnoreCase))
        {
            var ctxPrefixMentor = string.IsNullOrWhiteSpace(groundedResearchContext) ? "" : groundedResearchContext + "\n\n";
            return contentPromptTemplateLoader.Load("USER_MENTOR_TEMPLATE.md")
                .Replace("{{CTX_PREFIX}}", ctxPrefixMentor, StringComparison.Ordinal)
                .Replace("{{CONTINUITY_BLOCK}}", continuityBlock, StringComparison.Ordinal)
                .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
                .Replace("{{TARGET_DURATION_SECS}}", targetDurationSecs.ToString(), StringComparison.Ordinal)
                .Replace("{{TARGET_MINUTES}}", targetMinutes.ToString("F1"), StringComparison.Ordinal)
                .Replace("{{TARGET_WORD_MIN}}", targetWordMin.ToString(), StringComparison.Ordinal)
                .Replace("{{TARGET_WORD_MAX}}", targetWordMax.ToString(), StringComparison.Ordinal)
                .Replace("{{TONE_INSTRUCTION}}", BuildToneInstruction(contentTone), StringComparison.Ordinal)
                .Replace("{{LANGUAGE_INSTRUCTION}}", BuildLanguageInstruction(language), StringComparison.Ordinal);
        }

        // Educational / ELI5 / Feynman tones
        var isEducationalTone = contentTone.ToLowerInvariant() is "educational" or "eli5" or "feynman";
        if (isEducationalTone)
        {
            // Detect whether the context contains an explicit scene plan (from PrepareFromImage)
            // OR a KEY DATA numbered step list (from ResearchAgentService / regular prepare path).
            var isExplicitPlan = !string.IsNullOrWhiteSpace(groundedResearchContext)
                                 && groundedResearchContext.Contains("REQUIRED SCENE PLAN");

            // Extract numbered steps from KEY DATA section (e.g. "• 1. User Query")
            var keyDataSteps = ExtractKeyDataSteps(groundedResearchContext);
            var isStepDriven = isExplicitPlan || keyDataSteps.Count >= 3;

            var ctxPrefixEdu = string.IsNullOrWhiteSpace(groundedResearchContext) ? "" : groundedResearchContext + "\n\n";

            if (isStepDriven)
            {
                // Build an inline scene plan from KEY DATA steps if no explicit plan exists
                string scenePlanSection;
                if (isExplicitPlan)
                {
                    scenePlanSection = "Follow the REQUIRED SCENE PLAN above exactly.";
                }
                else
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine("REQUIRED SCENE PLAN — follow this EXACTLY, one JSON scene per line:");
                    sb.AppendLine("  Scene 1 → Hook       : Introduce the topic with a surprising fact or claim (25-35 words)");
                    for (int i = 0; i < keyDataSteps.Count; i++)
                        sb.AppendLine($"  Scene {i + 2} → Concept    : Teach step: {keyDataSteps[i]}  (50-70 words)");
                    sb.AppendLine($"  Scene {keyDataSteps.Count + 2} → CTA        : Topic-specific closing prompt (15-20 words)");
                    scenePlanSection = sb.ToString();
                }

                int totalScenes = isExplicitPlan ? sceneCount : keyDataSteps.Count + 2;

                return contentPromptTemplateLoader.Load("USER_EDU_STEP_TEMPLATE.md")
                    .Replace("{{CTX_PREFIX}}", ctxPrefixEdu, StringComparison.Ordinal)
                    .Replace("{{CONTINUITY_BLOCK}}", continuityBlock, StringComparison.Ordinal)
                    .Replace("{{SCENE_PLAN_SECTION}}", scenePlanSection + Environment.NewLine, StringComparison.Ordinal)
                    .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
                    .Replace("{{TOTAL_SCENES}}", totalScenes.ToString(), StringComparison.Ordinal)
                    .Replace("{{WORDS_PER_SCENE_MIN}}", Math.Max(25, targetWordMin / totalScenes).ToString(), StringComparison.Ordinal)
                    .Replace("{{WORDS_PER_SCENE_MAX}}", Math.Max(35, targetWordMax / totalScenes).ToString(), StringComparison.Ordinal)
                    .Replace("{{TONE_INSTRUCTION}}", BuildToneInstruction(contentTone), StringComparison.Ordinal)
                    .Replace("{{LANGUAGE_INSTRUCTION}}", BuildLanguageInstruction(language), StringComparison.Ordinal);
            }

            return contentPromptTemplateLoader.Load("USER_EDU_GENERAL_TEMPLATE.md")
                .Replace("{{CTX_PREFIX}}", ctxPrefixEdu, StringComparison.Ordinal)
                .Replace("{{CONTINUITY_BLOCK}}", continuityBlock, StringComparison.Ordinal)
                .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
                .Replace("{{TARGET_DURATION_SECS}}", targetDurationSecs.ToString(), StringComparison.Ordinal)
                .Replace("{{TARGET_MINUTES}}", targetMinutes.ToString("F1"), StringComparison.Ordinal)
                .Replace("{{TARGET_WORD_MIN}}", targetWordMin.ToString(), StringComparison.Ordinal)
                .Replace("{{TARGET_WORD_MAX}}", targetWordMax.ToString(), StringComparison.Ordinal)
                .Replace("{{TONE_INSTRUCTION}}", BuildToneInstruction(contentTone), StringComparison.Ordinal)
                .Replace("{{LANGUAGE_INSTRUCTION}}", BuildLanguageInstruction(language), StringComparison.Ordinal);
        }

        // ── Scene-count guidance: fixed (client chose) vs planner-driven
        var isNewsTone = contentTone.Equals("news", StringComparison.OrdinalIgnoreCase);
        string selectionHint;
        if (sceneCount > 0)
        {
            // Client specified an exact number — honour it.
            // News uses information-first roles (What Changed, Why Now, Who It Affects, Impact);
            // never Analogy/Deep Dive/Mechanics/Mistakes which belong to educational content.
            if (isNewsTone)
            {
                selectionHint = sceneCount switch
                {
                    <= 3 => $"Use exactly {sceneCount} scenes: Hook → [pick {sceneCount - 2} highest-impact news role(s)] → CTA",
                    4    => "Use exactly 4 scenes: Hook → What Changed → Why It Matters Now → CTA",
                    5    => "Use exactly 5 scenes: Hook → What Changed → Release Details → Why It Matters Now → CTA",
                    6    => "Use exactly 6 scenes: Hook → What Changed → Release Details → Why It Matters Now → Who It Affects → CTA",
                    7    => "Use exactly 7 scenes: Hook → What Changed → Release Details → Why It Matters Now → Who It Affects → What's Next → CTA",
                    8    => "Use exactly 8 scenes: Hook → What Changed → Release Details → Why It Matters Now → Who It Affects → Impact → What's Next → CTA",
                    9    => "Use exactly 9 scenes: Hook → What Changed → Release Details → Why It Matters Now → Who It Affects → Impact → Real Story → What's Next → CTA",
                    10   => "Use exactly 10 scenes: Hook → What Changed → Release Details → Why It Matters Now → Who It Affects → Impact → Real Story → Context → What's Next → CTA",
                    11   => "Use exactly 11 scenes: Hook → What Changed → Release Details → Why It Matters Now → Who It Affects → Impact → Real Story → Context → Key Facts → What's Next → CTA",
                    _    => $"Use exactly {Math.Min(sceneCount, 12)} scenes: Hook → What Changed → Release Details → Why It Matters Now → Who It Affects → Impact → Real Story → Context → Key Facts → What's Next → Takeaways → CTA"
                };
            }
            else
            {
                selectionHint = sceneCount switch
                {
                    <= 3 => $"Use exactly {sceneCount} scenes: Hook → [pick {sceneCount - 2} highest-impact role(s) for this topic] → CTA",
                    4    => "Use exactly 4 scenes: Hook → [2 best roles for this topic] → CTA",
                    5    => "Use exactly 5 scenes: Hook → Problem → Concept → [1 fitting role] → CTA",
                    6    => "Use exactly 6 scenes: Hook → Problem → Concept → [2 fitting roles] → CTA",
                    7    => "Use exactly 7 scenes: Hook → Problem → Real Story → Concept → Deep Dive → [1 fitting role] → CTA",
                    8    => "Use exactly 8 scenes: Hook → Problem → Real Story → Concept → Deep Dive → [2 fitting roles] → CTA",
                    9    => "Use exactly 9 scenes: Hook → Problem → Real Story → Concept → Concept → Deep Dive → Impact → [1 fitting role] → CTA",
                    10   => "Use exactly 10 scenes: Hook → Problem → Real Story → Concept → Concept → Deep Dive → Impact → Mistakes → [1 fitting role] → CTA",
                    11   => "Use exactly 11 scenes: Hook → Problem → Real Story → Concept → Concept → Deep Dive → Impact → Mistakes → What's Next → [1 fitting role] → CTA",
                    _    => $"Use exactly {Math.Min(sceneCount, 12)} scenes: Hook → Problem → Real Story → Concept → Concept → Deep Dive → Impact → Mistakes → Examples → What's Next → Takeaways → CTA"
                };
            }
        }
        else
        {
            // Planner-driven: GPT decides scene count based on topic complexity + duration.
            var minScenes  = Math.Max(4,  targetDurationSecs / 30);   // 1 scene per ~30 s floor
            var maxScenes  = Math.Min(15, targetDurationSecs / 15);   // 1 scene per ~15 s ceiling
            var midScenes  = (minScenes + maxScenes) / 2;
            // News roles are information-first: never Analogy (belongs in educational/study content only).
            var availableRoles = isNewsTone
                ? "Problem, Real Story, Concept, Impact, What Changed, Why Now, Who It Affects, What's Next, Takeaways. NEVER use Analogy, Deep Dive, Mechanics, Mistakes, or Examples for news — those are educational-content roles."
                : "Problem, Real Story, Concept, Analogy, Deep Dive, Mechanics, Examples, Mistakes, Impact, What's Next, Takeaways.";
            selectionHint = $"""
                TARGET DURATION: {targetDurationSecs} seconds ({targetDurationSecs / 60.0:F1} min)
                SCENE COUNT DECISION — choose the RIGHT number for this topic's complexity:
                  • Simple / single-concept topic    → {minScenes}–{minScenes + 2} scenes
                  • Medium / multi-step topic         → {midScenes - 1}–{midScenes + 1} scenes
                  • Complex / deep-dive topic         → {maxScenes - 2}–{maxScenes} scenes

                RULES:
                - ALWAYS start with Hook and end with CTA.
                - Fill the middle with the roles that genuinely serve this topic.
                - Do NOT pad with filler scenes just to hit a number.
                - Do NOT cut content that the topic requires.
                - Each scene narration: ~{targetDurationSecs / midScenes * 150 / 60} words (to fill {targetDurationSecs / midScenes}s at 150 wpm).
                - Available roles (use only what fits): {availableRoles}
                """;
        }

        var imageStyleGuidance = imageModel.ToLowerInvariant() switch
        {
            "studio-3d" or "pixar-3d" => """

              ═══ AI IMAGE STYLE: STUDIO 3D ANIMATION ═══
              ALL ai_image_prompt fields MUST describe a professional CGI 3D animation scene.
              Prompts are sent to an AI image generator — write for VISUAL RENDERING, not stock search.

              RULES for ai_image_prompt in Studio-3D mode:
              - ALWAYS include an expressive 3D CGI character as the focal point
              - Character: round smooth face, large expressive eyes, clear readable emotion and body language
              - Name the emotion and action explicitly: "a wide-eyed 3D engineer pointing excitedly at a hologram"
              - Environment: vivid and detailed — glowing lab, cozy lit office, futuristic city skyline, warm studio
              - Lighting: "volumetric studio lighting", "soft fill shadows", "warm rim light"
              - Quality cues: "Hollywood CGI render", "Blue Sky Studios quality", "professional animation studio"
              - Example prompts:
                  "Excited 3D CGI girl with wide eyes and big smile sitting at a glowing laptop, cozy bedroom, warm lamp light, depth of field blur, Hollywood animation studio render"
                  "Round-faced 3D cartoon scientist pointing at a floating hologram screen, clean futuristic lab, cool blue volumetric lighting, ultra-detailed professional CGI"
                  "Tiny wide-eyed 3D animation character standing on a giant keyboard looking amazed, cinematic top-down angle, vivid saturated colors, Blue Sky Studios quality render"
              - Keep stock_search_query as normal 3-4 keywords — it is IGNORED in Studio-3D mode
              """,

            "cinematic" => """

              ═══ AI IMAGE STYLE: CINEMATIC PHOTOGRAPHY ═══
              ALL ai_image_prompt fields MUST describe a dramatic, photorealistic cinematic scene.
              Prompts are sent to an AI image generator — write for VISUAL RENDERING, not stock search.

              RULES for ai_image_prompt in Cinematic mode:
              - Describe a real dramatic scene with a strong visual subject and clear composition
              - Subjects: real people in professional settings, dramatic environments, striking architecture
              - Lighting: "dramatic Rembrandt side lighting", "golden hour backlight", "neon-lit city night", "harsh spotlight"
              - Camera language: "shallow depth of field", "anamorphic lens flare", "sharp foreground subject", "soft bokeh"
              - Color: "cinematic teal and orange grade", "cold blue shadows, warm skin tones", "high contrast noir"
              - Quality cues: "RED camera movie still", "award-winning editorial photography", "film grain", "movie still frame"
              - Example prompts:
                  "Focused software engineer at multiple glowing monitors, dramatic side lighting, sharp foreground, soft background bokeh, cinematic teal and orange color grade, RED camera movie still"
                  "Empty futuristic server room with blue neon strip lighting, reflective polished floor, wide anamorphic lens, award-winning editorial photography"
                  "Close-up portrait of a determined professional, dramatic Rembrandt lighting from one side, sharp eyes, shallow depth of field, film grain texture, cinematic movie still"
              - Keep stock_search_query as normal 3-4 keywords — it is IGNORED in Cinematic mode
              """,

            _ => ""
        };

        var diagramInstruction = imageModel.ToLowerInvariant() switch
        {
            "studio-3d" or "pixar-3d" => "Set diagram_type and diagram_code to null for ALL scenes — Studio-3D generates character images instead.",
            "cinematic"                => "Set diagram_type and diagram_code to null for ALL scenes — Cinematic generates photorealistic images instead.",
            _                          => "Assign diagram_type/diagram_code to every Concept, Deep Dive, Mechanics, Mistakes, and Impact scene.\n            All other roles (Hook, Problem, Real Story, Examples, Takeaways, Whats Next, Next Step, CTA) get null for both fields."
        };

        var ctxPrefix = string.IsNullOrWhiteSpace(groundedResearchContext) ? "" : groundedResearchContext + "\n\n";
        return contentPromptTemplateLoader.Load("USER_DEFAULT_TEMPLATE.md")
            .Replace("{{CTX_PREFIX}}", ctxPrefix, StringComparison.Ordinal)
            .Replace("{{CONTINUITY_BLOCK}}", continuityBlock, StringComparison.Ordinal)
            .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
            .Replace("{{SCENES}}", sceneCount.ToString(), StringComparison.Ordinal)
            .Replace("{{SELECTION_HINT}}", selectionHint, StringComparison.Ordinal)
            .Replace("{{TONE_INSTRUCTION}}", BuildToneInstruction(contentTone), StringComparison.Ordinal)
            .Replace("{{DIAGRAM_INSTRUCTION}}", diagramInstruction, StringComparison.Ordinal)
            .Replace("{{LANGUAGE_INSTRUCTION}}", BuildLanguageInstruction(language), StringComparison.Ordinal)
            .Replace("{{IMAGE_STYLE_GUIDANCE}}", imageStyleGuidance, StringComparison.Ordinal);
    }

    // ── Tone instructions ─────────────────────────────────────────────────────

    private static string BuildToneInstruction(string tone) => tone.ToLowerInvariant() switch
    {
        "news" => """
            STYLE: News Reel — real headlines explained simply, fast-paced, high stakes.
            RULES:
            - CONTENT MIX (strict): 60% news facts, 25% explanation, 15% storytelling.
              Facts first, interpretation second, storytelling last.
            - ANNOUNCEMENT DEPTH TARGET (strict):
              70% core announcement details (what was released, model names, capabilities, availability, who can use it),
              20% impact analysis,
              10% future possibilities.
              Do not let "future robotics possibilities" dominate the script.
            - REASONING ORDER (strict): Fact -> Impact -> Possible Future.
              Never jump from fact to assumed use-case.
            - HOOK: Name the exact company, person, date, and action from the research context in the very first sentence.
              Format: "[Named entity] [specific action] on [date/timeframe] — and it changes [concrete thing]."
              Never open with a percentage, a vague claim, or a rhetorical question.
            - SCENE 2 MUST BE "WHAT CHANGED": Contrast old vs new using release facts.
              Required pattern: "Unlike [older approach], [new model/release] focuses on [specific capability]. It enables [real-world action/decision] in [domain]."
              Example style: "Unlike traditional language models, Cosmos 3 focuses on physical reasoning..."
            - SCENE 3 MUST BE "RELEASE DETAILS": Name concrete release artifacts from research.
              Required: include at least one model name/version, open/closed status, and availability channel (for example Hugging Face or official repo) when present in research.
              Required outcome: state who can use it now (researchers, developers, teams).
              Example style: "The release includes open models such as Cosmos-Reason1, giving researchers and developers access..."
            - SCENE 4 SHOULD BE "WHY IT MATTERS NOW": Expand practical impact using the announcement's concrete capabilities.
              Example style: "NVIDIA introduced Cosmos 3 as an open omni-model combining perception, reasoning, and action..."
            - For frontier model-release news (like Cosmos): include these core concepts when present in verified facts:
              1) Open omnimodel significance (why "fully open" + multimodal/action capability matters),
              2) Physical AI loop (perceive -> reason -> plan -> act),
              3) World simulation / world-model training before real-world deployment,
              4) Open ecosystem access (where available: Hugging Face, GitHub, official repos/APIs; and who can use it: researchers/developers).
              Treat these as announcement-depth essentials, not optional future speculation.
            - Every scene must reference something specific from the research: a headline, a number, a named player.
            - Never say "recently" or "lately".
              Use exact dates ONLY when they appear in VerifiedDates from research; otherwise use neutral phrasing like
              "in this announcement" or "in the reported release".
            - Explain WHY the news matters to the viewer's life, job, or money in concrete terms.
            - Future statements must be uncertainty-aware unless explicitly confirmed by sources.
              Prefer: "may", "could", "is likely to", "may eventually".
              Avoid absolute future claims ("will") unless that exact claim is in research.
            - Separate facts from interpretation in wording:
              Preferred pattern: "[Entity] says/believes/announced [fact], which may/could [impact]."
              Avoid ungrounded certainty phrasing like "This means ..." unless the following claim is explicitly supported in research.
            - Dates must come only from research context or article metadata. Never invent dates.
            - Availability/platform claims (GitHub, Hugging Face, official repo, API access) must be stated only if explicitly present in research.
            - Prefer concrete article-aligned terms: "physical reasoning", "real-world decision making", "environment understanding", "action planning".
              Avoid vague synthetic phrasing like "multi-situation responses".
            - Forbidden: generic statements that could apply to any year ("AI is advancing rapidly").
            - Forbidden in news scenes: broad analogies ("Swiss Army knife"), "Think of it as...", toy-box metaphors, textbook definitions, and timeless explainer language.
            - Structure: Hook (the exact headline moment) → Why now → What changed → Who it affects → What comes next → CTA.
            - Tone: urgent, informed, like a smart friend texting you "did you see this?!"
            - Word count per scene: LOWER end only — news reels are punchy, not lectures.
            """,

        "eli5" => """
            STYLE: ELI5 — Explain Like I'm 5.
            Write as if explaining to a curious, smart 10-year-old who has never heard of this topic.
            RULES:
            - Use ONLY everyday words. If a technical word is unavoidable, immediately explain it with a toy/food/game analogy.
            - Maximum sentence length: 10 words. Break longer thoughts into two sentences.
            - Every abstract idea must have a physical, touchable analogy. ("It's like a recipe for a computer.")
            - No statistics unless expressed as a simple fraction or everyday comparison ("9 out of 10", "as heavy as a car").
            - Tone: warm, encouraging, wonder-driven. The viewer should feel smart, not confused.
            - Cut any word a 10-year-old would need to look up. Replace it with something simpler.
            - Word count per scene: aim for the LOWER end of the range. Short = clear.
            """,

        "feynman" => """
            STYLE: Feynman Technique — teach by stripping to first principles.
            Named after Richard Feynman: if you cannot explain it simply, you do not understand it yet.
            RULES:
            - Open each scene with the single core idea in ONE plain sentence. No preamble.
            - Build only from things the viewer already knows. No assumed knowledge.
            - Before using any term, explain what it actually does, not what it is called.
            - Actively surface the confusing part: "Here is where most people get lost..."
            - Use the simplest possible analogy — physical, everyday, unavoidable.
            - After the explanation, test it: restate the idea in even simpler words as a payoff.
            - Forbidden: definitions that use the defined word, circular reasoning, "basically", "essentially".
            - Word count per scene: keep tight. Feynman's power is compression — say more with less.
            """,

        "funny" => """
            STYLE: Entertaining and funny — hooks like a meme, teaches like a friend.
            RULES:
            - Open every scene with something unexpected or absurd.
            - Use pop culture references, relatable fails, and self-aware humour.
            - One deliberate joke or punchline per scene (setup → twist).
            - Keep the learning real — funny delivery, serious insight.
            - Avoid dad jokes, forced enthusiasm, or "LOL" energy. Dry wit > loud comedy.
            """,

        "motivational" => """
            STYLE: Motivational — creates urgency, drives action.
            RULES:
            - Every scene should make the viewer feel the cost of NOT acting.
            - Use second-person "you" directly. Make it personal.
            - Pair every problem with a concrete solution the viewer can take TODAY.
            - End each scene with forward momentum — never just information, always a push.
            """,

        "storytelling" => """
            STYLE: Narrative storytelling — the viewer lives it, not just learns it.
            RULES:
            - Lead with character and conflict, not explanation.
            - Use scene-setting sensory details: place, time, what the character sees/feels.
            - The concept is revealed through what happens to the character, not stated directly.
            - Payoff: the insight lands as a natural conclusion to the story, not a lecture.
            """,

        "youtube" => """
            STYLE: Viral YouTube creator — high-retention, energetic, question-driven.
            Write as an elite tech YouTuber targeting developers, AI enthusiasts, and startup founders.

            ═══ LIST-TOPIC RULE (CRITICAL — OVERRIDES SCENE COUNT HINT) ═══
            If the topic is a "Top N", "Best N", or "N tools/apps/reasons" format:
            - Extract the number N from the topic title. "Top 5" → N=5, "Top 3" → N=3, "Top 7" → N=7.
            - IGNORE the scene count hint. Generate EXACTLY N+2 scenes total:
                Scene 1    : Hook
                Scenes 2–N+1 : one Concept scene per real tool (N scenes)
                Scene N+2  : CTA
              Example: "Top 5 AI Tools" → 7 scenes (Hook + 5 Concepts + CTA).
            - Identify exactly N real, specific, currently popular products/tools/companies by their actual names.
            - NEVER use placeholder names like "Tool 1" or generic descriptions. Use the REAL product name every time.
            - Each Concept scene covers exactly one real tool. Open with its list number and real name:
                "Number one is GitHub Copilot.", "Number two is Cursor AI.", "Number three is Devin AI." — adapt to the actual list.
            - For each real tool cover: real name, who made it, one killer feature, what developer task it automates, and one concrete real-world example.
            - For AI developer tools, pick from: GitHub Copilot, Cursor AI, Devin AI, Replit Agent, Claude (Anthropic),
                ChatGPT + Codex (OpenAI), Amazon CodeWhisperer, Tabnine, Codeium, Gemini Code Assist, Aider, Continue.dev, Sweep AI.
                Pick the N most relevant and impactful for the specific topic year and context.
            - Include one real stat or fact per tool (launch date, company, pricing tier, or a documented use case).
            - NEVER invent tool features. Only state what these tools actually do as of your knowledge.

            ═══ VIDEO LENGTH TARGET: 3–4 MINUTES ═══
            Target total narration: 450–550 words across all scenes (130 words/min pace = 3.5–4 min video).
            - Hook scene: 30–40 words — punchy, not padded.
            - Each Concept (tool) scene: 80–110 words — tool name, killer feature, real example, one fact.
            - CTA scene: 20–30 words.
            - Never pad with filler. If a scene runs short, add one more specific real fact about the tool.

            ═══ GENERAL RULES ═══
            - Hook scene: Name one REAL tool from the list in the first sentence. Bold, specific, no percentages.
              Format options: "[$Tool] just [specific action]. Nobody is talking about this yet."
              OR "[Real company] built something inside [$Tool] that [concrete effect on viewer's workflow]."
              OR "[$Tool] does [specific thing] that [named alternative] cannot. Here is the gap."
              FORBIDDEN: any percentage opener, "Did you know", "Have you ever", vague claims.
            - Every scene must answer "why does this matter to ME right now?" — not just explain a concept.
            - Use second-person "you" throughout. Make it personal and urgent.
            - Alternate short punchy lines (4-7 words) with mid-length payoff lines (10-15 words).
            - Inject pattern interrupts every 30-40 words: a surprising reversal, a shocking number, or a "but here is the thing" moment.
            - Forbidden: "In today's video we will cover", "Let's get started", "Without further ado", "At the end of the day".
            - CTA scene: reference the specific topic and create FOMO around the full list.
            - Tone: smart, energetic, slightly dramatic — like a friend who just discovered something that changes everything.
            - viral_hook: first line the creator says on camera — tool-specific, provocative, scroll-stopping. Name one real tool.
            - thumbnail_text: 3-5 all-caps words that stop scrolling ("AI STOLE MY JOB", "5 TOOLS. ZERO CODE.").
            - youtube_shorts_description: one shocking sentence naming a real tool, making viewers swipe up for the full video.
            """,

        "mentor" => """
            STYLE: World-class mentor teaching — Kurzgesagt depth + Feynman clarity + real project grounding.
            Teach the topic like a senior engineer mentoring a future senior engineer.

            ═══ SCENE MAPPING (follow this exact order for 12+ scene mentor videos) ═══
            Scene 1  → Hook         : One shocking truth or surprising fact that makes the viewer feel they MUST know this.
            Scene 2  → Problem       : What breaks without this knowledge. Real cost. Specific named failure.
            Scene 3  → Concept       : Simple Explanation — ELI5 in one scene. No jargon. Plain English only.
            Scene 4  → Analogy       : Physical everyday analogy ONLY. Format: "Think of [concept] like [everyday thing]."
            Scene 5  → Deep Dive     : Why This Concept Exists — the problem it was invented to solve. Historical or architectural context.
            Scene 6  → Concept       : Core Fundamentals — break into the 3-4 building blocks. Name each. Explain each in one sentence.
            Scene 7  → Mechanics     : Internal Working — what happens behind the scenes. Data flow. Execution order.
            Scene 8  → Deep Dive     : Architecture Perspective — how senior engineers actually think about this. Scalability, security, maintainability trade-offs.
            Scene 9  → Examples      : Real Project Example — name the company, system, or open-source project. Specific details only.
            Scene 10 → Mistakes      : Beginner Mistakes — "Most people think X. But actually Y." Two specific named mistakes with their fix.
            Scene 11 → What's Next   : Advanced Concepts — what comes after mastering this. Name the next 2-3 topics on the roadmap.
            Scene 12 → Takeaways     : Best Practices + Learning Roadmap in 3 numbered action verbs. What to learn before and after.
            Scene 13 → CTA           : One punchy follow prompt. Reference the specific topic.

            ═══ MANDATORY RULES ═══
            - Every abstract idea must be followed immediately by a physical analogy or named real example.
            - No scene may end without telling the viewer WHY that scene matters to THEM.
            - Forbidden: "In today's world", "Have you ever wondered", "It is important to note", "In conclusion".
            - Alternate short sentences (4-7 words) with medium sentences (8-15 words) in every scene.
            - Pass the "smart 12-year-old" test in scenes 3 and 4. Graduate to senior-engineer language in scenes 7-8.
            - Diagrams: Concept → architecture. Analogy → infographic-vs. Deep Dive / Workflow → architecture. Mechanics → architecture. Mistakes → infographic-vs. Impact → infographic-steps.
            - analogy_description: mandatory. 2-3 lines. Physical everyday analogy summarising the WHOLE topic.
            """,

        _ => """
            STYLE: Educational — clear, depth-first, step-by-step with ELI5 clarity.
            RULES:
            - MUST include an Analogy scene. Pick the domain that BEST mirrors the topic's core mechanism:
              pipelines/routing → postal system or traffic lights; learning/feedback → sports practice or teaching a child;
              search/retrieval → library card catalogue; security → house keys or passport control;
              AI agents → detective piecing together clues; APIs → power sockets or a universal remote;
              DEFAULT → school or weather. NEVER use restaurant, waiter, or food ordering unless the topic is food service.
            - State the idea simply → give the best-fit analogy → give a real-world example → connect to what they know.
            - Every sentence must pass the "smart 12-year-old" test: if they'd be lost, simplify it.
            - Use specific real-world examples — name the company, tool, or person.
            - Build concepts in order — each scene assumes the previous one landed.
            - analogy_description field: write a 2-3 line analogy that BEST fits the topic mechanism (not food/restaurant).
            """
    };

    // ── Language instructions ─────────────────────────────────────────────────

    private static string BuildLanguageInstruction(string language) => language.ToLowerInvariant() switch
    {
        "mixed-english-telugu" =>
            """
            LANGUAGE: Mixed Telugu + English (Tenglish — popular Telugu Reels style)
            STRICT RULES:
            1. Write Telugu words in Telugu script only. NEVER romanise Telugu.
            2. Keep technical terms, app names, brand names in English (AI, data, algorithm, phone, app).
            3. Do NOT use Hindi words. Telugu only: లేదు (not నహీ), అవును (not హాఁ), చాలా (not బహుత్).
            4. Natural Telugu grammar. Short sentences — max 12 words each.
            Write ALL fields (narration, viral_hook, instagram_caption, hashtags) in Tenglish.
            """,

        "telugu" => "LANGUAGE: Telugu — write ALL text fields in Telugu script only.",
        "hindi"  => "LANGUAGE: Hindi — write ALL text fields in Devanagari script.",
        "tamil"  => "LANGUAGE: Tamil — write ALL text fields in Tamil script.",
        _        => $"LANGUAGE: {language} — write ALL text fields in {language}."
    };

    /// <summary>
    /// Extracts numbered step labels from a KEY DATA section in the research context.
    /// Matches lines like "• 1. User Query" or "- Step 1: User Query".
    /// Returns the list of step labels (without the leading number/bullet).
    /// </summary>
    private static string BuildNewsFactGroundingContext(string topic, string? researchContext, VerifiedResearchPayload? verifiedPayload)
    {
        if (verifiedPayload is null && string.IsNullOrWhiteSpace(researchContext))
            return string.Empty;

        var lines = (researchContext ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 20)
            .Take(24)
            .ToList();

        var keyFacts = lines
            .Where(l =>
                l.Contains("released", StringComparison.OrdinalIgnoreCase)
                || l.Contains("launched", StringComparison.OrdinalIgnoreCase)
                || l.Contains("announced", StringComparison.OrdinalIgnoreCase)
                || Regex.IsMatch(l, @"\b\d+(\.\d+)?\s?(b|m|million|billion|%)\b", RegexOptions.IgnoreCase))
            .Take(8)
            .ToList();

        if (keyFacts.Count == 0) keyFacts = lines.Take(8).ToList();

        var entityRegex = new Regex(@"\b([A-Z][a-zA-Z0-9]+(?:[- ][A-Z0-9][a-zA-Z0-9]+)*)\b", RegexOptions.Compiled);
        var entities = lines
            .SelectMany(l => entityRegex.Matches(l).Select(m => m.Value.Trim()))
            .Where(e => e.Length > 2)
            .Where(e => !new[] { "The", "This", "That", "And", "For", "With", "From", "News" }.Contains(e, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        var dateRegex = new Regex(@"\b(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\s+\d{1,2},?\s+\d{4}\b|\b\d{4}-\d{2}-\d{2}\b", RegexOptions.IgnoreCase);
        var verifiedDates = lines
            .SelectMany(l => dateRegex.Matches(l).Select(m => m.Value.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();

        var quoteRegex = new Regex("\"([^\"]{12,220})\"", RegexOptions.Compiled);
        var verifiedQuotes = lines
            .SelectMany(l => quoteRegex.Matches(l).Select(m => m.Groups[1].Value.Trim()))
            .Where(q => q.Length > 12)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        var payload = verifiedPayload ?? new VerifiedResearchPayload(
            VerifiedFacts: keyFacts,
            VerifiedEntities: entities,
            VerifiedDates: verifiedDates,
            VerifiedQuotes: verifiedQuotes);
        var verifiedJson = JsonSerializer.Serialize(new
        {
            Topic = topic,
            payload.VerifiedFacts,
            payload.VerifiedEntities,
            payload.VerifiedDates,
            payload.VerifiedQuotes
        }, new JsonSerializerOptions { WriteIndented = true });

        var sb = new StringBuilder();
        sb.AppendLine("VERIFIED RESEARCH PAYLOAD (MANDATORY):");
        sb.AppendLine("Use ONLY these verified fields when writing news scenes.");
        sb.AppendLine("Never invent dates, repositories, or statistics.");
        sb.AppendLine("If something is missing from this payload, do not claim it.");
        sb.AppendLine();
        sb.AppendLine(verifiedJson);
        sb.AppendLine();
        sb.AppendLine("STRICT USAGE RULES:");
        sb.AppendLine("- Every scene must reference at least one VerifiedFact or VerifiedEntity.");
        sb.AppendLine("- Dates can be used only if present in VerifiedDates.");
        sb.AppendLine("- Quotes can be used only if present in VerifiedQuotes.");
        sb.AppendLine("- Avoid generic explanations that could apply to any AI topic.");
        sb.AppendLine("- Mention concrete release details: model names, versions, organizations, dates when present.");
        return sb.ToString();
    }

    private static List<string> ExtractKeyDataSteps(string? context)
    {
        var steps = new List<string>();
        if (string.IsNullOrWhiteSpace(context)) return steps;

        // Find the KEY DATA block
        var keyDataIdx = context.IndexOf("KEY DATA:", StringComparison.OrdinalIgnoreCase);
        if (keyDataIdx < 0) return steps;

        var block = context[keyDataIdx..];
        // Stop at the next major section heading (all-caps word followed by colon or newline)
        var nextSection = System.Text.RegularExpressions.Regex.Match(block[10..], @"\n[A-Z]{3,}[^a-z]*:");
        if (nextSection.Success)
            block = block[..(nextSection.Index + 10)];

        // Match lines like "• 1. Label", "• 1: Label", "- Step 1: Label", "1. Label", "1) Label"
        var matches = System.Text.RegularExpressions.Regex.Matches(
            block,
            @"(?:^|\n)\s*[•\-*]?\s*(?:Step\s*)?\d+[.:)]\s*(.+)",
            System.Text.RegularExpressions.RegexOptions.Multiline);

        foreach (System.Text.RegularExpressions.Match m in matches)
        {
            var label = m.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(label))
                steps.Add(label);
        }

        return steps;
    }

    // ── JSON deserialisation options ──────────────────────────────────────────

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static ContentResponse NormalizeYouTubeMetadata(ContentResponse response, string topic)
    {
        response.ThumbnailText = NormalizeThumbnailText(response.ThumbnailText, topic);
        response.Hashtags = NormalizeTargetHashtags(response.Hashtags, topic);

        if (response.TitleOptions is null || response.TitleOptions.Count == 0)
        {
            var cleanTopic = string.IsNullOrWhiteSpace(topic) ? "This Topic" : ToTitleCase(topic.Trim());
            response.TitleOptions =
            [
                $"{cleanTopic}: What It Means And Why It Matters",
                $"Is {cleanTopic} The Next Big AI Shift?",
                $"{cleanTopic} Explained With Real Examples"
            ];
        }

        if (string.IsNullOrWhiteSpace(response.PinnedCommentPrompt))
        {
            var cleanTopic = string.IsNullOrWhiteSpace(topic) ? "this idea" : topic.Trim();
            response.PinnedCommentPrompt = $"Would you use {cleanTopic} to replace creative work, or only to assist it? Tell me why.";
        }

        if (response.YouTubeChapters is null || response.YouTubeChapters.Count == 0)
        {
            response.YouTubeChapters = BuildChaptersFromScenes(response.SceneBreakdown);
        }

        return response;
    }

    private static string NormalizeThumbnailText(string? thumbnailText, string topic)
    {
        var words = (thumbnailText ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Take(3)
            .Select(w => w.ToUpperInvariant())
            .ToList();

        if (words.Count == 3)
            return string.Join(' ', words);

        var topicWords = (topic ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 2)
            .Select(w => w.ToUpperInvariant())
            .Take(2)
            .ToList();

        while (topicWords.Count < 2)
            topicWords.Add(topicWords.Count == 0 ? "AI" : "EXPLAINED");

        return string.Join(' ', topicWords.Append("NOW").Take(3));
    }

    private static List<string> NormalizeTargetHashtags(List<string>? hashtags, string topic)
    {
        var banned = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "viral", "trending", "fyp", "content", "post", "video", "like", "follow", "share"
        };

        var cleaned = (hashtags ?? [])
            .Select(tag => tag.Trim().TrimStart('#').ToLowerInvariant())
            .Select(tag => new string(tag.Where(char.IsLetterOrDigit).ToArray()))
            .Where(tag => tag.Length is > 1 and <= 25 && !banned.Contains(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();

        foreach (var fallback in BuildFallbackHashtags(topic))
        {
            if (cleaned.Count >= 3)
                break;

            if (!cleaned.Contains(fallback, StringComparer.OrdinalIgnoreCase))
                cleaned.Add(fallback);
        }

        return cleaned.Take(5).ToList();
    }

    private static IEnumerable<string> BuildFallbackHashtags(string topic)
    {
        var topicWords = (topic ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant())
            .Where(w => w.Length > 2)
            .Take(3)
            .ToList();

        if (topicWords.Count > 0)
            yield return string.Concat(topicWords);

        foreach (var word in topicWords)
            yield return word;

        yield return "aitutorial";
        yield return "explained";
    }

    private static List<string> BuildChaptersFromScenes(IReadOnlyList<Scene> scenes)
    {
        if (scenes.Count == 0)
            return ["00:00 - Introduction"];

        var chapters = new List<string>(scenes.Count);
        var elapsedSeconds = 0;

        foreach (var scene in scenes.OrderBy(s => s.SceneNumber))
        {
            var label = string.IsNullOrWhiteSpace(scene.Role) ? $"Scene {scene.SceneNumber}" : scene.Role.Trim();
            chapters.Add($"{FormatChapterTime(elapsedSeconds)} - {label}");
            elapsedSeconds += ParseDurationSeconds(scene.Duration);
        }

        return chapters;
    }

    private static int ParseDurationSeconds(string? duration)
    {
        if (string.IsNullOrWhiteSpace(duration))
            return 15;

        var match = System.Text.RegularExpressions.Regex.Match(duration, @"\d+");
        return match.Success && int.TryParse(match.Value, out var seconds) && seconds > 0
            ? seconds
            : 15;
    }

    private static string FormatChapterTime(int totalSeconds)
    {
        var minutes = Math.Max(0, totalSeconds) / 60;
        var seconds = Math.Max(0, totalSeconds) % 60;
        return $"{minutes:00}:{seconds:00}";
    }

    private static string ToTitleCase(string value)
    {
        return string.Join(' ', value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Length == 0
                ? word
                : char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()));
    }

    // ── Continuity helpers ────────────────────────────────────────────────────

    /// <summary>
    /// Builds the compact continuity block that is injected at the top of the user
    /// message. Empty when there is no prior context (first-run generation).
    /// Capped at ~200 chars total so it never meaningfully increases token cost.
    /// </summary>
    private static string BuildContinuityBlock(SceneContinuityContext? ctx)
    {
        if (ctx is null || ctx.IsEmpty) return string.Empty;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("═══ SCRIPT CONTINUITY (read before writing any scene) ═══");

        if (!string.IsNullOrWhiteSpace(ctx.PreviousSceneSummary))
            sb.AppendLine($"Previous scene ended with: \"{ctx.PreviousSceneSummary}\"");

        if (ctx.UsedMetaphors.Count > 0)
            sb.AppendLine($"Metaphors ALREADY USED — do NOT repeat: {string.Join(", ", ctx.UsedMetaphors.Take(6).Select(m => $"\"{m}\""))}");

        if (ctx.UsedOpenings.Count > 0)
            sb.AppendLine($"Sentence-opening words ALREADY USED — do NOT start any sentence with: {string.Join(", ", ctx.UsedOpenings.Distinct().Take(12).Select(o => $"\"{o}\""))}");

        sb.AppendLine("════════════════════════════════════════════════════════");
        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>
    /// Extracts a <see cref="SceneContinuityContext"/> from an already-generated
    /// <see cref="ContentResponse"/>. Called by the controller before re-generation
    /// passes (e.g. regenerate-image) so the continuity data stays accurate.
    /// </summary>
    public static SceneContinuityContext ExtractContinuityContext(ContentResponse content)
    {
        var scenes = content.SceneBreakdown;
        if (scenes.Count == 0) return SceneContinuityContext.Empty;

        // Previous scene summary: last scene's narration trimmed to ≤ 20 words
        var lastNarration = scenes[^1].Narration ?? string.Empty;
        var summaryWords  = lastNarration.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var prevSummary   = summaryWords.Length <= 20
            ? lastNarration
            : string.Join(' ', summaryWords[^20..]);

        // Collect all metaphors: look for "like a/an" and "like [noun]" patterns
        var metaphorRx = new System.Text.RegularExpressions.Regex(
            @"like\s+(?:a|an|the)?\s*[\w\s]{3,25}",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        var metaphors = scenes
            .SelectMany(s => metaphorRx.Matches(s.Narration ?? string.Empty)
                .Select(m => m.Value.Trim().ToLowerInvariant()))
            .Distinct()
            .Take(8)
            .ToList();

        // Collect all sentence-opening words across every scene
        var sentenceRx = new System.Text.RegularExpressions.Regex(
            @"(?:^|[.!?]\s+)([A-Z][a-z]+)",
            System.Text.RegularExpressions.RegexOptions.Multiline);

        var openings = scenes
            .SelectMany(s => sentenceRx.Matches(s.Narration ?? string.Empty)
                .Select(m => m.Groups[1].Value.ToLowerInvariant()))
            .GroupBy(w => w)
            .Where(g => g.Count() > 1)          // only flag words used more than once
            .Select(g => g.Key)
            .Take(15)
            .ToList();

        return new SceneContinuityContext(prevSummary, metaphors, openings);
    }


    // ── Generic single-turn completion ────────────────────────────────────────

    /// <summary>
    /// Generates a plain-text educational explanation of a topic.
    /// Returns readable prose (with markdown headings) — no JSON, no scene structure.
    /// Used by the Content Only two-step flow: Step 1 shows this for user review,
    /// Step 2 passes it as context into GenerateAsync to build the scene breakdown.
    /// </summary>
    public async Task<string> GenerateRawContentAsync(
        string topic,
        string contentTone       = "educational",
        string language          = "english",
        string? researchContext  = null,
        int sceneCount           = 0,
        int targetDurationSecs   = 0,
        string videoMode         = "short")
    {
        // ── Derive narration word budget ──────────────────────────────────────
        // TTS pace is ~130 wpm. Each scene averages ~50 words.
        int targetWords;
        if (targetDurationSecs > 0)
            targetWords = (int)(targetDurationSecs / 60.0 * 130);
        else if (sceneCount > 0)
            targetWords = sceneCount * 50;
        else
            targetWords = videoMode.Equals("short", StringComparison.OrdinalIgnoreCase) ? 200 : 450;

        var wordMin = Math.Max(80, (int)(targetWords * 0.85));
        var wordMax = (int)(targetWords * 1.15);

        // Tone-level depth label injected into the prompt
        var depthLabel = contentTone.ToLowerInvariant() switch
        {
            "news"         => "punchy and fact-dense — every sentence must cite a specific detail",
            "eli5"         => "simple and concrete — every abstract idea needs a physical analogy",
            "feynman"      => "first-principles — strip to the core mechanism, no assumed knowledge",
            "motivational" => "urgency-driven — every paragraph must push the reader toward action",
            "mentor"       => "deep and structured — cover fundamentals, architecture, trade-offs, and roadmap",
            "youtube"      => "energetic and specific — name real tools and real numbers in every section",
            _              => "clear and well-structured — cover what it is, why it matters, how it works, real examples"
        };

        var scenesLine = sceneCount > 0
            ? $"SCENES PLANNED: {sceneCount} — cover exactly {sceneCount} distinct ideas, one concept per planned scene."
            : "SCENES: TBD — cover all ideas needed for this topic without padding.";

        var durationLine = targetDurationSecs > 0
            ? $"TARGET DURATION: {targetDurationSecs}s ({targetDurationSecs / 60.0:F1} min) → ~{targetWords} narration words at 130 wpm TTS pace."
            : videoMode.Equals("short", StringComparison.OrdinalIgnoreCase)
                ? "TARGET DURATION: short-form (≤60s Reel/Short) → keep the explanation tight and punchy."
                : "TARGET DURATION: long-form (3–5 min YouTube) → go deep, add examples and trade-offs.";

        var systemPrompt = $"""
            You are an expert educator writing content that will become a video script narration.
            The content you write is Step 1: a human-readable explanation reviewed before scene generation.
            It must be calibrated exactly for the video format — too long wastes the viewer's time, too short loses depth.

            RULES:
            - Plain readable prose with ## section headings
            - Depth style: {depthLabel}
            - Be specific — use real names, real numbers, concrete examples
            - Tone: smart friend explaining, never a textbook
            - No JSON, no scene numbers, no structured fields — just well-written prose
            - WORD COUNT: {wordMin}–{wordMax} words total. Do NOT exceed this. Count carefully.
            - If research context is provided, use it to ground every fact and example
            """;

        var researchSection = !string.IsNullOrWhiteSpace(researchContext)
            ? $"\n\nRESEARCH CONTEXT (use to ground your explanation with real facts):\n{researchContext[..Math.Min(researchContext.Length, 2000)]}"
            : string.Empty;

        var userPrompt =
            $"Topic: {topic}\n" +
            $"Tone: {contentTone}\n" +
            $"Language: {language}\n" +
            $"{durationLine}\n" +
            $"{scenesLine}" +
            $"{researchSection}\n\n" +
            $"Write the educational explanation now. Stay within the word budget.";

        return await CompleteAsync(systemPrompt, userPrompt, maxTokens: Math.Max(800, wordMax * 2));
    }

    /// <summary>
    /// Multi-turn chat that lets the user refine raw educational content conversationally.
    /// Sends the full chat history so the AI has complete context for each reply.
    /// The AI's reply IS the response — it may rewrite the content, answer a question,
    /// or do both, depending on the user's instruction.
    /// </summary>
    public async Task<string> ChatRefineAsync(
        string topic,
        string currentContent,
        List<Models.ChatTurn> history,
        string userMessage)
    {
        var model  = config["OpenAI:TextModel"] ?? "gpt-4o-mini";

        var systemPromptTemplate = contentPromptTemplateLoader.Load("CHAT_REFINE_SYSTEM_PROMPT.md");
        var systemPrompt = systemPromptTemplate
            .Replace("{{TOPIC}}", topic, StringComparison.Ordinal)
            .Replace("{{CURRENT_CONTENT}}", currentContent, StringComparison.Ordinal);

        // Build the full messages array: system + history + new user message
        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        foreach (var turn in history)
            messages.Add(new { role = turn.Role, content = turn.Content });

        messages.Add(new { role = "user", content = userMessage });

        return await contentModelClient.CompleteChatAsync(model, 1500, messages);
    }

    /// <summary>
    /// Generic single-turn GPT completion used by pipeline stages needing a focused LLM call.
    /// </summary>
    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens = 500)
    {
        var model  = config["OpenAI:TextModel"] ?? "gpt-4o-mini";

        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt },
            new { role = "user", content = userPrompt },
        };
        return await contentModelClient.CompleteChatAsync(model, maxTokens, messages);
    }

    // ── Main generation method ────────────────────────────────────────────────

    public async Task<ContentResponse> GenerateAsync(
        string topic,
        int sceneCount = 0,
        string contentTone = "educational",
        string language = "english",
        string? researchContext = null,
        VerifiedResearchPayload? verifiedPayload = null,
        string imageModel = "unsplash",
        int targetDurationSecs = 180,
        SceneContinuityContext? continuity = null)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var model     = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var maxTokens = config.GetValue<int>("OpenAI:MaxTokens", 8192);

        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.StartsWith("__set_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("OpenAI API key is empty or invalid. Set OpenAI:ApiKey.");

        var userMessage = BuildUserMessage(topic, sceneCount, contentTone, language, researchContext, verifiedPayload, imageModel, targetDurationSecs, continuity);

        var messages = new List<object>
        {
            new { role = "system", content = GetGenerateSystemPrompt() },
            new { role = "user", content = userMessage }
        };

        logger.LogInformation(
            """
            ══════════════════════════════════════════════
            [GenerateAsync] PROMPT SENT TO GPT
            Topic        : {Topic}
            ContentTone  : {Tone}
            SceneCount   : {Scenes} ({PlannerMode})
            TargetDuration: {Duration}s
            Language     : {Language}
            ImageModel   : {ImageModel}
            HasContext   : {HasContext}
            ── USER MESSAGE ──────────────────────────────
            {UserMessage}
            ══════════════════════════════════════════════
            """,
            topic, contentTone,
            sceneCount, sceneCount == 0 ? "planner-driven" : "fixed",
            targetDurationSecs, language, imageModel,
            !string.IsNullOrWhiteSpace(researchContext),
            userMessage);

        var text = await contentModelClient.CompleteChatAsync(
            model,
            maxTokens,
            messages,
            responseFormat: new { type = "json_object" });

        logger.LogInformation(
            """
            ══════════════════════════════════════════════
            [GenerateAsync] RAW GPT RESPONSE
            {RawText}
            ══════════════════════════════════════════════
            """,
            text);

        var result = JsonSerializer.Deserialize<ContentResponse>(text, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize content response.");

        return NormalizeYouTubeMetadata(result, topic);
    }
}





