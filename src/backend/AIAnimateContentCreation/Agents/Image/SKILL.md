# Image Agent Skill

## Goal
Generate scene-ready image assets with resilient provider fallback and caching.

## Steps
1. Build provider-optimized prompt.
2. Fetch image bytes from primary provider.
3. Validate output aspect/content.
4. Fall back across providers when needed.
5. Persist output and cache payload.
