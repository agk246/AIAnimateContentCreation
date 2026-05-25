---
description: Work on YouTube and Instagram social media integration methods
---

Your task: $ARGUMENTS

## Context

### Angular (frontend)
Service files:
- `src/app/services/youtube.service.ts` (`YouTubeService`) — injected as `private youtubeSvc: YouTubeService`
- `src/app/services/instagram.service.ts` (`InstagramService`) — injected as `private instagramSvc: InstagramService`
Models file: `src/app/models/content.model.ts`
Base URL: `http://localhost:5001/api`

### C# (backend)
- `src/backend/AIAnimateContentCreation/Services/YouTubeService.cs` (`YouTubeService`)
- `src/backend/AIAnimateContentCreation/Services/InstagramService.cs` (`InstagramService`)
- Controllers: `YouTubeController.cs`, `InstagramController.cs`
- Both registered in `Program.cs` as scoped services.

## Domain: YouTube Integration

| Angular method | Endpoint | Input | Response |
|---|---|---|---|
| `getStatus()` | GET `/youtube/status` | — | `YouTubeStatus` |
| `getAuthUrl()` | GET `/youtube/auth-url` | — | `{ url: string }` |
| `upload(req)` | POST `/youtube/upload` | `YouTubeUploadRequest` | `YouTubeUploadResponse` |
| `getPlaylists()` | GET `/youtube/playlists` | — | `{ playlists: YouTubePlaylist[] }` |
| `disconnect()` | POST `/youtube/disconnect` | `{}` | unknown |

### YouTube — method descriptions

- **`getStatus()`** — Checks whether the user's YouTube account is currently connected (OAuth token is valid). Returns `YouTubeStatus` with a `connected: boolean` field. Always check this before showing the upload button.

- **`getAuthUrl()`** — Asks the backend to generate a YouTube OAuth authorization URL. The component opens this URL in a popup (`window.open`). The user grants permission in the popup, the backend stores the token, and the frontend listens for the callback via `@HostListener('window:message')`.

- **`upload(req)`** — Uploads the final video to YouTube. `YouTubeUploadRequest` carries title, description, tags, privacy setting, and the video file path/session reference. Returns `YouTubeUploadResponse` with the YouTube video URL.

- **`getPlaylists()`** — Fetches the list of the user's YouTube playlists so the upload dialog can offer a playlist selector. Returns `{ playlists: YouTubePlaylist[] }`.

- **`disconnect()`** — Revokes the stored OAuth token and disconnects the YouTube account. POSTs with an empty body `{}` — do not change to DELETE without updating the backend route.

## Domain: Instagram Integration

| Angular method | Endpoint | Input | Response |
|---|---|---|---|
| `getStatus()` | GET `/instagram/status` | — | `InstagramStatus` |
| `getAuthUrl()` | GET `/instagram/auth-url` | — | `{ url: string }` |
| `upload(req)` | POST `/instagram/upload` | `InstagramUploadRequest` | `InstagramUploadResponse` |
| `disconnect()` | POST `/instagram/disconnect` | `{}` | unknown |

### Instagram — method descriptions

- **`getStatus()`** — Checks whether the user's Instagram account is connected. Returns `InstagramStatus`. Gate the upload UI on this status before letting the user upload.

- **`getAuthUrl()`** — Generates an Instagram OAuth authorization URL. The component opens it in a popup — same popup-based OAuth pattern as YouTube.

- **`upload(req)`** — Uploads the final video to Instagram as a Reel. `InstagramUploadRequest` carries the video file reference and post metadata. Returns `InstagramUploadResponse` with the post URL or ID.

- **`disconnect()`** — Revokes the stored Instagram OAuth token. Same pattern as YouTube disconnect — POST with empty body `{}`.

## Component call sites

`HomeComponent` calls:
- `this.youtubeSvc.getStatus()`, `this.youtubeSvc.getPlaylists()`, `this.youtubeSvc.getAuthUrl()`, `this.youtubeSvc.upload(...)`, `this.youtubeSvc.disconnect()`
- `this.instagramSvc.getStatus()`, `this.instagramSvc.getAuthUrl()`, `this.instagramSvc.upload(...)`, `this.instagramSvc.disconnect()`

## Key patterns

- Both platforms follow the same OAuth pattern: check status → get auth URL → `window.open(url)` → user grants permission → upload.
- `getAuthUrl()` returns a URL the component opens in a popup — the service does not navigate.
- `disconnect()` POSTs with empty body `{}` — don't change to DELETE without updating the backend route.
- `YouTubeStatus` has a `connected` boolean (not `authenticated`) — check `content.model.ts` before binding in templates.
- Upload requests carry video metadata (title, description, tags, privacy) — check model types for required fields.
- Method names are short and context-free by design: `getStatus()` / `getAuthUrl()` / `upload()` / `disconnect()` — always qualify with the service instance (`youtubeSvc.upload`, `instagramSvc.upload`).

## What to look for before making changes

1. Always check auth status before showing upload UI — gate the upload button on `status.connected`.
2. The OAuth callback is handled by the backend; the frontend listens via `@HostListener('window:message')` in `HomeComponent`.
3. Both platforms have symmetric method naming — a change to one usually has a parallel on the other.
