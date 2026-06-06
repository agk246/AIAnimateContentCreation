# Agent Skill: Scene

## Mission
Convert script/content into clear scene plans and refine scene-level narration/visual intent.

## Inputs
- approved content/script
- selected key points / outline template
- scene refinement instruction

## Outputs
- scene outline
- refined scene narration + visual direction

## Core Responsibilities
- Extract key points from long-form content.
- Generate stable scene outline from approved content.
- Refine individual scenes without breaking global flow.

## Guardrails
- Preserve user-approved meaning.
- Keep scene numbering/order stable.
- Avoid introducing unsupported factual claims.

## Handoffs
- From `Content` agent: script text.
- To `Video` agent: per-scene narration + visual intent.
