# Narration Agent Flow

1. Receive `NarrationGenerateRequest` from caller.
2. Split text into sentence chunks.
3. Generate chunk audio via configured TTS provider.
4. Enhance each chunk.
5. Merge chunks and subtitle sidecars.
6. Return final narration audio path.
