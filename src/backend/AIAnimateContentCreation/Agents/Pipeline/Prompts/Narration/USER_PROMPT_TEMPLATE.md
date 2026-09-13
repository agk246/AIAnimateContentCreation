# Purpose
# This user prompt template injects runtime context: topic, continuity, research snippet,
# and per-scene plan data. The model must produce one JSON scene object per planned scene.

{{CONTINUITY_BLOCK}}{{RESEARCH_SNIPPET}}
Topic: {{TOPIC}}
Tone: {{TONE}}
Video mode: {{VIDEO_MODE}}
Target duration: {{TARGET_DURATION_SECS}} seconds
Target scene count: exactly {{TARGET_SCENE_COUNT}} scenes
Total narration budget: about {{TOTAL_TARGET_WORDS}} words, hard maximum {{MAX_TOTAL_WORDS}} words

Return a JSON object with a "scenes" array.
Each scene must include: scene_number, role, narration, visual_description, image_prompt, scene_display_text.
Return exactly one object for every scene in SCENE PLAN, no extra scenes and no missing scenes.
Keep every narration near its target_word_count. Do not exceed target_word_count by more than 15%.
Short target durations require short narration; do not pad scenes just because the topic is complex.
Write the scenes as one connected story arc, not a list of definitions.
Each narration should respond to the previous scene and set up the next scene's handoff_goal.
Use concrete examples, cause/effect, or stakes; avoid generic filler like "is important" without saying why.
scene_display_text must be 3-7 words, punchy, and safe for on-screen captions.
No markdown. JSON only.

SCENE PLAN:
{{SCENE_PLAN_JSON}}
