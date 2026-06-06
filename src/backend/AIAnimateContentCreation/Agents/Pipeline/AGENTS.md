# Pipeline Agent Rules

- Controllers should call `IPipelineAgent`, not concrete pipeline services.
- Keep stage orchestration in `Agents/Pipeline/*` and keep helpers in `Agents/Pipeline/Internal/*`.
- Keep external contract types in `Contracts/`.
