---
description: Work on news management and RSS feed methods
---

Your task: $ARGUMENTS

## Context

### Angular (frontend)
Service file: `src/app/services/news.service.ts` (`NewsService`)
Injected in `HomeComponent` as: `private newsSvc: NewsService`
Models file: `src/app/models/content.model.ts`
Base URL: `http://localhost:5001/api`

### C# (backend)
Controller: `src/backend/AIAnimateContentCreation/Controllers/NewsController.cs`
Injects: `ResearchAgentService`, `NewsDbContext`, `VisionAiService`
Database: SQLite (`news-library.db`) via `NewsDbContext` — tables: `SavedNews`, `FetchedNews`, `RssFeeds`

## Domain: News Management

| Angular method | Endpoint | Backend handler | Description |
|---|---|---|---|
| `fetchNews(topic?)` | GET `/news/latest?topic=...` | `ResearchAgentService.FetchNewsItemsAsync` | Fetch live news for a topic |
| `getFetchedNews()` | GET `/news/fetched` | `NewsDbContext.FetchedNews` | Load cached news from DB |
| `clearFetchedNews()` | DELETE `/news/fetched` | `NewsDbContext.FetchedNews` | Clear the fetched-news DB cache |
| `saveNewsArticles(articles)` | POST `/news/save` | `NewsDbContext.SavedNews` | Save selected articles to library |
| `getNewsLibrary(search?)` | GET `/news/library?search=...` | `NewsDbContext.SavedNews` | Retrieve saved library |
| `deleteNewsItem(id)` | DELETE `/news/library/:id` | `NewsDbContext.SavedNews` | Delete one library item |
| `clearNewsLibrary()` | DELETE `/news/library` | `NewsDbContext.SavedNews` | Clear entire library |

### News Management — method descriptions

- **`fetchNews(topic?)`** — Hits the internet right now and searches for live news articles on the given topic. The topic is URL-encoded so spaces are safe. Default topic is `"artificial intelligence"`. Returns `FetchNewsResponse` with an `articles` array, the `topic` string, and a `fetchedAt` timestamp.

- **`getFetchedNews()`** — Reads the last fetch result from the `FetchedNews` SQLite table. Does NOT go to the internet. Use this to restore the news panel after a page refresh so the user sees what was already fetched.

- **`clearFetchedNews()`** — Deletes all rows from the `FetchedNews` table. After calling this, `getFetchedNews()` returns empty. Used when the user explicitly wants to reset the fetch cache.

- **`saveNewsArticles(articles)`** — Permanently saves a list of selected articles to the `SavedNews` library table. The backend skips any article whose URL already exists, so it is safe to call with duplicates. Returns `{ saved, message }` with a count of newly inserted rows.

- **`getNewsLibrary(search?)`** — Loads all articles permanently saved in the library. Pass a search string to filter by title or tags; omit it to get everything. Articles are returned newest-first. Returns `{ articles, total }`.

- **`deleteNewsItem(id)`** — Removes one article from the saved library by its string ID. The ID comes from `NewsItem.id` (even though the DB stores it as an integer, the Angular layer treats it as a string).

- **`clearNewsLibrary()`** — Deletes every article from the saved library in a single operation. This is permanent — use with a confirmation prompt in the UI.

## Domain: RSS Feed Management

| Angular method | Endpoint | Backend handler | Description |
|---|---|---|---|
| `getNewsFeeds()` | GET `/news/feeds` | `NewsDbContext.RssFeeds` | Get all registered RSS feeds |
| `addNewsFeed(feed)` | POST `/news/feeds` | `NewsDbContext.RssFeeds` | Register a new RSS feed source |
| `toggleNewsFeed(id)` | PATCH `/news/feeds/:id/toggle` | `NewsDbContext.RssFeeds` | Enable/disable a feed |
| `deleteNewsFeed(id)` | DELETE `/news/feeds/:id` | `NewsDbContext.RssFeeds` | Remove a feed |

### RSS Feed Management — method descriptions

- **`getNewsFeeds()`** — Returns the full list of RSS feed sources stored in the `RssFeeds` table, sorted by category then name. Each feed has `id`, `name`, `icon`, `url`, `category`, and `isActive`.

- **`addNewsFeed(feed)`** — Registers a new RSS feed source. `name` and `url` are required; `icon` (emoji) and `category` are optional. The backend returns a 409 Conflict if the URL already exists. New feeds default to active.

- **`toggleNewsFeed(id)`** — Flips the enabled/disabled state of the feed. Active → inactive, or inactive → active. Use the numeric `id` from `RssFeedItem`. Returns `{ id, is_active }`.

- **`deleteNewsFeed(id)`** — Permanently removes an RSS feed source by its numeric ID. This does not delete articles already fetched from that feed.

## Key patterns

- `fetchNews` encodes the topic with `encodeURIComponent` — always do this for query params that may contain spaces.
- `getFetchedNews` and `fetchNews` both return `FetchNewsResponse` — one is live, the other is cached from the DB.
- RSS feed IDs are `number` — `toggleNewsFeed(id: number)` and `deleteNewsFeed(id: number)`.
- News library IDs are `string` — `deleteNewsItem(id: string)`.
- `saveNewsArticles` takes an array of `NewsItem` — the component filters/selects before calling.
- Don't conflate the live-fetch cache (`FetchedNews` table) with the saved library (`SavedNews` table).

## What to look for before making changes

1. Check `NewsItem`, `NewsLibraryResponse`, `FetchNewsResponse`, `RssFeedItem` in `content.model.ts`.
2. DB schema changes require updating the `NewsDbContext` EF model and adding a migration.
3. `NewsController` also injects `VisionAiService` for the `/news/analyze-image` endpoint — see the `/research` skill for that.
