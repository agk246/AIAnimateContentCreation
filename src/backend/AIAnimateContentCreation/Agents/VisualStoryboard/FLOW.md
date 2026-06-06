# Visual Storyboard Flow

1. Receive `ContentResponse`, `topic`, and `tone`.
2. Iterate scene-by-scene in order.
3. Classify `visualType` from scene language and role.
4. Build:
   - `visualIntent`
   - `stockSearchQuery`
   - `aiImagePrompt`
   - `screenText`
5. Attach motion and transition hints.
6. Return `VisualStoryboardResponse` for downstream asset/video stages.

