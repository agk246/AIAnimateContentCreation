# AGENTS Rules (Content)

- Keep controller dependencies on agent contracts, not concrete services.
- Keep business logic in agent service classes; controllers should stay thin.
- Preserve API request/response behavior unless explicitly changing contracts.
- Add or update SKILL.md, README.md, and FLOW.md when behavior changes.
- Put interfaces and DTOs in Contracts/.
