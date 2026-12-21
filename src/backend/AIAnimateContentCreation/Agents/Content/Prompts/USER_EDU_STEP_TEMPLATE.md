# Purpose
# User prompt template for educational narration with an explicit scene plan.

{{CTX_PREFIX}}{{CONTINUITY_BLOCK}}{{SCENE_PLAN_SECTION}}
Topic: {{TOPIC}}

INSTRUCTION: Generate a video script that follows the REQUIRED SCENE PLAN above EXACTLY.
- Produce one JSON scene object for every scene listed in the plan.
- Preserve the role, purpose, and order of each planned scene.
- Do not add or merge scenes, or replace the plan with a tutorial sequence.
- Fit each scene's narration to its specified purpose and time budget.

WORD BUDGET: Aim for {{WORDS_PER_SCENE_MIN}}-{{WORDS_PER_SCENE_MAX}} words per scene narration. Total scenes: {{TOTAL_SCENES}}.

KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

{{TONE_INSTRUCTION}}

{{LANGUAGE_INSTRUCTION}}
