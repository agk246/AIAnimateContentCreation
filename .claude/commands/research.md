---
description: Work on research and analysis methods (deepResearch, fetchUrlContent, analyzeImage, reference images)
---

Your task: $ARGUMENTS

## Context

### Angular (frontend)
Service file: `src/app/services/research.service.ts` (`ResearchService`)
Injected in `HomeComponent` as: `private researchSvc: ResearchService`
Models file: `src/app/models/content.model.ts`
Base URL: `http://localhost:5001/api`

### C# (backend)
- **Image analysis**: `src/backend/AIAnimateContentCreation/Services/VisionAiService.cs` (`VisionAiService`) — calls GPT-4o Vision
- **Research & URL scraping**: `src/backend/AIAnimateContentCreation/Services/ResearchAgentService.cs` (`ResearchAgentService`)
- **Controller**: `src/backend/AIAnimateContentCreation/Controllers/NewsController.cs`
  - `NewsController` injects `VisionAiService` (for `/news/analyze-image`) and `ResearchAgentService` (for `/news/deep-research`, `/news/fetch-url`, `/news/latest`)
- Both registered in `Program.cs` as scoped services.

## Domain: Research & Analysis

| Angular method | Endpoint | Input | Response | Backend handler |
|---|---|---|---|---|
| `deepResearch(topic)` | POST `/news/deep-research` | `{ topic }` | `DeepResearchResponse` | `ResearchAgentService.ResearchAsync` |
| `fetchUrlContent(url)` | POST `/news/fetch-url` | `{ url }` | `UrlFetchResult` | `ResearchAgentService.FetchUrlContentAsync` |
| `analyzeImage(file)` | POST `/news/analyze-image` | `FormData` | `ImageAnalysisResult` | `VisionAiService.AnalyzeImageAsync` |

### Research & Analysis — method descriptions

- **`deepResearch(topic)`** — Runs a comprehensive multi-source research pass on the given topic. The backend queries Google News, HackerNews, DuckDuckGo, and Wikipedia, then synthesises the results into a context summary. **This is slow** — always show a loading indicator before subscribing. The result's `context` string is used as `customResearchContext` in a `ContentRequest`. Returns `DeepResearchResponse`: `{ context, facts_found, sources, urls }`.

- **`fetchUrlContent(url)`** — Downloads and parses the HTML of a given URL, extracts the readable article text, and returns it as a `UrlFetchResult`. Use this when the user pastes a link they want the AI to read. The result feeds into `customResearchContext` on `ContentRequest`. Returns `null` (backend 400) if the page blocks scrapers or requires login.

- **`analyzeImage(file)`** — Uploads an image file (JPEG/PNG/GIF/WebP, max 20 MB) using `FormData` with field name `"file"` and sends it to GPT-4o Vision via `VisionAiService`. Returns `ImageAnalysisResult` describing what the AI sees in the image. Do not set `Content-Type` manually — the browser sets the multipart boundary automatically.

## Domain: Reference Images (in VideoService on the frontend)

| Angular method | Endpoint | Backend handler |
|---|---|---|
| `generateReferenceImage(prompt)` | POST `/video/generate-reference-image` | `VideoController` |
| `prepareFromReferenceImage(form)` | POST `/video/prepare-from-reference-image` | `VideoController` |

### Reference Images — method descriptions

- **`generateReferenceImage(prompt)`** — Generates a single reference image from a text prompt using the image generation pipeline. The result is shown to the user as a style reference before preparing a full video. Lives in `VideoService` / `videoSvc`, not `ResearchService`.

- **`prepareFromReferenceImage(form)`** — Starts the video prepare pipeline using an uploaded or generated reference image as the visual style guide for all scenes. Sends `FormData`. Returns the same `PrepareResponse` as the normal prepare flow, including a `sessionId` needed for subsequent steps.

Note: Reference image methods live in `VideoService` / `videoSvc` on the Angular side, not `ResearchService`.

## Key patterns

- `analyzeImage` uses `FormData` with a single `file` field. On the backend, `VisionAiService` handles this — it calls GPT-4o Vision via the OpenAI API.
- `deepResearch` is slow (multi-source: Google News + HackerNews + DuckDuckGo + Wikipedia); show a loading state before subscribing.
- `fetchUrlContent` result feeds into `customResearchContext` on `ContentRequest` — trace that data path if changing either method.
- **IMPORTANT**: Do not modify `VisionAiService.AnalyzeImageAsync` or reference image routing without an explicit user request.

## What to look for before making changes

1. `UrlFetchResult` and `ImageAnalysisResult` types live in `content.model.ts`.
2. `deepResearch` result feeds into `customResearchContext` on `ContentRequest` — trace that data path if changing either method.
3. `VisionAiService` is also injected in `VideoController` — changes to `AnalyzeImageAsync` affect both controllers.
