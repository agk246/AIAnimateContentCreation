# AGENTS Rules (Publishing)

- Keep controllers dependent on `IPublishingAgent` and platform service contracts, not internal helpers.
- Treat publish/connect/auth operations on `IPublishingAgent` as DTO-only methods using `Contracts/PublishingAgentDtos.cs`.
- Keep routing/orchestration in `PublishingAgentService`; platform details stay in platform services.
- Keep token persistence centralized in `ISocialTokenStore`.
- Keep shared Meta transcode/probe logic centralized in `IMetaVideoTranscodeService`.
- Do not duplicate OAuth token file I/O across YouTube/Instagram/Facebook services.
- Preserve platform API behavior unless contract changes are explicitly requested.
- Add/update `SKILL.md`, `README.md`, and `FLOW.md` whenever publish flow behavior changes.
- Put interfaces and DTOs in `Contracts/`.
- Do not introduce new primitive-parameter publish/connect overloads; map API models to DTOs at controller boundary.
