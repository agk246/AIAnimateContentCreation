# Purpose
# This user prompt template injects runtime context: topic, continuity, research snippet,
# and per-scene plan data. The model must produce one JSON scene object per planned scene.

{{CONTINUITY_BLOCK}}{{RESEARCH_SNIPPET}}
Topic: {{TOPIC}}
Tone: {{TONE}}
Video mode: {{VIDEO_MODE}}
Target duration: {{TARGET_DURATION_SECS}} seconds

Return a JSON object with a "scenes" array.
Each scene must include: scene_number, role, narration, visual_description, image_prompt, scene_display_text.
No markdown. JSON only.

SCENE PLAN:
{{SCENE_PLAN_JSON}}
