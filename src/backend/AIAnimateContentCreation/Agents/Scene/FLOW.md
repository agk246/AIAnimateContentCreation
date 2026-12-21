# Scene Agent Flow

1. Controller receives request.
2. Controller calls $a agent contract.
3. Outline requests carry selected key points plus scene count, target duration, video mode, and ratio.
4. Agent implementation builds a constrained prompt and normalizes the model result to the requested screen count.
5. Agent returns normalized result.
6. Controller maps result to API response.

The optional outline templates are News, Explainer, and Story. Omitted and retired template values use the general outline.
