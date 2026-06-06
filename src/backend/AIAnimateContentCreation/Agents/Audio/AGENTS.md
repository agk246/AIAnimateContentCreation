# Audio Agent Rules

- Keep all audio-processing logic behind `IAudioAgent`.
- Controllers must call only `IAudioAgent`, not FFmpeg helpers or concrete audio services.
- Keep request/response DTOs in `Contracts/AudioAgentDtos.cs`.
- Keep FFmpeg logic inside infrastructure/helper services, not in controllers.
- Validate audio input early: file path, format, duration, and missing narration.
- Return clear errors when audio generation, merge, trim, or export fails.
- Preserve existing API behavior unless the contract is intentionally changed.
- Add/update `README.md`, `FLOW.md`, and `SKILL.md` when audio behavior changes.
- Add logs for key steps: narration received, audio generated, merge started, export completed.

- AudioAgent should own orchestration; helper services should only perform one focused audio task.