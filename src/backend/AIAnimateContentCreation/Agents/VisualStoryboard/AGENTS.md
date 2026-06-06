# Visual Storyboard Agent Rules

- Keep scene intent explicit: each scene must define `visualType` and `visualIntent`.
- Keep stock queries short and camera-visible.
- Keep AI prompts descriptive and aligned to narration.
- Prefer deterministic behavior over hidden randomness for reproducibility.
- Controllers should call `IVisualStoryboardAgent` only.

