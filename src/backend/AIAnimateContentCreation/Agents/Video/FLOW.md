# Video Agent Flow

1. `VideoController` (or pipeline stage) receives a video assembly request.
2. Controller calls `IVideoAgent` (`VideoAgentService`) to execute video operations.
3. `VideoAgentService` delegates to `VideoCreationService` for orchestration.
4. `VideoCreationService` resolves external tools via `IVideoToolResolver` (`ffmpeg`/`ffprobe` paths).
5. For scene assembly:
6. `IAudioTimingReader` reads best-effort audio duration (ffprobe first, subtitle sidecar fallback).
7. `IVideoFilterBuilder` builds per-scene FFmpeg filter graphs (motion, subtitle bar, timed captions, hook text, brand overlays).
8. `VideoCreationService` renders scene clips in parallel (bounded concurrency), then concatenates clips into final output.
9. During asset generation, regeneration, image upload, and custom scene creation, the controller asks `IVideoAgent` to create or refresh a canonical `scene_N.mp4` preview clip whenever the scene source is a still image.
10. Optional utility operations (`FitToScene`, `ExtractThumbnail`, `NormalizeSceneVideo`, placeholder/silent assets) run through the same FFmpeg execution path.
11. `VideoAgentService` returns output paths/results to the controller.
12. Controller maps the result into API response payloads.
