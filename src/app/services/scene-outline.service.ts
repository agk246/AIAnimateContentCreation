import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  ContentOnlyResponse,
  GenerateOutlineRequest, GenerateOutlineResponse,
  GenerateFromOutlineRequest, RefineSceneRequest, RefineSceneResponse,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class SceneOutlineService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  extractKeyPoints(topic: string, content: string): Observable<{ key_points: string[] }> {
    return this.http.post<{ key_points: string[] }>(`${this.baseUrl}/content/extract-key-points`, { topic, content });
  }

  generateOutline(request: GenerateOutlineRequest): Observable<GenerateOutlineResponse> {
    return this.http.post<GenerateOutlineResponse>(`${this.baseUrl}/content/generate-outline`, request);
  }

  generateFromOutline(request: GenerateFromOutlineRequest): Observable<ContentOnlyResponse> {
    return this.http.post<ContentOnlyResponse>(`${this.baseUrl}/content/generate-from-outline`, request);
  }

  refineScene(request: RefineSceneRequest): Observable<RefineSceneResponse> {
    return this.http.post<RefineSceneResponse>(`${this.baseUrl}/content/refine-scene`, request);
  }
}
