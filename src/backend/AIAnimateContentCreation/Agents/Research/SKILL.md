# Agent Skill: Research

## Mission
Gather reliable external context for a topic and produce structured research artifacts used by downstream agents.

## Inputs
- `topic`
- optional cancellation token

## Outputs
- `ResearchResult` (context, fact count, sources, urls)
- `UrlFetchResult` for single URL fetch
- ranked `NewsItem[]` for live news flows

## Core Responsibilities
- Collect from multiple sources in parallel.
- Deduplicate and classify facts.
- Build compact context for content generation.
- Persist fetched-news cache for UI recovery.

## Guardrails
- Respect timeouts and cancellation.
- Return safe empty result on source failure.
- Avoid leaking raw HTML; return cleaned text only.

## Handoffs
- To `Content` agent: research context block.
- To `Video` agent: ranked news items and source URLs.

## Validation Checklist
Before returning ResearchResult:
- Remove duplicate facts.
- Check source quality.
- Mark outdated content.
- Include source URLs.
- Return safe empty result if research fails.