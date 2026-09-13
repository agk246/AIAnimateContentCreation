# Purpose
# User prompt template for educational step-driven mode.
# Used when explicit/derived required scene plan exists.

{{CTX_PREFIX}}{{CONTINUITY_BLOCK}}{{SCENE_PLAN_SECTION}}
Topic: {{TOPIC}}

INSTRUCTION: Generate a video script that follows the REQUIRED SCENE PLAN above EXACTLY.
- Produce one JSON scene object for every scene listed in the plan.
- Do NOT merge steps. Do NOT add extra scenes. Do NOT change the order.
- Each step scene role: "Concept". Hook role: "Hook". Last scene role: "CTA".
- Each scene narration should fit the target duration and teach ONLY the content for that step.
- Do NOT collapse steps into generic Hook/Problem/Analogy/Mistakes framing.

WORD BUDGET: Aim for {{WORDS_PER_SCENE_MIN}}-{{WORDS_PER_SCENE_MAX}} words per scene narration. Total scenes: {{TOTAL_SCENES}}.

KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

{{TONE_INSTRUCTION}}

{{LANGUAGE_INSTRUCTION}}
