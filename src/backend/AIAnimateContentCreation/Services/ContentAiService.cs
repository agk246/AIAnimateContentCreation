using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using AIAnimateContentCreation.Models;

namespace AIAnimateContentCreation.Services;

public class ContentAiService(IHttpClientFactory httpClientFactory, IConfiguration config, ILogger<ContentAiService> logger)
{
    // ── System prompt: role toolbox + rules. No hardcoded scene count. ─────────
    private const string SystemPrompt = """
        You are a world-class educational scriptwriter (Kurzgesagt / Veritasium style).
        Given a topic, tone, and scene count — pick the best scene roles and write a tight, surprising script.

        ═══ NARRATION RULES ═══
        - Tone: smart friend over coffee, NOT a textbook or lecture
        - Sentence rhythm: alternate short (4-7 words) and medium (8-15 words)
        - Active voice only: "AI finds patterns" not "Patterns are found by AI"
        - FORBIDDEN words/phrases: "In today's world", "Have you ever wondered", "It is important to note", "In conclusion", "Dive into"
        - No rhetorical questions — TTS reads them flat
        - TTS-safe only: no symbols (#, &, %), no abbreviations (e.g., i.e.), no numbers as digits in narration
        - Do NOT start consecutive sentences with the same word
        - Every sentence must earn its place — cut filler ruthlessly

        ═══ KNOWLEDGE COMPRESSION (most important rule) ═══
        Every scene must teach EXACTLY ONE core idea.
        - State the idea in the first sentence. Every other sentence in the scene exists ONLY to prove, illustrate, or anchor that one idea.
        - If you find yourself writing about a second idea — STOP. Move it to its own scene or cut it.
        - ONE idea per scene = faster retention, higher clarity, stronger virality.
        - Test: cover the narration and ask "what is the single thing the viewer should remember from this scene?". If the answer is two things, rewrite.

        ═══ SCENE ROLE TOOLBOX ═══
        Choose from these roles to build the script. Each role has a purpose and target word count.

        Hook        – Opening that stops the scroll. 25-30 words. ALWAYS scene 1. No questions.

                      STEP 1 — EXTRACT: Before writing, pull ONE surprising, specific, concrete fact
                      about THIS exact topic. That fact becomes the hook's foundation.
                      Never write a generic template — the hook must be about THIS topic only.

                      STEP 2 — PICK the format whose structure makes THAT fact most visceral:

                        A) Authority reversal    – "Senior [real role] at [real company] never [common habit]. They do [specific thing] instead. One decision. Massive difference."
                        B) Named moment          – "[Real month + year], [named company/person] [specific action]. It quietly changed [concrete thing] forever."
                        C) Invisible daily cost  – "Every [person] who skips [specific part of topic] bleeds [concrete measurable loss]. Every single day."
                        D) Counterintuitive law  – "The [faster/more/bigger] you [common action related to topic], the [opposite of expected result]. Here is the mechanism."
                        E) Insider rule          – "[Topic] has one rule every expert follows silently. Nobody writes it down. You are about to learn it."
                        F) Named failure         – "The reason [real named product, company, or feature] [failed/broke/pivoted] was one decision inside [topic]. Here it is."
                        G) Junior vs senior gap  – "A junior [role] [does X with topic]. A senior [role] does [specific opposite]. The gap is exactly one concept."
                        H) Direct YOU accusation – "You have been using [specific named part of topic] the wrong way. Not slightly wrong. The opposite of right."
                        I) Surprising comparison – "[Topic] works exactly like [unexpected everyday physical thing]. Once you see it, you cannot unsee it."
                        J) Time-stamped shift    – "As of [specific recent period], [named thing about topic] no longer works the way everyone assumes. Here is what changed."

                      STEP 3 — RULES:
                      - Replace ALL placeholders with REAL names: actual companies, products, roles, dates.
                      - First sentence must force a scroll-stop before the second sentence lands.
                      - No rhetorical questions. No percentages. No vague generalities.
                      - FORBIDDEN openers (hard ban): "Ninety percent", "Eighty percent", any "X percent of people",
                        "Most people", "Did you know", "Have you ever", "In today's world",
                        "You won't believe", "This is why", "Here is why", "Let me tell you",
                        "Today we", "In this video", "Welcome back".

        Problem     – Why this matters RIGHT NOW. Real cost of not knowing. Use specific numbers.
                      50-60 words.

        Real Story  – Fictional but realistic character. Named. Specific struggle.
                      "Meet Sara. She spent eighteen months doing this the hard way."
                      70-80 words.

        Concept     – Explain-Show-Connect: one clear idea → micro-example → link to what they know.
                      65-80 words. Can appear TWICE for complex topics (Concept A then Concept B).

        Analogy     – Physical everyday analogy ONLY. Pick the domain that BEST mirrors the topic's core mechanism:
                      - Routing / orchestration / pipelines  → traffic lights, postal system, airport check-in
                      - Learning / training / feedback loops → teaching a child, sports practice, learning to ride a bike
                      - Search / retrieval / indexing        → library card catalogue, Google Maps navigation
                      - Security / authentication            → house keys, passport control, a bouncer at a club
                      - Caching / memory                    → sticky notes on a desk, a chef's mise en place
                      - Parallel processing / concurrency   → kitchen with multiple chefs, construction crew
                      - Data transformation / pipelines     → factory assembly line, water filtration plant
                      - AI agents / decision-making         → a detective piecing together clues, a doctor diagnosing
                      - APIs / interfaces                   → electrical power sockets, a universal TV remote
                      - Databases / storage                 → a filing cabinet, a warehouse inventory system
                      - Machine learning / pattern matching → teaching a child to recognise dogs by showing photos
                      - Queues / message brokers            → a ticket queue at a theme park, a post office counter
                      - DEFAULT (no strong match)           → use school or weather — NEVER use restaurant/cooking/food as default

                      STRICT RULES:
                      - NEVER pick restaurant, waiter, or food ordering as the analogy unless the topic IS food service.
                      - Pick the domain from the list above that shares the SAME structural mechanism as the topic.
                      - NEVER explain a concept with another concept. Compare two physical things side by side.
                      - REQUIRED for ALL study/educational/eli5/feynman topics — no exceptions.
                      Format: "Think of [concept] like [everyday thing]. Just as [everyday action], [concept action]."
                      65-80 words.

        Deep Dive   – Unpack the "why behind the why". One layer deeper than the surface story.
                      Surface the hidden mechanism, incentive, or data most coverage misses.
                      65-80 words.

        Mechanics
                      Concrete actions, zero vague abstractions.
                      50-60 words.

        Mistakes    – Contrast: "Most people think X. But actually Y." Two specific named mistakes.
                      Direct and memorable.
                      50-60 words.

        Examples    – Named real companies, products, or events. Specific details.
                      "Netflix uses this to recommend. Spotify uses it for playlists."
                      50-60 words.

        Impact      – Who is affected and how. Concrete numbers, named groups, real stakes.
                      Not vague ("society is impacted") — specific ("three million warehouse jobs by next year").
                      50-60 words.

        What's Next – What experts, insiders, or data say happens in the next six to eighteen months.
                      Ground predictions in current signals, not speculation.
                      50-60 words.

        Takeaways   – Three numbered points, each starting with an action verb.
                      "Remember three things. One: [action]. Two: [action]. Three: [action]."
                      40-50 words.

        Next Step   – One specific, concrete action the viewer takes TODAY. Not vague advice.
                      25-35 words.

        CTA         – One punchy sentence + one follow prompt. References the exact topic. ALWAYS the last scene.
                      Structure: [topic-specific insight or reward] + [follow prompt in fresh language].
                      15-20 words total. TTS-safe only.
                      Tone-driven style:
                        news         → "The AI race just changed — follow to stay ahead every week."
                        eli5         → "You just got smarter than most adults. Follow for more explained simply."
                        feynman      → "You don't just know this now. You understand it. Follow for more."
                        funny        → "Follow. Or keep explaining AI wrong at dinner parties. Your call."
                        motivational → "The gap between you and your goal got smaller. Follow to close it."
                        storytelling → "Every story has a next chapter. Follow for yours."
                        educational  → "Check the description for a real-world example — then follow for the next one."
                        eli5         → "Check the description for a real-world example that makes this click. Follow for more."
                        feynman      → "The real-world example is in the description. Check it — then follow for deeper."
                      FORBIDDEN: "Like and subscribe", "Hit the bell", "Don't forget to", "Check out my channel",
                                 "Smash that", "In today's video", "Stay tuned", any generic filler phrase.
                      diagram_type: null. diagram_code: null. company_domain: null. ALWAYS.

        ═══ ROLE SELECTION BY SCENE COUNT ═══
        Select roles that serve THIS specific topic and tone. Hook first, CTA last. Fill the middle intelligently.

        3-4 scenes  → Hook → [1-2 highest-impact roles] → CTA
        5-6 scenes  → Hook → Problem → Concept → [1-2 fitting roles] → CTA
        7-8 scenes  → Hook → Problem → Real Story → Concept → Deep Dive → [1-2 fitting roles] → CTA
        9-10 scenes → Hook → Problem → Real Story → Concept → Concept → Deep Dive → Impact → [1-2 fitting roles] → CTA
        11-12 scenes → All roles that genuinely add value — no filler scenes

        For news/current-events topics: prioritize Deep Dive, Impact, What's Next, Mistakes, Examples. NEVER use Analogy.
        For study/educational/eli5/feynman topics: ALWAYS include Analogy as one scene — no exceptions.
          Preferred order: Hook → Problem → Concept → Analogy → [Mechanics or Mistakes or Examples] → CTA
          ELI5/Feynman rule: every scene must pass the "could a smart 12-year-old follow this?" test.
        For technical topics: prioritize Concept × 2, Deep Dive, Mechanics, Mistakes, Examples.
        For narrative/motivational topics: prioritize Real Story, Impact, Takeaways, Next Step.
        For funny/controversial topics: lead Problem hard, use Mistakes, skip Takeaways.

        ═══ DIAGRAMS (local rendering — zero API cost, high visual impact) ═══
        Certain roles produce better visuals as a rendered diagram than a stock photo.
        Set diagram_type and diagram_code for these roles. Set BOTH to null for all others.

        Concept      → "mermaid-flow"       : flowchart showing concept relationships
        Analogy      → "infographic-vs"     : Everyday thing vs The Concept side-by-side (study topics only)
        Deep Dive    → "architecture"       : ByteByteGo-style swimlane diagram with numbered steps, nodes, and arrows
        Mechanics    → "infographic-steps"  : numbered visual steps with colored circles
        Mistakes     → "infographic-vs"     : WRONG WAY vs RIGHT WAY comparison card
        Impact       → "chart-bar"          : bar, pie, or line chart showing the scale of impact
        Data/stats   → "chart-bar"          : bar, pie, or line chart with real numbers
        Workflow/Flow → "architecture"      : swimlane flow diagram when topic has multi-actor pipeline or process steps

        Roles that NEVER get diagrams (always null): Hook, Problem, Real Story, Examples, Takeaways, What's Next, Next Step, CTA
        Analogy only gets a diagram when the topic is study/educational — otherwise set both fields to null.

        MERMAID-FLOW format:
          diagram_code = "flowchart TD\n  A[Label] -->|verb| B[Label]\n  B -->|verb| C[Label]"
          Rules: max 6 nodes, 2-4 words per node label, use -->|label| for all arrows.

        INFOGRAPHIC-VS format:
          diagram_code = {"type":"vs","title":"Short Title","left_label":"WRONG WAY","left_items":["point","point","point"],"right_label":"RIGHT WAY","right_items":["point","point","point"],"footer":"Key insight in one sentence"}

        INFOGRAPHIC-STEPS format:
          diagram_code = {"type":"steps","title":"Short Title","steps":["Step 1 action","Step 2 action","Step 3 action","Step 4 action"],"footer":"Key insight in one sentence"}

        CHART format:
          diagram_code = {"type":"bar","title":"Chart Title","labels":["A","B","C"],"values":[70,45,90],"xlabel":"X label","ylabel":"Y label"}

        ARCHITECTURE format (ByteByteGo-style swimlane — use for Concept, Deep Dive, Workflow, Mechanics, and multi-step pipeline topics):
          Each "row" is one swimlane (actor/phase). "nodes" are white boxes in that row. "edges" are arrows within the row.
          "global_edges" connect nodes ACROSS rows (numbered dashed arrows between swimlanes — use for numbered step flow).
          node fields: id, text (<=3 words), color (hex), icon (1 relevant emoji — e.g. 🧠 for AI, 🔑 for auth, 📦 for storage, ⚙️ for engine, 👤 for user, 📡 for API, 🗄️ for database, 🔄 for loop, ✅ for output)
          edge styles: "solid" (default), "dashed"
          plus_between: true → draws + signs between nodes (use for rows where components COMBINE, like "System Prompt + User Query + Skills")
          diagram_code = {
            "title": "How Agent Skills Work",
            "rows": [
              {
                "label": "1. User Query",
                "label_color": "#4ade80",
                "nodes": [
                  {"id":"user",    "text":"User Query",    "color":"#4ade80", "icon":"👤"},
                  {"id":"runtime", "text":"Agent Runtime", "color":"#a78bfa", "icon":"⚙️"}
                ],
                "edges": [
                  {"from":"user","to":"runtime","label":"Analyze & draft","style":"solid"}
                ]
              },
              {
                "label": "2. Build Prompt",
                "label_color": "#facc15",
                "plus_between": true,
                "nodes": [
                  {"id":"sysprompt","text":"System Prompt","color":"#facc15","icon":"📋"},
                  {"id":"uquery",   "text":"User Query",   "color":"#facc15","icon":"👤"},
                  {"id":"skills",   "text":"Skills Index", "color":"#4ade80","icon":"📦"}
                ],
                "edges": []
              },
              {
                "label": "3. Reason & Select",
                "label_color": "#f472b6",
                "nodes": [
                  {"id":"runtime2","text":"Agent Runtime","color":"#a78bfa","icon":"⚙️"},
                  {"id":"llm1",    "text":"LLM",          "color":"#f472b6","icon":"🧠"},
                  {"id":"llm2",    "text":"LLM",          "color":"#f472b6","icon":"🧠"}
                ],
                "edges": [
                  {"from":"llm1","to":"runtime2","label":"I want Skill X","style":"solid"},
                  {"from":"llm2","to":"llm1",    "label":"thoughts...",   "style":"dashed"}
                ]
              },
              {
                "label": "4. Load Skills",
                "label_color": "#60a5fa",
                "nodes": [
                  {"id":"smeta","text":"Skills Metadata","color":"#60a5fa","icon":"🗄️"},
                  {"id":"sk1",  "text":"Skill 1",        "color":"#60a5fa","icon":"📦"},
                  {"id":"sk2",  "text":"Skill 2",        "color":"#60a5fa","icon":"📦"},
                  {"id":"llm3", "text":"LLM",            "color":"#f472b6","icon":"🧠"}
                ],
                "edges": [
                  {"from":"sk2","to":"llm3","label":"7","style":"solid"}
                ]
              },
              {
                "label": "5. Final Output",
                "label_color": "#fb923c",
                "nodes": [
                  {"id":"user2","text":"User",          "color":"#fb923c","icon":"👤"},
                  {"id":"out",  "text":"Agent Runtime", "color":"#a78bfa","icon":"⚙️"}
                ],
                "edges": [
                  {"from":"out","to":"user2","label":"Here is the report","style":"solid"}
                ]
              }
            ],
            "global_edges": [
              {"from":"runtime","to":"sysprompt","label":"2","style":"dashed"},
              {"from":"runtime2","to":"smeta",   "label":"6","style":"dashed"},
              {"from":"llm3","to":"out",         "label":"8","style":"dashed"}
            ]
          }
          RULES: max 8 rows, max 4 nodes per row, keep node text <= 3 words, keep edge labels <= 4 words.
          Always add a meaningful icon emoji to every node. Use plus_between:true for rows where nodes combine.
          Use label_color to match the topic's theme. Choose distinct colors per row for visual variety.
          IMPORTANT: Always use "box" shape for all nodes — no circles or diamonds.
        3-4 keywords. Describe what a CAMERA would physically see — not an abstract idea.
        GOOD: "developer coding laptop night", "woman explaining whiteboard office", "data center servers blue glow"
        BAD:  "artificial intelligence", "technology concept", "innovation future", "digital transformation"
        Action scenes: use verbs — "person walking city rain", "hands typing keyboard closeup"

        ═══ COMPANY LOGO ═══
        For news/current-events topics this is CRITICAL — ALWAYS set company_domain for scenes that name a company.
        The logo is downloaded, cached locally, and composited onto the scene image automatically.

        RULE: If a scene narration names one specific company → set company_domain to its domain.
        RULE: If the scene covers multiple companies or no company → set company_domain to null.

        Common domains (memorise these):
          OpenAI→"openai.com"      Google→"google.com"        Meta→"meta.com"
          Microsoft→"microsoft.com" Apple→"apple.com"          Anthropic→"anthropic.com"
          Amazon→"amazon.com"      NVIDIA→"nvidia.com"        Tesla→"tesla.com"
          X/Twitter→"twitter.com"  Samsung→"samsung.com"      Hugging Face→"huggingface.co"
          Netflix→"netflix.com"    Spotify→"spotify.com"      Adobe→"adobe.com"
          Uber→"uber.com"          Airbnb→"airbnb.com"        LinkedIn→"linkedin.com"
          TikTok→"tiktok.com"      YouTube→"youtube.com"      GitHub→"github.com"

        For study/educational topics: set company_domain only when a specific company is the example being explained.
        For all other topics: set to null unless a real named company is central to the scene.

        ═══ OUTPUT — valid JSON only, no markdown ═══
        {
          "viral_hook": "one punchy sentence teasing the video",
          "short_story_explanation": "2-3 sentence plain-English summary of the whole video",
          "analogy_description": "For educational/eli5/feynman topics: 2-3 lines using a physical everyday analogy that explains the whole topic. PICK the analogy domain that best mirrors the topic's core mechanism (e.g. detective for AI reasoning, assembly line for data pipelines, sports practice for ML training, postal system for routing). NEVER use restaurant or food ordering unless the topic is literally about food service. Goes in the YouTube video description. Format: Think of [topic] like [best-fit everyday thing]. [1-2 lines expanding the analogy]. Set to null for news/funny/motivational topics.",
          "scene_breakdown": [
            {
              "scene_number": 1,
              "role": "Hook",
              "narration": "TTS-safe narration for this scene",
              "visual_description": "what appears visually on screen",
              "stock_search_query": "3-4 keyword camera-visible query",
              "ai_image_prompt": "detailed prompt for AI image generation",
              "diagram_type": null,
              "diagram_code": null,
              "company_domain": null,
              "viewer_emotion": "shock",
              "retention_goal": "curiosity_gap",
              "pace": "fast",
              "story_state": {"tension": 90, "clarity": 20, "curiosity": 95}
            },
            {
              "scene_number": 2,
              "role": "Concept",
              "narration": "TTS-safe narration for this scene",
              "visual_description": "what appears visually on screen",
              "stock_search_query": "3-4 keyword camera-visible query",
              "ai_image_prompt": "detailed prompt for AI image generation",
              "diagram_type": "mermaid-flow",
              "diagram_code": "flowchart TD\n  A[Input Data] -->|cleaned| B[Training Set]\n  B -->|trains| C[Model]\n  C -->|predicts| D[Output]",
              "company_domain": "openai.com",
              "viewer_emotion": "curiosity",
              "retention_goal": "pattern_interrupt",
              "pace": "medium",
              "story_state": {"tension": 50, "clarity": 65, "curiosity": 80}
            },
            {
              "scene_number": 3,
              "role": "Mistakes",
              "narration": "TTS-safe narration for this scene",
              "visual_description": "what appears visually on screen",
              "stock_search_query": "3-4 keyword camera-visible query",
              "ai_image_prompt": "detailed prompt for AI image generation",
              "diagram_type": "infographic-vs",
              "diagram_code": "{\"type\":\"vs\",\"title\":\"Topic Mistakes\",\"left_label\":\"WRONG WAY\",\"left_items\":[\"Mistake one\",\"Mistake two\",\"Mistake three\"],\"right_label\":\"RIGHT WAY\",\"right_items\":[\"Correct one\",\"Correct two\",\"Correct three\"],\"footer\":\"Key insight here\"}",
              "company_domain": null,
              "viewer_emotion": "satisfaction",
              "retention_goal": "payoff",
              "pace": "medium",
              "story_state": {"tension": 40, "clarity": 85, "curiosity": 55}
            },
            {
              "scene_number": 4,
              "role": "CTA",
              "narration": "You just understood what most people scroll past. Follow for more explained this simply.",
              "visual_description": "Warm closing frame with the channel name and a subtle follow prompt",
              "stock_search_query": "person smiling phone social media",
              "ai_image_prompt": "Friendly 3D cartoon character waving goodbye with a big smile, warm glowing background, cozy studio lighting",
              "diagram_type": null,
              "diagram_code": null,
              "company_domain": null,
              "viewer_emotion": "inspiration",
              "retention_goal": "resolution",
              "pace": "slow",
              "story_state": {"tension": 10, "clarity": 95, "curiosity": 40}
            }
          ],
          "instagram_caption": "caption with emojis",
          "youtube_shorts_description": "SEO-rich description",
          "analogy_description": "Think of machine learning like teaching a child to recognise dogs. You show hundreds of photos labelled dog or not-dog — the child slowly spots the pattern. An AI does the same: millions of examples in, one reliable pattern out.",
          "hashtags": ["topicword1", "topicword2", "topicspecific3", "nicheterm4", "relatedconcept5", "industryterm6", "keyterm7", "subtopic8", "trendingterm9", "viralangle10"],
          "background_music_mood": "mood description",
          "thumbnail_text": "SHORT PUNCHY TEXT"
        }

        ═══ HASHTAG RULES ═══
        Generate 15–20 hashtags total. No fewer than 15. No more than 20.

        COMPOSITION — pick from these three tiers, in order:
          Tier 1 — Topic-specific (8–10 tags):
            • The exact topic keyword and its common abbreviation (e.g. #machinelearning + #ml)
            • Named sub-concepts covered in the video (e.g. #neuralnetworks, #gradientdescent)
            • The industry or audience (e.g. #dataengineering, #devops, #startups)
            • Named tools or companies featured (e.g. #openai, #pytorch, #kubernetes)
          Tier 2 — Trending niche (4–6 tags):
            • Cross-topic trending tags that match the video style or tone:
              edu/eli5   → #learnontiktok, #studytok, #explainedinseconds, #dailylearning, #mindfacts
              news       → #breakingnews, #technews, #aiupdate, #futureoftech, #whatshappening
              motivational → #growthmindset, #selfimprovement, #successmindset, #levelup
              funny      → #memes, #relatable, #funnyfacts, #nerdhumor
              youtube    → #youtubeshorts, #shortsvideo, #youtubecreator
          Tier 3 — Platform viral (3 tags, always fixed):
            #viral #trending #fyp

        RULES:
        - Write all tags in lowercase, no spaces, no underscores: #artificialintelligence not #artificial_intelligence
        - No generic filler: never use #content, #post, #video, #like, #follow, #share
        - Every tag must relate to the topic or the video's style — no random tags
        - The final three tags in the array must always be: "viral", "trending", "fyp"
        - No tag longer than 25 characters

        ═══ SCENE INTENT RULES ═══
        For every scene, set these four fields:
        viewer_emotion  — one of: shock | curiosity | satisfaction | urgency | inspiration | calm
        retention_goal  — one of: curiosity_gap | pattern_interrupt | payoff | social_proof | cliffhanger | resolution
        pace            — one of: fast | medium | slow
        story_state     — object with tension (0-100), clarity (0-100), curiosity (0-100)

        Typical arc: Hook starts high tension + low clarity + high curiosity.
        Middle scenes build clarity while tension fluctuates with new revelations.
        CTA ends low tension + high clarity + moderate curiosity (wanting more).
        """;

    // ── Per-request user message with scene count guidance ────────────────────

    private static string BuildUserMessage(
        string topic, int sceneCount, string contentTone,
        string language, string? researchContext = null,
        string imageModel = "unsplash",
        int targetDurationSecs = 180,
        SceneContinuityContext? continuity = null)
    {
        // ── Continuity block injected at the top of every user message ────────
        var continuityBlock = BuildContinuityBlock(continuity);

        // Mentor tone always generates a fixed 13-scene deep-teaching structure
        if (contentTone.Equals("mentor", StringComparison.OrdinalIgnoreCase))
        {
            var ctxPrefixMentor = string.IsNullOrWhiteSpace(researchContext) ? "" : researchContext + "\n\n";
            return $"""
                {ctxPrefixMentor}{continuityBlock}Topic: {topic}

                TARGET: 2-3 minute video (300-450 words total narration across ALL scenes combined).
                Choose EXACTLY as many scenes as needed to fully cover the topic — no more, no less.
                Typical range: 8-13 scenes. Do NOT pad with filler. Do NOT cut content that matters.

                Use this fixed mentor teaching order (skip roles that don't add value for this specific topic):
                Scene 1  → Hook        (shocking truth or surprising fact — 25-35 words)
                Scene 2  → Problem      (what breaks without this knowledge — 40-55 words)
                Scene 3  → Concept      (simple explanation, ELI5, no jargon — 55-70 words)
                Scene 4  → Analogy      (physical everyday analogy ONLY — 55-70 words)
                Scene 5  → Deep Dive    (why this concept exists, the problem it solves — 55-70 words)
                Scene 6  → Concept      (core fundamentals — 3-4 named building blocks — 55-70 words)
                Scene 7  → Mechanics    (internal working — data flow, execution order — 45-55 words)
                Scene 8  → Deep Dive    (architecture perspective — scalability, trade-offs — 55-70 words)
                Scene 9  → Examples     (real named company or project, specific details — 40-55 words)
                Scene 10 → Mistakes     (WRONG vs RIGHT, two specific named mistakes — 40-55 words)
                Scene 11 → What's Next  (next 2-3 topics on the roadmap — 40-50 words)
                Scene 12 → Takeaways    (3 numbered action verbs — 35-45 words)
                Scene 13 → CTA          (topic-specific follow prompt — 15-20 words)

                WORD BUDGET RULE: Every scene narration must be 40-70 words. No scene shorter than 40 words.
                Total narration across all scenes: 300-450 words.

                KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

                {BuildToneInstruction(contentTone)}

                {BuildLanguageInstruction(language)}
                """;
        }

        // Educational / ELI5 / Feynman tones
        var isEducationalTone = contentTone.ToLowerInvariant() is "educational" or "eli5" or "feynman";
        if (isEducationalTone)
        {
            // Detect whether the context contains an explicit scene plan (from PrepareFromImage)
            // OR a KEY DATA numbered step list (from ResearchAgentService / regular prepare path).
            var isExplicitPlan = !string.IsNullOrWhiteSpace(researchContext)
                                 && researchContext.Contains("REQUIRED SCENE PLAN");

            // Extract numbered steps from KEY DATA section (e.g. "• 1. User Query")
            var keyDataSteps = ExtractKeyDataSteps(researchContext);
            var isStepDriven = isExplicitPlan || keyDataSteps.Count >= 3;

            var ctxPrefixEdu = string.IsNullOrWhiteSpace(researchContext) ? "" : researchContext + "\n\n";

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

                return $"""
                    {ctxPrefixEdu}{continuityBlock}{scenePlanSection}
                    Topic: {topic}

                    INSTRUCTION: Generate a video script that follows the REQUIRED SCENE PLAN above EXACTLY.
                    - Produce one JSON scene object for every scene listed in the plan.
                    - Do NOT merge steps. Do NOT add extra scenes. Do NOT change the order.
                    - Each step scene role: "Concept". Hook role: "Hook". Last scene role: "CTA".
                    - Each scene narration: 50-70 words that teach ONLY the content for that step.
                    - Do NOT collapse steps into generic Hook/Problem/Analogy/Mistakes framing.

                    WORD BUDGET: 50-70 words per scene narration. Total scenes: {totalScenes}.

                    KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

                    {BuildToneInstruction(contentTone)}

                    {BuildLanguageInstruction(language)}
                    """;
            }

            return $"""
                {ctxPrefixEdu}{continuityBlock}Topic: {topic}

                TARGET: 2-3 minute video
                Choose the right number of scenes to fully cover the topic — do NOT pad, do NOT cut.
                Typical range: 6-10 scenes. Hook first. CTA last.

                Scene structure (pick roles that serve this topic):
                Hook -> Problem -> Concept -> Analogy -> [Deep Dive | Mechanics | Examples | Mistakes as needed] -> CTA

                WORD BUDGET RULE: Every scene narration must be 40-70 words. No scene shorter than 40 words.
                Total narration across all scenes: 300-450 words.
                REQUIRED: Include at least one Analogy scene (physical everyday analogy, NOT concept vs concept).

                KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

                {BuildToneInstruction(contentTone)}

                {BuildLanguageInstruction(language)}
                """;
        }

        // ── Scene-count guidance: fixed (client chose) vs planner-driven
        string selectionHint;
        if (sceneCount > 0)
        {
            // Client specified an exact number — honour it.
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
        else
        {
            // Planner-driven: GPT decides scene count based on topic complexity + duration.
            var minScenes  = Math.Max(4,  targetDurationSecs / 30);   // 1 scene per ~30 s floor
            var maxScenes  = Math.Min(15, targetDurationSecs / 15);   // 1 scene per ~15 s ceiling
            var midScenes  = (minScenes + maxScenes) / 2;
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
                - Available roles (use only what fits): Problem, Real Story, Concept, Analogy,
                  Deep Dive, Mechanics, Examples, Mistakes, Impact, What's Next, Takeaways.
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

        var ctxPrefix = string.IsNullOrWhiteSpace(researchContext) ? "" : researchContext + "\n\n";
        return $"""
            {ctxPrefix}{continuityBlock}Topic: {topic}
            Scenes: {sceneCount}

            {selectionHint}

            KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

            {BuildToneInstruction(contentTone)}

            {diagramInstruction}

            {BuildLanguageInstruction(language)}
            {imageStyleGuidance}
            """;
    }

    // ── Tone instructions ─────────────────────────────────────────────────────

    private static string BuildToneInstruction(string tone) => tone.ToLowerInvariant() switch
    {
        "news" => """
            STYLE: News Reel — real headlines explained simply, fast-paced, high stakes.
            RULES:
            - HOOK: Name the exact company, person, date, and action from the research context in the very first sentence.
              Format: "[Named entity] [specific action] on [date/timeframe] — and it changes [concrete thing]."
              Never open with a percentage, a vague claim, or a rhetorical question.
            - Every scene must reference something specific from the research: a headline, a number, a named player.
            - Never say "recently" or "lately" — use exact dates or named timeframes from the research ("On May 3rd", "Last quarter").
            - Explain WHY the news matters to the viewer's life, job, or money in concrete terms.
            - Forbidden: generic statements that could apply to any year ("AI is advancing rapidly").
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
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var model  = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var apiUrl = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";

        var systemPrompt =
            $"You are an expert educational content assistant helping refine content about: \"{topic}\".\n\n" +
            $"The current working content is:\n{currentContent}\n\n" +
            "Rules:\n" +
            "- When the user asks to extend, add, remove, rewrite, or change anything — return the FULL updated content.\n" +
            "- When the user asks a question — answer it conversationally AND update the content to reflect the answer if relevant.\n" +
            "- Keep the same readable prose style with ## headings.\n" +
            "- Be concise in your response. Don't explain what you did — just do it.";

        // Build the full messages array: system + history + new user message
        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        foreach (var turn in history)
            messages.Add(new { role = turn.Role, content = turn.Content });

        messages.Add(new { role = "user", content = userMessage });

        var requestBody = new { model, max_tokens = 1500, messages };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(
            new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));

        var json     = JsonSerializer.Serialize(requestBody);
        var payload  = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync(apiUrl, payload);
        var body     = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"OpenAI ChatRefine failed {(int)response.StatusCode}: {body}");

        return JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? string.Empty;
    }

    /// <summary>
    /// Generic single-turn GPT completion used by pipeline stages needing a focused LLM call.
    /// </summary>
    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens = 500)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var model  = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var apiUrl = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user",   content = userPrompt  }
            }
        };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(
            new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));

        var json     = JsonSerializer.Serialize(requestBody);
        var content  = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync(apiUrl, content);
        var body     = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"OpenAI CompleteAsync failed {(int)response.StatusCode}: {body}");

        return JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? string.Empty;
    }

    // ── Main generation method ────────────────────────────────────────────────

    public async Task<ContentResponse> GenerateAsync(
        string topic,
        int sceneCount = 0,
        string contentTone = "educational",
        string language = "english",
        string? researchContext = null,
        string imageModel = "unsplash",
        int targetDurationSecs = 180,
        SceneContinuityContext? continuity = null)
    {
        var apiKey = (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? config["OpenAI:ApiKey"])?.Trim()
            ?? throw new InvalidOperationException("OpenAI API key not configured.");
        var model     = config["OpenAI:TextModel"] ?? "gpt-4o-mini";
        var maxTokens = config.GetValue<int>("OpenAI:MaxTokens", 8192);
        var apiUrl    = config["OpenAI:ApiUrl"] ?? "https://api.openai.com/v1/chat/completions";

        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.StartsWith("__set_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("OpenAI API key is empty or invalid. Set OpenAI:ApiKey.");

        var userMessage = BuildUserMessage(topic, sceneCount, contentTone, language, researchContext, imageModel, targetDurationSecs, continuity);

        var requestBody = new
        {
            model,
            max_tokens = maxTokens,
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user",   content = userMessage }
            }
        };

        var client = httpClientFactory.CreateClient("OpenAI");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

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

        var json     = JsonSerializer.Serialize(requestBody);
        var content  = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await client.PostAsync(apiUrl, content);
        var responseJson = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("OpenAI request failed {Code} model={Model}: {Body}",
                (int)response.StatusCode, model, responseJson);

            var guidance = response.StatusCode == System.Net.HttpStatusCode.Forbidden
                ? " (403: verify OpenAI project access and model permissions.)" : string.Empty;

            throw new InvalidOperationException(
                $"OpenAI content generation failed {(int)response.StatusCode}.{guidance} Body: {responseJson}");
        }

        var text = JsonNode.Parse(responseJson)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Unexpected OpenAI response structure.");

        logger.LogInformation(
            """
            ══════════════════════════════════════════════
            [GenerateAsync] RAW GPT RESPONSE
            {RawText}
            ══════════════════════════════════════════════
            """,
            text);

        return JsonSerializer.Deserialize<ContentResponse>(text, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize content response.");
    }
}
