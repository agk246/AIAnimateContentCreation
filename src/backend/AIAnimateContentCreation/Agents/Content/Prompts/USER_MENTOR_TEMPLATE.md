# Purpose
# User prompt template for mentor tone in content generation.
# Used when contentTone == mentor.

{{CTX_PREFIX}}{{CONTINUITY_BLOCK}}Topic: {{TOPIC}}

TARGET: {{TARGET_DURATION_SECS}} second video ({{TARGET_MINUTES}} minutes, {{TARGET_WORD_MIN}}-{{TARGET_WORD_MAX}} words total narration across ALL scenes combined).
Choose EXACTLY as many scenes as needed to fully cover the topic - no more, no less.
Typical range: 8-13 scenes. Do NOT pad with filler. Do NOT cut content that matters.

Use this fixed mentor teaching order (skip roles that don't add value for this specific topic):
Scene 1  -> Hook        (shocking truth or surprising fact - 25-35 words)
Scene 2  -> Problem      (what breaks without this knowledge - 40-55 words)
Scene 3  -> Concept      (simple explanation, ELI5, no jargon - 55-70 words)
Scene 4  -> Analogy      (physical everyday analogy ONLY - 55-70 words)
Scene 5  -> Deep Dive    (why this concept exists, the problem it solves - 55-70 words)
Scene 6  -> Concept      (core fundamentals - 3-4 named building blocks - 55-70 words)
Scene 7  -> Mechanics    (internal working - data flow, execution order - 45-55 words)
Scene 8  -> Deep Dive    (architecture perspective - scalability, trade-offs - 55-70 words)
Scene 9  -> Examples     (real named company or project, specific details - 40-55 words)
Scene 10 -> Mistakes     (WRONG vs RIGHT, two specific named mistakes - 40-55 words)
Scene 11 -> What's Next  (next 2-3 topics on the roadmap - 40-50 words)
Scene 12 -> Takeaways    (3 numbered action verbs - 35-45 words)
Scene 13 -> CTA          (topic-specific follow prompt - 15-20 words)

WORD BUDGET RULE: Every scene narration must be 40-70 words. No scene shorter than 40 words.
Total narration across all scenes: {{TARGET_WORD_MIN}}-{{TARGET_WORD_MAX}} words.

KNOWLEDGE COMPRESSION: Each scene teaches ONE idea only. No scene may cover two concepts.

{{TONE_INSTRUCTION}}

{{LANGUAGE_INSTRUCTION}}
