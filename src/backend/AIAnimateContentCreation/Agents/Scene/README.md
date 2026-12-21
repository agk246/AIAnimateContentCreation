# Scene Agent

## What this agent does
This agent owns the Scene domain logic and exposes a stable contract for controllers and pipelines.

## Entry points
- Contract(s): Contracts/
- Implementation: *AgentService.cs
- Outline generation accepts scene count, target duration, video mode, and ratio so approved screen outlines match the user's render settings.

## Boundaries
- Controllers call the agent interface.
- Internal implementation can evolve without changing controller code.

The optional outline templates are News, Explainer, and Story. Omitted and retired template values use the general outline.
