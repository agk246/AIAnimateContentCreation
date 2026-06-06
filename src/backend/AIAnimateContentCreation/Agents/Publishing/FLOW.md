# Publishing Agent Flow

1. Platform controller (`YouTubeController`, `InstagramController`, `FacebookController`) receives auth/connect/publish request.
2. Controller calls `IPublishingAgent` (`PublishingAgentService`).
3. `PublishingAgentService` routes to platform service (`YouTubeService`, `InstagramService`, `FacebookService`).
4. During connect/auth flows:
5. Platform service exchanges OAuth code for tokens and profile/page/channel metadata.
6. `ISocialTokenStore` persists tokens in platform-specific JSON files.
7. During publish flows:
8. Platform service loads valid tokens through `ISocialTokenStore` and refreshes/validates as needed.
9. For Instagram/Facebook video readiness, service uses `IMetaVideoTranscodeService` to normalize media format.
10. `IMetaVideoTranscodeService` uses shared FFmpeg/FFprobe resolution and runs platform-specific transcode settings.
11. Platform service executes upload protocol (resumable/session-based), polls completion state, and fetches public permalink/URL.
12. `PublishingAgentService` returns normalized publish response to controller.
13. Controller maps result to API response and returns to client.
