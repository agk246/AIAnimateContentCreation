# Pipeline Agent Flow

1. Receive pipeline run request.
2. Route to short or long orchestration path by `VideoMode`.
3. Execute stage chain in order.
4. Assemble final content and metadata.
5. Return `PipelineContext` for downstream generation and publishing.
