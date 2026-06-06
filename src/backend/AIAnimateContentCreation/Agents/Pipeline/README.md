# Pipeline Agent

`PipelineAgentService` is the controller-facing entrypoint for the video planning pipeline.

It delegates to `VideoPipelineOrchestrator`, which routes to short or long pipeline modes based on request settings.
