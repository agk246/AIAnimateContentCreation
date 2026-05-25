# Brand Assets

Place your logo file here as **`logo.png`**.

## Requirements
- Format: PNG with **transparency** (alpha channel)
- Recommended size: **320×320 px** minimum (will be scaled down to `LogoWidthPx` in config)
- Background: transparent so it blends over any scene

## Configuration (`appsettings.json`)
```json
"Brand": {
  "ChannelName": "AI Learn",          // Channel name shown bottom-left every scene
  "LogoPath": "wwwroot/brand/logo.png", // Path to your logo PNG
  "PrimaryColor": "0x6d28d9",         // Bottom bar color (hex, FFmpeg format)
  "AccentColor":  "0xfbbf24",         // Accent line + channel name color
  "SubtitleFontSize": 36,             // Subtitle text size
  "LogoOpacity": 0.85,                // 0.0 – 1.0
  "LogoWidthPx": 160                  // Logo width in pixels (height auto-scaled)
}
```

## Logo placement on video
```
┌─────────────────────────────┐
│                    [LOGO]   │  ← top-right, 24px margin
│                             │
│       (scene content)       │
│                             │
├─────────────────────────────┤  ← accent line
│ AI Learn        subtitle    │  ← brand bar (primary color, semi-transparent)
│                 text here   │
└─────────────────────────────┘
```
