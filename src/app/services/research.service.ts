import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  UrlFetchResult, ImageAnalysisResult, DeepResearchResponse,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class ResearchService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  deepResearch(topic: string): Observable<DeepResearchResponse> {
    return this.http.post<DeepResearchResponse>(`${this.baseUrl}/news/deep-research`, { topic });
  }

  fetchUrlContent(url: string): Observable<UrlFetchResult> {
    return this.http.post<UrlFetchResult>(`${this.baseUrl}/news/fetch-url`, { url });
  }

  analyzeImage(file: File): Observable<ImageAnalysisResult> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<ImageAnalysisResult>(`${this.baseUrl}/news/analyze-image`, form);
  }
}
