---
description: Work on AI artifact generation (SVG diagrams, HTML cards, JSON, plain text) via OpenAiArtifactService
---

Your task: $ARGUMENTS

## Context

### C# (backend)
Service file: `src/backend/AIAnimateContentCreation/Services/OpenAiArtifactService.cs` (`OpenAiArtifactService`)
Registered in `Program.cs` as: `builder.Services.AddScoped<OpenAiArtifactService>()`
Uses: OpenAI API (`OpenAI:ApiKey`, `OpenAI:TextModel`, `OpenAI:ApiUrl` from config)

> **Note**: This service was originally named `ClaudeService` and backed by the Anthropic API.
> It was temporarily redirected to OpenAI. When Claude AI integration is needed, a new
> `ClaudeService.cs` will be created and this service will remain for OpenAI artifact generation.

## Methods

| Method | Purpose | Default max tokens |
|---|---|---|
| `GenerateAsync(systemPrompt, userPrompt, maxTokens)` | Plain-text generation (narration, scripts, prose) | 8192 |
| `GenerateJsonAsync<T>(systemPrompt, userPrompt, maxTokens)` | Structured JSON output using `response_format: json_object` | 8192 |
| `GenerateSvgAsync(description, widthPx, heightPx)` | Self-contained SVG diagram for 9:16 video frames | 4096 |
| `GenerateHtmlAsync(description)` | Self-contained HTML card/overlay for Reels/Shorts | 2048 |

### Method descriptions

- **`GenerateAsync(systemPrompt, userPrompt, maxTokens)`** — The base method. Sends a system prompt and user prompt to the OpenAI API and returns the raw response text. Used for any free-form text generation: narration scripts, prose summaries, descriptions. All other methods in this service build on top of this one. Max tokens defaults to 8192.

- **`GenerateJsonAsync<T>(systemPrompt, userPrompt, maxTokens)`** — Same as `GenerateAsync` but adds `response_format: { type: "json_object" }` to the request, forcing the model to return valid JSON. The response is deserialized into type `T`. Use this when you need structured data (e.g., a list of scenes or a content schema) instead of prose. Max tokens defaults to 8192.

- **`GenerateSvgAsync(description, widthPx, heightPx)`** — Asks the AI to produce a complete, self-contained SVG image based on the description. The dimensions are passed in pixels to target a 9:16 vertical video frame. The method strips any extra text the model adds and returns only the `<svg>…</svg>` block. Max tokens is 4096.

- **`GenerateHtmlAsync(description)`** — Asks the AI to produce a self-contained HTML snippet (a card or overlay) suitable for use as a visual element in a Reel or Short. Returns the HTML string directly. Max tokens is 2048 because these snippets are intentionally small.

## Key patterns

- Uses the named `"OpenAI"` `HttpClient` (5-minute timeout, registered in `Program.cs`).
- `GenerateJsonAsync<T>` adds `response_format: { type: "json_object" }` — OpenAI enforces valid JSON output.
- `GenerateSvgAsync` extracts the `<svg>…</svg>` block from the response in case the model adds extra text.
- Config keys: `OpenAI:ApiKey` (or env `OPENAI_API_KEY`), `OpenAI:TextModel` (default `gpt-4o`), `OpenAI:ApiUrl`.

## What to look for before making changes

1. If switching back to Claude, create a new `ClaudeService.cs` using the Anthropic `/v1/messages` endpoint — do not modify this file.
2. `GenerateAsync` is the base method; the other three call it or replicate the pattern.
3. Any pipeline service that currently injects `OpenAiArtifactService` will need its constructor updated when you split to a separate `ClaudeService`.
