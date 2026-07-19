# Video Agent

## What this agent does
This agent owns video rendering and assembly for generated scenes, and exposes a stable contract to controllers/pipelines.

## Entry points
- Contract: `Contracts/IVideoAgent.cs`
- DTOs: `Contracts/VideoAgentDtos.cs` (DTO-only contract surface)
- Agent implementation: `VideoAgentService.cs`
- Core orchestration service: `Services/VideoCreationService.cs`

## Architecture Components
- `IVideoToolResolver` / `VideoToolResolver`
- Responsibility: resolves `ffmpeg` and `ffprobe` executable paths in a single shared place.

- `IAudioTimingReader` / `AudioTimingReader`
- Responsibility: reads audio duration (ffprobe first, subtitle sidecar fallback).

- `IVideoFilterBuilder` / `VideoFilterBuilder`
- Responsibility: builds FFmpeg filter graphs (motion, branding, captions, hook overlays, diagram handling).

- `VideoCreationService`
- Responsibility: orchestrates clip rendering, parallel scene processing, concat/final encode, and utility operations.
- Still-image scene previews
- Responsibility: controllers call `CreatePreviewVideoFromImageAsync` through `IVideoAgent` to create canonical `scene_N.mp4` clips for generated, uploaded, regenerated, and custom still-image scenes.

## Boundaries
- Controllers and pipelines call only `IVideoAgent`.
- Controllers map external API request models to Video agent DTOs before invoking the agent.
- Agent internals can evolve (filters, FFmpeg args, component splits) without controller contract changes.

## Extension Points
- Add new motion styles/caption rules in `VideoFilterBuilder`.
- Add new timing strategies in `AudioTimingReader`.
- Add environment/tool resolution rules in `VideoToolResolver`.
