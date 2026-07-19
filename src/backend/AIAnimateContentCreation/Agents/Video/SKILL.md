# Agent Skill: Video

## Mission
Assemble high-quality videos from scene assets and narration while keeping rendering behavior stable and debuggable.

## Inputs
- scene clip list (`SourcePath`, `AudioPath`, subtitles/hook metadata)
- video mode (`short` or `full_explainer`)
- branding configuration
- optional utility-operation inputs (thumbnail, fit/normalize dimensions)

## Outputs
- rendered scene clips (temp artifacts)
- final concatenated video artifact
- utility artifacts (thumbnail, placeholder image, silent audio)
- canonical per-scene preview clips generated from still scene images when requested by controllers

## Core Responsibilities
- Route calls through `IVideoAgent` -> `VideoCreationService`.
- Resolve ffmpeg/ffprobe binaries through `IVideoToolResolver`.
- Read audio timing through `IAudioTimingReader`.
- Build scene filter graphs through `IVideoFilterBuilder`.
- Render scene clips in bounded parallelism and concatenate safely.
- Create still-image preview clips through `CreatePreviewVideoFromImageAsync` so generated, uploaded, and custom image scenes can be reviewed and assembled as video clips.

## Guardrails
- Keep deterministic, session-scoped file names for intermediates.
- Always clean temporary clip files in `finally` paths.
- Keep FFmpeg failures explicit and actionable.
- Do not move filter/timing logic back into controllers.

## Handoffs
- From `Scene`/`Content` agents: scene-ready narration and visual assets.
- To `Publishing` agent: final video artifact path.
