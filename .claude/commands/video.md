---
description: Work on the video pipeline (prepareVideo, prepareScript, generateAssets, regenerateImage, uploadImage, addScene, assembleVideo, downloadImages, getLatestSession, generateReferenceImage, prepareFromReferenceImage)
---

Your task: $ARGUMENTS

## Context

### Angular (frontend)
Service file: `src/app/services/video.service.ts` (`VideoService`)
Injected in `HomeComponent` as: `private videoSvc: VideoService`
Models file: `src/app/models/content.model.ts`
Base URL: `http://localhost:5001/api`

### C# (backend)
Controller: `src/backend/AIAnimateContentCreation/Controllers/VideoController.cs`
Injects: `VisionAiService`, `ResearchAgentService`, `ImageGenerationService`, `VoiceNarrationService`, `VideoCreationService`, `ImageSessionStore`, `VideoPipelineOrchestrator`
Pipeline: `src/backend/AIAnimateContentCreation/Services/Pipeline/VideoPipelineOrchestrator.cs`

## Domain: Video Pipeline

### One-step flow
| Method | Endpoint | Description |
|---|---|---|
| `prepareVideo()` | POST `/video/prepare` | Script + scene plan + images + audio in one call |

### Two-step flow (preferred for previewing)
| Step | Method | Endpoint | Description |
|---|---|---|---|
| 1 | `prepareScript()` | POST `/video/prepare-script` | Script + scene plan only (placeholder images, no audio) |
| 2 | `generateAssets(sessionId)` | POST `/video/generate-assets` | AI images + audio for all scenes |

### Scene management (post-prepare)
| Method | Endpoint | Input | Description |
|---|---|---|---|
| `regenerateImage(sessionId, sceneIndex)` | POST `/video/regenerate-image` | JSON | Fresh AI image for one scene |
| `uploadImage(sessionId, sceneIndex, file)` | POST `/video/upload-image` | `FormData` | Replace scene image with user file |
| `addScene(sessionId, narration, file?)` | POST `/video/add-scene` | `FormData` | Add a custom scene |
| `downloadImages(sessionId)` | GET `/video/download-images/:id` | — | Returns `Blob` (ZIP) |

### Assembly
| Method | Endpoint | Description |
|---|---|---|
| `assembleVideo(sessionId, keepSceneIndices?)` | POST `/video/assemble` | Encode clips + concatenate final video |
| `getLatestSession()` | GET `/video/latest-session` | Restore last session on page load |

### Reference images
| Method | Endpoint | Description |
|---|---|---|
| `generateReferenceImage(prompt)` | POST `/video/generate-reference-image` | Generate a reference image from a prompt |
| `prepareFromReferenceImage(form)` | POST `/video/prepare-from-reference-image` | Prepare video using a reference image |

---

### Method descriptions

**One-step flow**

- **`prepareVideo()`** — Does everything in a single call: generates the script, builds the scene plan, creates AI images for each scene, and generates audio narration. Use this when you want the full result immediately. Slower than the two-step flow because it waits for all assets before returning.

**Two-step flow**

- **`prepareScript()`** — **Step 1.** Generates the script and scene plan with placeholder images and no audio. Returns quickly so the user can review and edit scenes before committing to full asset generation. Returns a `PrepareResponse` with a `sessionId` — save this, every subsequent call needs it.

- **`generateAssets(sessionId)`** — **Step 2.** Takes the `sessionId` from Step 1 and generates all AI images and audio narration for every scene. Call this only after the user has reviewed the script.

**Scene management**

- **`regenerateImage(sessionId, sceneIndex)`** — Requests a fresh AI-generated image for one specific scene (0-based index). The old image is replaced. Returns `RegenerateImageResponse`. Use when the user dislikes the current scene image.

- **`uploadImage(sessionId, sceneIndex, file)`** — Replaces the image for one scene with a file the user selects from their device. Uses `FormData` — do NOT set `Content-Type` manually. Returns `RegenerateImageResponse` (same type as `regenerateImage`).

- **`addScene(sessionId, narration, file?)`** — Appends a brand-new custom scene to the session. Requires narration text; an image file is optional (a placeholder is used if omitted). Uses `FormData`. The new scene is added at the end.

- **`downloadImages(sessionId)`** — Downloads all scene images for the session as a single ZIP file. The Angular service uses `responseType: 'blob'` — the component creates a temporary object URL and triggers a browser download link.

**Assembly**

- **`assembleVideo(sessionId, keepSceneIndices?)`** — Encodes every scene clip and concatenates them into a final video file. Pass `keepSceneIndices` (array of 0-based indices) to exclude unwanted scenes; omit the field entirely (not `null`) to include all scenes. This is the last step before upload.

- **`getLatestSession()`** — Retrieves the most recent session data from the backend so the UI can restore its state after a page refresh. Call this on component init. Returns the same structure as `prepareScript()`.

**Reference images**

- **`generateReferenceImage(prompt)`** — Generates a single image from a text prompt to use as a visual style reference. The user approves this image before starting the full video prepare flow.

- **`prepareFromReferenceImage(form)`** — Starts the video pipeline using a reference image as the visual style guide for all generated scenes. Sends `FormData`. Returns the same `PrepareResponse` (including `sessionId`) as `prepareScript()`.

## Key patterns

- **FormData methods**: `uploadImage`, `addScene` — use `new FormData()` and `form.append()`. Do NOT set `Content-Type` manually.
- **`assembleVideo`** accepts optional `keepSceneIndices` to trim scenes. Omit the field entirely (not null) when keeping all scenes.
- `regenerateImage` and `uploadImage` both return `RegenerateImageResponse` — same type, different source.
- `downloadImages` uses `responseType: 'blob'` — the component creates an object URL and triggers a download link.
- **IMPORTANT**: Do not modify image generation routing or Pollinations/Pexels call logic without an explicit user request.
- Image analysis in `VideoController` uses `VisionAiService.AnalyzeImageAsync` (not `ContentAiService`).

## What to look for before making changes

1. The `sessionId` comes from `PrepareResponse` — always read it from the prepare/prepare-script call result.
2. Check whether the component uses the one-step or two-step flow before adding to it.
3. Scene index is 0-based and must match the backend's scene array.
