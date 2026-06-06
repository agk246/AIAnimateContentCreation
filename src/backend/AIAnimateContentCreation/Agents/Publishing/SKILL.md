# Agent Skill: Publishing

## Mission
Publish final video artifacts to YouTube, Instagram, and Facebook with reliable auth, token lifecycle, and platform-specific upload protocols.

## Inputs
- final video artifact path
- platform metadata (title, description, tags/caption/hashtags/privacy)
- platform auth context (OAuth code or stored token)

## Outputs
- normalized publish result (platform id + URL/permalink + status fields)

## Core Responsibilities
- Route platform calls through `IPublishingAgent`.
- Run OAuth exchange/connect flows per platform service.
- Persist/load/disconnect token data via `ISocialTokenStore`.
- Use `IMetaVideoTranscodeService` for Instagram/Facebook media normalization.
- Execute platform-specific upload and completion polling flows.

## Guardrails
- Never publish without explicit user action.
- Validate connection/token state before upload.
- Keep platform errors visible and retry-friendly.
- Keep transcode and token storage logic shared, not duplicated.

## Handoffs
- From `Video` agent: final render artifact.
- To API/UI: publish status, IDs, and links.
