# AI Animate Content Creation

An end-to-end AI-powered video content pipeline — from a news topic or research prompt to a published short/long-form video on YouTube, Instagram, and Facebook. The system orchestrates GPT-4o, stock media APIs, neural TTS, FFmpeg, and a multi-agent backend to automate every stage: research → script → scenes → images → narration → video assembly → social publishing.

---

## Architecture Overview

```
┌─────────────────────────────────────────────────────────────────────┐
│                        Angular 21 Frontend                          │
│  HomeComponent (input/presets)  →  ResultComponent (scene editor)   │
│        ↕ HTTP                         ↕ HTTP                        │
│              VideoService / ContentGenerationService                │
└───────────────────────────────┬─────────────────────────────────────┘
                                │ REST  (http://localhost:5001/api)
┌───────────────────────────────▼─────────────────────────────────────┐
│                     ASP.NET Core 10 Backend                         │
│                                                                     │
│  Controllers                                                        │
│  ├─ VideoController          ├─ ContentController                   │
│  ├─ NewsController           ├─ YouTubeController                   │
│  ├─ InstagramController      └─ FacebookController                  │
│                                                                     │
│  Agents (17)                                                        │
│  ├─ PipelineAgent / VideoPipelineOrchestrator                       │
│  │    ├─ ShortVideoPipeline  (5 stages, 15-25 sec)                  │
│  │    └─ LongVideoPipeline   (8 stages, 30-50 sec)                  │
│  ├─ ContentAgent → SceneAgent → ImageAgent                          │
│  ├─ NarrationAgent → AudioAgent                                     │
│  ├─ ResearchAgent / RagResearchAgent / FactCheckerAgent             │
│  ├─ VideoAgent (FFmpeg assembly, Ken Burns effects)                 │
│  └─ PublishingAgent (YouTube / Instagram / Facebook)                │
│                                                                     │
│  Services                                                           │
│  ├─ OpenAiArtifactService (gpt-4o-mini)                             │
│  ├─ VisionAiService (gpt-4o vision)                                 │
│  ├─ EdgeTtsService (neural TTS, 5 languages)                        │
│  ├─ AssetCacheService (image/video caching)                         │
│  └─ NewsFactExtractionService / NewsFactValidationService           │
│                                                                     │
│  Data (SQLite + EF Core)                                            │
│  └─ RssFeeds / FetchedNews / SavedNews / RagChunks                  │
└─────────────────────────────────────────────────────────────────────┘
        │           │          │           │
   OpenAI API   Pexels/     EdgeTTS    YouTube /
   (GPT-4o)    Unsplash/              Instagram /
               Pixabay/               Facebook
               Pollinations           Graph APIs
```

---

## Key Features

- **One-prompt pipeline** — enter a topic and get a complete narrated video with synchronized images
- **Two content paths** — Short video (Reels/Shorts, 15-25 sec) or Long video (YouTube explainer, 30-50 sec)
- **News → Video** — fetch from RSS feeds, run deep research with RAG, and auto-generate fact-checked content
- **Reference image** — upload a style reference image to guide the visual aesthetic of all scenes
- **Multi-language TTS** — English, Telugu, Hindi, Tamil, and Tenglish (Telugu+English) via Edge TTS or OpenAI voice
- **Scene-level editing** — regenerate individual scene images, upload custom images, reorder, add, or delete scenes
- **Fact verification** — automated claim extraction and cross-referencing against research sources
- **Multi-platform publishing** — direct OAuth-based upload to YouTube, Instagram, and Facebook from the app
- **Preset styles** — AI News Reel, Studio 3D, Cinematic, AI/NET Education with matching visual and audio treatment
- **Brand customization** — logo watermark, primary/accent color injection, custom channel name

---

## Screenshots

> 📸 _Add screenshots to `docs/screenshots/` and update the paths below — capture these key screens for the strongest first impression:_

| Screen | Description |
|---|---|
| `docs/screenshots/home.png` | Home screen — topic input, preset selection, voice/tone/ratio controls |
| `docs/screenshots/scene-editor.png` | Result/scene editor — narration text, generated images, regenerate controls |
| `docs/screenshots/video-player.png` | Final assembled video playback with brand watermark |
| `docs/screenshots/news-library.png` | News tab — fetched articles ready for deep research |
| `docs/screenshots/publish.png` | Publish dialog — YouTube / Instagram / Facebook upload status |

```markdown
![Home screen](docs/screenshots/home.png)
![Scene editor](docs/screenshots/scene-editor.png)
![Video player](docs/screenshots/video-player.png)
```

---

## Technology Stack

| Layer | Technology |
|---|---|
| Frontend | Angular 21, TypeScript 5.9, Tailwind CSS 4, RxJS 7.8, Angular Signals |
| Backend | C# 13, ASP.NET Core 10, Entity Framework Core 9 |
| Database | SQLite 3 (via EF Core) |
| AI / LLM | OpenAI GPT-4o-mini (text), GPT-4o (vision) |
| TTS | Microsoft Edge TTS (cloud), Windows SAPI (offline), OpenAI TTS |
| Video | FFmpeg (encoding, Ken Burns pan/zoom, transitions, watermarks) |
| Images | Pexels, Unsplash, Pixabay, Openverse (stock) + Pollinations AI (generated) |
| Research | Google News, HackerNews, DuckDuckGo, Wikipedia, RSS feeds |
| RAG | Custom embedding pipeline with SQLite vector storage |
| Publishing | YouTube Data API v3, Instagram Graph API, Facebook Graph API |
| Browser automation | Playwright |
| Testing | Vitest + jsdom |

---

## Prerequisites

| Requirement | Version |
|---|---|
| .NET SDK | 10.0+ |
| Node.js | 22+ |
| npm | 11+ |
| FFmpeg | Latest (added to PATH or configured path) |
| Angular CLI | 21+ (`npm install -g @angular/cli`) |

---

## Setup

### 1. Clone the repository

```bash
git clone https://github.com/agk246/AIAnimateContentCreation.git
cd AIAnimateContentCreation
```

### 2. Configure environment variables

Copy the development settings template and fill in your API keys:

```bash
cp src/backend/AIAnimateContentCreation/appsettings.Development.example.json \
   src/backend/AIAnimateContentCreation/appsettings.Development.json
```

Set the following environment variables (or add them to `appsettings.Development.json`):

```bash
# Required
OPENAI_API_KEY=sk-...

# Stock media (at least one recommended)
Unsplash__AccessKey=...
Pexels__ApiKey=...
Pixabay__ApiKey=...

# Social publishing (optional — only needed for upload features)
YouTube__ClientId=...
YouTube__ClientSecret=...
Instagram__AppId=...
Instagram__AppSecret=...
Facebook__AppId=...
Facebook__AppSecret=...
```

### 3. Configure FFmpeg path

Edit `src/backend/AIAnimateContentCreation/appsettings.json` and set:

```json
{
  "FFmpeg": {
    "Path": "C:\\path\\to\\ffmpeg.exe"
  }
}
```

Or ensure `ffmpeg` is on your system PATH.

### 4. Install frontend dependencies

```bash
npm install
```

### 5. Restore backend packages

```bash
cd src/backend/AIAnimateContentCreation
dotnet restore
```

### 6. Apply database migrations

```bash
dotnet ef database update
```

---

## Running the Application

### Start the backend

```bash
cd src/backend/AIAnimateContentCreation
dotnet run
# API available at http://localhost:5001
```

### Start the frontend

In the project root:

```bash
ng serve
# UI available at http://localhost:4200
```

### Run frontend tests

```bash
ng test
```

---

## Usage

### Flow 1 — Quick video from topic

1. Open `http://localhost:4200`
2. Enter a topic (e.g., `"Latest breakthroughs in quantum computing"`)
3. Select voice language, content tone, video ratio, and a style preset
4. Click **Generate** — the pipeline runs: research → script → scenes → images → audio → video
5. Review scene cards; click **Regenerate** on any image to swap it
6. Click **Assemble Video** to produce the final `.mp4`
7. Download or click **Publish** to push to YouTube / Instagram / Facebook

### Flow 2 — Two-step content refinement

1. Click **Generate Content Only**
2. Chat-refine the generated prose until satisfied
3. Click **Accept** → the app extracts key points and builds a scene outline
4. Approve the outline, then click **Generate from Outline**
5. Continue to image/audio generation as in Flow 1

### Flow 3 — News to video

1. Open the **News** tab and browse fetched articles (populated from configured RSS feeds)
2. Select an article and click **Deep Research**
3. Choose a content path: News Report, Tech Analysis, or Educational Scenes
4. The pipeline generates fact-checked scenes from the article and research context
5. Continue to assembly and publishing as in Flow 1

### Flow 4 — Reference image style

1. Upload a reference image (e.g., a screenshot of your existing brand style)
2. Enter the content text or topic
3. Click **Generate from Reference** — all scene images follow the detected visual style
4. Proceed to assembly

---

## Project Structure

```
AIAnimateContentCreation/
├── src/
│   ├── app/                            # Angular frontend
│   │   ├── components/
│   │   │   ├── home/                   # Main input UI
│   │   │   ├── result/                 # Scene editor
│   │   │   └── video-player/           # Playback component
│   │   ├── services/                   # API client services
│   │   └── models/                     # TypeScript interfaces
│   └── backend/
│       └── AIAnimateContentCreation/
│           ├── Agents/                 # 17 AI agent modules
│           │   ├── PipelineAgent.cs
│           │   ├── ContentAgent.cs
│           │   ├── SceneAgent.cs
│           │   ├── VideoAgent.cs
│           │   ├── ImageAgent.cs
│           │   ├── NarrationAgent.cs
│           │   ├── ResearchAgent.cs
│           │   ├── RagResearchAgent.cs
│           │   ├── FactCheckerAgent.cs
│           │   └── PublishingAgent.cs
│           ├── Controllers/            # REST API controllers
│           ├── Services/               # Business logic & integrations
│           ├── Models/                 # DTOs and domain models
│           ├── Data/                   # EF Core DbContext
│           └── wwwroot/
│               ├── generated/          # Session-scoped output (videos, images)
│               └── brand/              # Logo and brand assets
├── package.json                        # Frontend deps
├── angular.json                        # Angular CLI config
└── appsettings.json                    # Backend config (no secrets)
```

---

## API Reference

| Endpoint | Description |
|---|---|
| `POST /api/video/prepare` | Start a new video session from topic |
| `POST /api/video/prepare-script` | Generate script only |
| `POST /api/video/generate-assets` | Fetch images + generate audio for scenes |
| `POST /api/video/assemble` | Run FFmpeg assembly → produce `.mp4` |
| `POST /api/video/regenerate-image` | Swap image for a single scene |
| `POST /api/video/add-scene` | Insert a new scene into the session |
| `GET  /api/video/latest-session` | Retrieve the most recent session data |
| `POST /api/content/generate-raw` | Generate raw prose from topic |
| `POST /api/content/chat-refine` | Chat-based content refinement |
| `POST /api/content/extract-key-points` | Extract scene key points from content |
| `POST /api/content/generate-outline` | Build a scene outline |
| `POST /api/content/generate-from-outline` | Expand outline to full scenes |
| `POST /api/news/fetch` | Fetch and cache news from RSS sources |
| `GET  /api/news/library` | List saved articles |
| `POST /api/youtube/upload` | Upload assembled video to YouTube |
| `POST /api/instagram/upload` | Upload assembled video to Instagram |
| `POST /api/facebook/upload` | Upload assembled video to Facebook |

---

## Social Publishing Setup

### YouTube

1. Create a project in [Google Cloud Console](https://console.cloud.google.com)
2. Enable **YouTube Data API v3**
3. Create OAuth 2.0 credentials (Web app), add `http://localhost:5001/api/youtube/callback` as redirect URI
4. Set `YouTube__ClientId` and `YouTube__ClientSecret` environment variables
5. In the app, click **Connect YouTube** — complete OAuth in the browser popup

### Instagram / Facebook

1. Create a Meta app at [developers.facebook.com](https://developers.facebook.com)
2. Add **Instagram Graph API** and **Facebook Pages API** products
3. Set the redirect URI to `http://localhost:5001/api/instagram/callback` (or `/facebook/callback`)
4. Set `Instagram__AppId`, `Instagram__AppSecret`, `Facebook__AppId`, `Facebook__AppSecret`
5. In the app, click **Connect Instagram** or **Connect Facebook**

---

## Sample Output

The pipeline produces session-scoped outputs in `wwwroot/generated/{sessionId}/`:

```
{sessionId}/
├── scene_1.mp4          # Individual scene clip (image + pan/zoom + audio)
├── scene_2.mp4
├── scene_3.mp4
├── scene_1_img.jpg      # Source image for scene
├── scene_1_audio.mp3    # Edge TTS narration
└── final_output.mp4     # Assembled video with transitions and watermark
```

**Short video** (9:16 Reels format): 15-25 sec, 5 scenes, 1080×1920  
**Long video** (16:9 YouTube format): 30-50 sec, 8 scenes, 1920×1080

Typical generation time: ~45-90 seconds end-to-end for a short video (depending on image provider latency and TTS speed).

---

## Configuration Reference

`appsettings.json` (non-secret fields shown):

```json
{
  "FFmpeg": {
    "Path": "ffmpeg"
  },
  "OpenAI": {
    "TextModel": "gpt-4o-mini",
    "VisionModel": "gpt-4o-mini",
    "ImageModel": "unsplash",
    "VoiceModel": "edge-tts",
    "MaxTokens": 8192
  },
  "Brand": {
    "ChannelName": "Your Channel Name",
    "LogoPath": "wwwroot/brand/logo.png",
    "PrimaryColor": "0x6d28d9",
    "AccentColor": "0xfbbf24"
  }
}
```

**`ImageModel`** options: `unsplash`, `pexels`, `pixabay`, `openverse`, `pollinations`  
**`VoiceModel`** options: `edge-tts`, `sapi`, `openai`

---

## Contributing

1. Fork the repo and create a feature branch off `master`
2. Run `ng test` and confirm the backend builds with `dotnet build` before submitting
3. Open a pull request — describe the problem solved and include a before/after if it affects the UI
