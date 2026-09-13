# Purpose
# User prompt template for educational/ELI5/Feynman general mode.
# Used when no strict step-driven scene plan is available.

{{CTX_PREFIX}}{{CONTINUITY_BLOCK}}Topic: {{TOPIC}}

TARGET: {{TARGET_DURATION_SECS}} second video ({{TARGET_MINUTES}} minutes)
Choose the right number of scenes to fully cover the topic - do NOT pad, do NOT cut.
Typical range: 6-10 scenes. Hook first. CTA last.

Scene structure (pick roles that serve this topic):
Hook -> Problem -> Concept -> Analogy -> [Deep Dive | Mechanics | Examples | Mistakes as needed] -> CTA

WORD BUDGET RULE: Every scene narration must be 40-70 words. No scene shorter than 40 words.
Total narration across all scenes: {{TARGET_WORD_MIN}}-{{TARGET_WORD_MAX}} words.
REQUIRED: Include at least one Analogy scene (physical everyday analogy, NOT concept vs concept).

KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

{{TONE_INSTRUCTION}}

{{LANGUAGE_INSTRUCTION}}
