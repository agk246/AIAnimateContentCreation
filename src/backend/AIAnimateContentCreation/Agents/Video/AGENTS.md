# AGENTS Rules (Video)

- Keep controllers and pipelines dependent on `IVideoAgent` only.
- Treat `IVideoAgent` as DTO-only: new agent methods must accept/request DTO contracts from `Contracts/VideoAgentDtos.cs`.
- Keep orchestration in `VideoCreationService`; keep wrappers thin in `VideoAgentService`.
- Keep FFmpeg/FFprobe path discovery in `IVideoToolResolver` only.
- Keep audio duration logic in `IAudioTimingReader`; do not duplicate timing code in controllers/services.
- Keep filter graph construction in `IVideoFilterBuilder`; avoid embedding large FFmpeg filter strings in unrelated classes.
- Preserve current API and output behavior unless contract changes are explicitly requested.
- Add/update `SKILL.md`, `README.md`, and `FLOW.md` whenever video pipeline behavior changes.
- Put interfaces and DTOs in `Contracts/`.
- Do not add new primitive-argument overloads back into `IVideoAgent`; map API models to DTOs at controller boundary.
