import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import {
  ContentOnlyResponse, ContentRequest, ContentResponse,
  RawContentResponse, ChatRefineRequest, ChatRefineResponse,
  SceneValidationWarning,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class ContentGenerationService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  generate(topic: string): Observable<ContentResponse> {
    return this.http.post<ContentResponse>(`${this.baseUrl}/content/generate`, { topic });
  }

  generateRawContent(request: ContentRequest): Observable<RawContentResponse> {
    return this.http.post<RawContentResponse>(`${this.baseUrl}/content/generate-raw`, {
      topic:                 request.topic,
      contentTone:           request.contentTone,
      language:              request.language,
      customResearchContext: request.customResearchContext ?? '',
    });
  }

  chatRefineContent(request: ChatRefineRequest): Observable<ChatRefineResponse> {
    return this.http.post<ChatRefineResponse>(`${this.baseUrl}/content/chat-refine`, request);
  }

  generateContentOnly(request: ContentRequest): Observable<ContentOnlyResponse> {
    return this.http.post<ContentResponse>(`${this.baseUrl}/content/generate`, request).pipe(
      map(content => ({
        content,
        research_used:        false,
        research_facts_found: 0,
        research_sources:     [] as string[],
        research_context:     '',
      }))
    );
  }

  validateScenes(content: ContentResponse): Observable<{ warnings: SceneValidationWarning[] }> {
    return this.http.post<{ warnings: SceneValidationWarning[] }>(
      `${this.baseUrl}/content/validate-scenes`,
      content
    );
  }
}
