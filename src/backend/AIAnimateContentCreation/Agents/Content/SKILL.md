# Agent Skill: Content

## Mission
Generate high-quality narration/script content from topic + context.

## Inputs
- `topic`
- `sceneCount`
- `tone`, `language`
- optional research/custom context

## Outputs
- content response with hook and scene-ready narration text

## Core Responsibilities
- Transform topic/context into coherent educational story.
- Keep wording aligned with requested tone and audience.
- Produce script suitable for scene planning and TTS.

## Guardrails
- Ground claims in provided context when present.
- Keep structure deterministic for downstream parsing.
- Fail fast on missing required topic.

## Handoffs
- From `Research` agent: context bundle.
- To `Scene` agent: script and key points.
- To `Video` agent: finalized scene narration.

Numbered research facts do not select a tutorial structure; an explicit scene plan, when supplied, still determines scene roles and order.
