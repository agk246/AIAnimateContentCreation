# Publishing Agent

## What this agent does
This agent owns social publishing workflows (YouTube, Instagram, Facebook), including connect/auth and publish operations.

## Entry points
- Contract: `Contracts/IPublishingAgent.cs`
- DTOs: `Contracts/PublishingAgentDtos.cs` (DTO-first publish/connect/auth contract)
- Agent implementation: `PublishingAgentService.cs`
- Platform services: `YouTubeService.cs`, `InstagramService.cs`, `FacebookService.cs`

## Architecture Components
- `ISocialTokenStore` / `SocialTokenStore`
- Responsibility: shared token file persistence (load/save/disconnect) for all social platforms.

- `IMetaVideoTranscodeService` / `MetaVideoTranscodeService`
- Responsibility: shared Meta-platform video transcode/probe logic used by Instagram and Facebook.

- `PublishingAgentService`
- Responsibility: routes platform-specific calls through a single stable agent contract.

## Boundaries
- Controllers call only `IPublishingAgent` or platform controllers that delegate to these services.
- Controllers map external API request models to Publishing agent DTOs before invoking publish/connect/auth operations.
- OAuth, token persistence, and upload protocol details stay inside publishing services/components.

## Extension Points
- Add new social platform by introducing a new platform service and wiring it through `IPublishingAgent`.
- Change token storage strategy by swapping `ISocialTokenStore`.
- Update Meta transcode policy (codec/profile/fps/duration constraints) in `MetaVideoTranscodeService`.
