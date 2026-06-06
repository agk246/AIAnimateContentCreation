# Research Agent

## Purpose
The Research Agent is responsible for gathering and structuring external context used by content and video generation flows.

## Responsibilities
- Run multi-source topic research and return compact `ResearchResult`.
- Fetch and parse single URLs into reusable context (`UrlFetchResult`).
- Fetch Open Graph images from source URLs for source-grounded visuals.
- Fetch and rank live news items for UI and cached-news flows.

## Contract
- Interface: `Contracts/IResearchAgent.cs`
- Implementation: `ResearchAgentService.cs`

## Notes
- Keep controllers and pipelines dependent on `IResearchAgent`, not the concrete class.
- This is the reference pattern for future agents (`Content`, `Scene`, `Video`, etc.).
