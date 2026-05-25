---
description: Work on content generation methods (generate, generateRawContent, chatRefineContent, generateContentOnly)
---

Your task: $ARGUMENTS

## Context

### Angular (frontend)
Service file: `src/app/services/content-generation.service.ts` (`ContentGenerationService`)
Injected in `HomeComponent` as: `private contentGenSvc: ContentGenerationService`
Models file: `src/app/models/content.model.ts`
Base URL: `http://localhost:5001/api`

### C# (backend)
Service file: `src/backend/AIAnimateContentCreation/Services/ContentAiService.cs` (`ContentAiService`)
Controller: `src/backend/AIAnimateContentCreation/Controllers/ContentController.cs`
Registered in `Program.cs` as: `builder.Services.AddScoped<ContentAiService>()`

`ContentAiService` owns: `GenerateAsync`, `GenerateRawContentAsync`, `ChatRefineAsync`, `CompleteAsync`, and all prompt-building helpers (`BuildUserMessage`, `BuildToneInstruction`, `BuildLanguageInstruction`, `SystemPrompt` const).

## Domain: Content Generation

| Angular method | Endpoint | Request | Response |
|---|---|---|---|
| `generate()` | POST `/content/generate` | `{ topic }` | `ContentResponse` |
| `generateRawContent()` | POST `/content/generate-raw` | `ContentRequest` (topic, contentTone, language, customResearchContext) | `RawContentResponse` |
| `chatRefineContent()` | POST `/content/chat-refine` | `ChatRefineRequest` (full message history) | `ChatRefineResponse` |
| `generateContentOnly()` | POST `/content/generate` | `ContentRequest` | `ContentOnlyResponse` (mapped from ContentResponse) |

### Content Generation — method descriptions

- **`generate()`** — The basic single-step content generator. Sends a topic to the backend and receives a fully structured `ContentResponse` (hook, scenes, captions, hashtags, image prompts). Use this for the quickest path from topic to content.

- **`generateRawContent()`** — **Step 1 of the Content-Only flow.** Sends a full `ContentRequest` (topic, tone, language, and optional research context) and gets back plain prose text (`RawContentResponse`) for the user to review before the AI structures it into scenes. Call this before `generateFromOutline()`.

- **`chatRefineContent()`** — Lets the user refine already-generated content through a back-and-forth chat. You must pass the **entire** conversation history each time (all previous messages + the new one), because the backend has no session memory. Returns `ChatRefineResponse` with the updated content.

- **`generateContentOnly()`** — A thin wrapper around `generate()` that uses RxJS `pipe(map(...))` to reshape the `ContentResponse` into a simpler `ContentOnlyResponse`. Use this when the caller only needs the content fields without the full response envelope.

## Key patterns

- `generateRawContent` is Step 1 of the Content-Only flow — returns plain prose for user review before structuring.
- `chatRefineContent` takes **full chat history** in its request so the AI has context across turns.
- `generateContentOnly` is a thin wrapper around `generate` that uses `pipe(map(...))` to shape the response into `ContentOnlyResponse`.
- All Angular methods return `Observable<T>` — subscribe in the component, not in the service.
- On the backend, `ContentAiService.CompleteAsync` is the shared HTTP utility used by `GenerateRawContentAsync` — do not remove it.

## What to look for before making changes

1. Check `content.model.ts` for request/response types before adding new fields.
2. If adding a new endpoint, add it to both the Angular service and `ContentController` + `ContentAiService`.
3. Tone and language options come from the component via `ContentRequest` — the service is a thin HTTP layer.
