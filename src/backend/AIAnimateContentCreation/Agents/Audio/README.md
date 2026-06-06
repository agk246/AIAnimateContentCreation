# Audio Agent

The Audio Agent owns narration audio post-processing:
- Per-file enhancement
- Multi-chunk merge
- Subtitle timeline merge

It exposes `IAudioAgent` so other agents/services can stay orchestration-focused.
