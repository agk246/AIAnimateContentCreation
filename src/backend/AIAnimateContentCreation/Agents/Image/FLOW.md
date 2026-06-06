# Image Agent Flow

1. Receive generation request.
2. Choose primary provider from model.
3. Fetch and validate image.
4. Retry via fallback providers when invalid/failed.
5. Save output and cache for reuse.
