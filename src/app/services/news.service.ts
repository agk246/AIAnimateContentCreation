import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  FetchNewsResponse, NewsFact, NewsItem, NewsLibraryResponse, RssFeedItem, ValidatedNewsFact,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class NewsService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  // ── Live News ─────────────────────────────────────────────────────────────

  /**
   * Fetches LIVE news articles from the internet for a given topic.
   * Calls the backend ResearchAgentService which scrapes/searches real-time.
   * The topic is URL-encoded so spaces like "AI tools" become "AI%20tools".
   * Default topic is "artificial intelligence" if none is provided.
   * Returns FetchNewsResponse: { articles, topic, fetchedAt }
   */
  fetchNews(topic = 'artificial intelligence'): Observable<FetchNewsResponse> {
    return this.http.get<FetchNewsResponse>(
      `${this.baseUrl}/news/latest?topic=${encodeURIComponent(topic)}`);
  }

  /**
   * Loads the CACHED news articles that were previously fetched and saved to the database.
   * Unlike fetchNews(), this does NOT hit the internet — it reads from the FetchedNews DB table.
   * Use this to reload the last fetch result after a page refresh.
   * Returns the same FetchNewsResponse shape as fetchNews().
   */
  getFetchedNews(): Observable<FetchNewsResponse> {
    return this.http.get<FetchNewsResponse>(`${this.baseUrl}/news/fetched`);
  }

  /**
   * Deletes all rows from the FetchedNews table in the database.
   * After this call, getFetchedNews() will return an empty list.
   * Use this when the user wants to clear the temporary fetch cache.
   */
  clearFetchedNews(): Observable<unknown> {
    return this.http.delete(`${this.baseUrl}/news/fetched`);
  }

  // ── News Library (Saved Articles) ─────────────────────────────────────────

  /**
   * Saves a selected list of articles permanently to the SavedNews library table.
   * The backend skips duplicates (checks by URL), so re-saving the same article is safe.
   * Pass only the articles the user has selected/checked — filter before calling this.
   * Returns how many new articles were actually inserted: { saved, message }
   */
  saveNewsArticles(articles: NewsItem[]): Observable<{ saved: number; message: string }> {
    return this.http.post<{ saved: number; message: string }>(`${this.baseUrl}/news/save`, articles);
  }

  /**
   * Retrieves all articles saved in the permanent news library (SavedNews table).
   * Optionally filters by a search string — matches against title and tags.
   * If search is empty, all saved articles are returned, newest first.
   * Returns NewsLibraryResponse: { articles, total }
   */
  getNewsLibrary(search = ''): Observable<NewsLibraryResponse> {
    const q = search ? `?search=${encodeURIComponent(search)}` : '';
    return this.http.get<NewsLibraryResponse>(`${this.baseUrl}/news/library${q}`);
  }

  /**
   * Deletes a single article from the saved library by its ID.
   * Note: library IDs are strings (the backend stores them as integers, but we treat them as strings here).
   * After deletion the article is gone permanently from the library.
   */
  deleteNewsItem(id: string): Observable<unknown> {
    return this.http.delete(`${this.baseUrl}/news/library/${id}`);
  }

  /**
   * Removes ALL articles from the saved library in one operation.
   * This is a destructive action — all saved articles will be permanently deleted.
   * Returns how many records were deleted: { deleted: count }
   */
  clearNewsLibrary(): Observable<unknown> {
    return this.http.delete(`${this.baseUrl}/news/library`);
  }

  // ── RSS Feed Registry ─────────────────────────────────────────────────────

  /**
   * Returns all RSS feed sources registered in the database (RssFeeds table).
   * Feeds are ordered by category then name.
   * Each feed has: id, name, icon, url, category, isActive.
   */
  getNewsFeeds(): Observable<{ feeds: RssFeedItem[] }> {
    return this.http.get<{ feeds: RssFeedItem[] }>(`${this.baseUrl}/news/feeds`);
  }

  /**
   * Registers a new RSS feed source in the database.
   * Required fields: name and url. Optional: icon (emoji/char) and category.
   * The backend rejects duplicates — adding the same URL twice returns a 409 Conflict.
   * New feeds are enabled (isActive = true) by default.
   */
  addNewsFeed(feed: { name: string; icon?: string; url: string; category?: string }): Observable<RssFeedItem> {
    return this.http.post<RssFeedItem>(`${this.baseUrl}/news/feeds`, feed);
  }

  /**
   * Flips the enabled/disabled state of an RSS feed.
   * If the feed is currently active, it becomes inactive — and vice versa.
   * Use the numeric ID (number type, not string) from RssFeedItem.id.
   * Returns the updated state: { id, is_active }
   */
  toggleNewsFeed(id: number): Observable<{ id: number; is_active: boolean }> {
    return this.http.patch<{ id: number; is_active: boolean }>(`${this.baseUrl}/news/feeds/${id}/toggle`, {});
  }

  /**
   * Permanently removes an RSS feed source from the database by its numeric ID.
   * After deletion the feed will no longer appear in getNewsFeeds().
   */
  deleteNewsFeed(id: number): Observable<unknown> {
    return this.http.delete(`${this.baseUrl}/news/feeds/${id}`);
  }

  /**
   * Categorizes news articles into NewsCategory values.
   */
  categorizeNews(articles: NewsItem[]): Observable<{ items: Array<{ id: string; title: string; category: string }> }> {
    return this.http.post<{ items: Array<{ id: string; title: string; category: string }> }>(
      `${this.baseUrl}/news/categorize`, articles);
  }

  /**
   * Extracts structured facts from selected articles.
   * Use this output for content generation instead of passing raw/full article text.
   */
  extractFacts(articles: NewsItem[]): Observable<{ facts: NewsFact[] }> {
    return this.http.post<{ facts: NewsFact[] }>(`${this.baseUrl}/news/extract-facts`, articles);
  }

  /**
   * Validates extracted facts before content generation.
   */
  validateFacts(facts: NewsFact[]): Observable<{ facts: ValidatedNewsFact[] }> {
    return this.http.post<{ facts: ValidatedNewsFact[] }>(`${this.baseUrl}/news/validate-facts`, facts);
  }
}
