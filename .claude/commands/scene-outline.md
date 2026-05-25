---
description: Work on the scene outline flow (extractKeyPoints, generateOutline, generateFromOutline, refineScene)
---

Your task: $ARGUMENTS

## Context

### Angular (frontend)
Service file: `src/app/services/scene-outline.service.ts` (`SceneOutlineService`)
Injected in `HomeComponent` as: `private outlineSvc: SceneOutlineService`
Models file: `src/app/models/content.model.ts`
Base URL: `http://localhost:5001/api`

### C# (backend)
Service file: `src/backend/AIAnimateContentCreation/Services/SceneAiService.cs` (`SceneAiService`)
Controller: `src/backend/AIAnimateContentCreation/Controllers/ContentController.cs`
Registered in `Program.cs` as: `builder.Services.AddScoped<SceneAiService>()`

`SceneAiService` owns: `ExtractKeyPointsAsync`, `GenerateOutlineAsync`, `RefineSceneAsync`, and a private `CompleteAsync` HTTP helper (identical to the one in `ContentAiService` — intentionally duplicated to keep services independent).

## Domain: Scene Outline Flow

This is a multi-step pipeline for building structured scene content from raw text.

| Step | Angular method | Endpoint | Request | Response |
|---|---|---|---|---|
| 1 | `extractKeyPoints()` | POST `/content/extract-key-points` | `{ topic, content }` | `{ key_points: string[] }` |
| 2 | `generateOutline()` | POST `/content/generate-outline` | `GenerateOutlineRequest` | `GenerateOutlineResponse` |
| 3 | `generateFromOutline()` | POST `/content/generate-from-outline` | `GenerateFromOutlineRequest` | `ContentOnlyResponse` |
| — | `refineScene()` | POST `/content/refine-scene` | `RefineSceneRequest` | `RefineSceneResponse` |

### Scene Outline — method descriptions

- **`extractKeyPoints()`** — **Step 1.** Reads the raw content text and the topic, then asks the AI to pull out the most important bullet points. Returns `{ key_points: string[] }`. These key points feed directly into Step 2 as the basis for the outline.

- **`generateOutline()`** — **Step 2.** Takes the key points from Step 1 (plus topic and other settings in `GenerateOutlineRequest`) and asks the AI to produce a structured scene outline. Returns `GenerateOutlineResponse` which contains the ordered scene plan.

- **`generateFromOutline()`** — **Step 3.** Takes the completed outline from Step 2 and generates the full structured content (`ContentOnlyResponse` — hook, scenes, captions, hashtags, image prompts). On the backend this calls `ContentAiService.GenerateAsync` with the outline injected as a `REQUIRED SCENE PLAN` inside the research context.

- **`refineScene()`** — **Standalone, not part of the pipeline steps.** After content is fully generated, use this to re-generate or improve a single specific scene. Pass the scene index and any refinement instructions in `RefineSceneRequest`. Returns `RefineSceneResponse` with the updated scene only.

## Key patterns

- Steps must run in order: extract key points → generate outline → generate from outline.
- `refineScene` is a standalone call — it refines a single scene post-generation, independent of the pipeline steps.
- All requests/responses are typed in `content.model.ts` — check there before adding new fields.
- `generateFromOutline` in `ContentController` calls `ContentAiService.GenerateAsync` (not `SceneAiService`) — it injects the outline as a `REQUIRED SCENE PLAN` inside the research context string.

## What to look for before making changes

1. Trace the full flow in the component to understand which step's output feeds the next.
2. Don't skip step order — the backend expects each prior step's output.
3. If adding a new outline step, update the Angular service, `ContentController`, and `SceneAiService`.
