# AGENTS Rules (Research)

- Keep controller dependencies on agent contracts, not concrete services.
- Keep business logic in agent service classes; controllers should stay thin.
- Preserve API request/response behavior unless explicitly changing contracts.
- Add or update SKILL.md, README.md, and FLOW.md when behavior changes.
- Put interfaces and DTOs in Contracts/.

## Research Quality Rules

- Always separate facts, assumptions, and AI-generated suggestions.
- Do not invent sources, statistics, URLs, or claims.
- Store citations/source links when research output is used for content generation.
- Prefer recent and trusted sources for news or trending topics.
- Mark stale or unverified information clearly.

## Agent Design Rules

- Agents should decide, validate, and plan.
- Services should execute external calls, database writes, file operations, and API requests.
- Keep agent outputs strongly typed with DTOs.
- Avoid returning raw LLM text directly to controllers.
- Add validation before passing research results to Scene, Script, or Video agents.


## Agent Dependency Rules

- ResearchAgent is the source of truth for factual content.
- SceneAgent consumes validated research only.
- ScriptAgent consumes approved scenes only.
- VideoAgent consumes approved scenes and narration only.
- QaAgent validates outputs before publishing.
- PublishingAgent only publishes content approved by QaAgent.

## Logging & Error Rules

- Log agent step name, topic, model used, retry count, and failure reason.
- Never log API keys, tokens, prompts with secrets, or user private data.
- Use fallback behavior when research fails.
- Return clear error messages, not raw exceptions.

## Testing Rules

- Add unit tests for source ranking, fact extraction, and fallback behavior.
- Mock LLM, search, and external API calls.
- Test empty results, outdated results, duplicate sources, and hallucinated claims.

## Confidence Rules

- Every ResearchResult must include source confidence: High, Medium, or Low.
- Low-confidence research must not be passed directly to SceneAgent.
- Facts must include source URL when available.
- Separate confirmed facts, assumptions, and generated insights.