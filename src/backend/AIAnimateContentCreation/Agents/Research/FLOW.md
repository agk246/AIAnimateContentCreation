# Research Agent Flow

## 1) Deep Research Flow (`POST /api/news/deep-research`)

```text
Client/UI
  -> NewsController.DeepResearch(topic)
    -> IResearchAgent.ResearchAsync(topic)
      -> ResearchAgentService
         -> Memory cache lookup (key: research:<topic>)
         -> If miss: run in parallel
            - FetchGoogleNewsRssAsync
            - FetchHackerNewsAsync
            - FetchDuckDuckGoAsync
            - FetchWikipediaAsync (topic, optional sub-topic)
            - FetchAiBlogsAsync
         -> MergeAndDeduplicate(facts)
         -> BuildContextString(topic, facts)
         -> Build sources + urls
         -> Cache result (30 min)
      <- ResearchResult { context, factCount, sources, urls }
  <- HTTP 200 payload for frontend
```

## 2) Live News Flow (`GET /api/news/latest?topic=...`)

```text
Client/UI
  -> NewsController.GetLatest(topic)
    -> IResearchAgent.FetchNewsItemsAsync(topic)
      -> ResearchAgentService
         -> FetchGoogleNewsItemsAsync
         -> FetchHackerNewsItemsAsync
         -> FetchAiBlogItemsAsync
         -> DeduplicateNewsItems
         -> FilterToTodayAndYesterday
         -> ScoreTrending
         -> PersistFetchedNewsAsync (DB cache table)
      <- List<NewsItem> ranked
  <- FetchNewsResponse { articles, topic, fetchedAt }
```

## 3) URL Extraction Flow (`POST /api/news/fetch-url`)

```text
Client/UI
  -> NewsController.FetchUrl(url)
    -> IResearchAgent.FetchUrlContentAsync(url)
      -> ResearchAgentService
         -> Download HTML
         -> Extract title + meta description
         -> Strip scripts/styles/nav/footer
         -> Extract main/article text
         -> Clean + truncate content
      <- UrlFetchResult (title, description, content, source, url)
  <- HTTP 200 (or 400 when blocked/unreadable)
```

## 4) Cached News Recovery (`GET /api/news/fetched`)

```text
Client/UI
  -> NewsController.GetFetched()
    -> load FetchedNews rows from DB
    -> IResearchAgent.DeduplicateNewsItems(...)
    -> IResearchAgent.FilterToTodayAndYesterday(...)
    -> IResearchAgent.ScoreTrending(...)
  <- FetchNewsResponse { articles, fetchedAt }
```

## Notes

- Contract used by controllers: `Agents/Research/Contracts/IResearchAgent.cs`
- Implementation: `Agents/Research/ResearchAgentService.cs`
- DI binding: `IResearchAgent -> ResearchAgentService` in `Program.cs`
- Downstream consumers: `ContentController` and `VideoController` reuse `ResearchAsync(...)` for grounded generation context.
