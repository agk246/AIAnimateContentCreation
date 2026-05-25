import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  ContentRequest, PrepareFromContentRequest, PrepareResponse, RegenerateImageResponse,
  ScenePreview, VideoResponse, LatestSessionResponse, ReferenceImageResponse,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class VideoService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  prepareVideo(request: ContentRequest): Observable<PrepareResponse> {
    return this.http.post<PrepareResponse>(`${this.baseUrl}/video/prepare`, request);
  }

  prepareScript(request: ContentRequest): Observable<PrepareResponse> {
    return this.http.post<PrepareResponse>(`${this.baseUrl}/video/prepare-script`, request);
  }

  generateAssets(sessionId: string): Observable<PrepareResponse> {
    return this.http.post<PrepareResponse>(`${this.baseUrl}/video/generate-assets`, { session_id: sessionId });
  }

  regenerateImage(sessionId: string, sceneIndex: number): Observable<RegenerateImageResponse> {
    return this.http.post<RegenerateImageResponse>(`${this.baseUrl}/video/regenerate-image`, {
      session_id: sessionId,
      scene_index: sceneIndex,
    });
  }

  assembleVideo(sessionId: string, keepSceneIndices?: number[], force = false): Observable<VideoResponse> {
    return this.http.post<VideoResponse>(`${this.baseUrl}/video/assemble`, {
      session_id: sessionId,
      force,
      ...(keepSceneIndices ? { keep_scene_indices: keepSceneIndices } : {}),
    });
  }

  getLatestSession(): Observable<LatestSessionResponse> {
    return this.http.get<LatestSessionResponse>(`${this.baseUrl}/video/latest-session`);
  }

  uploadImage(sessionId: string, sceneIndex: number, file: File): Observable<RegenerateImageResponse> {
    const form = new FormData();
    form.append('sessionId', sessionId);
    form.append('sceneIndex', sceneIndex.toString());
    form.append('file', file);
    return this.http.post<RegenerateImageResponse>(`${this.baseUrl}/video/upload-image`, form);
  }

  addScene(sessionId: string, narration: string, file?: File): Observable<ScenePreview> {
    const form = new FormData();
    form.append('sessionId', sessionId);
    form.append('narration', narration);
    if (file) form.append('file', file);
    return this.http.post<ScenePreview>(`${this.baseUrl}/video/add-scene`, form);
  }

  downloadImages(sessionId: string): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/video/download-images/${sessionId}`, {
      responseType: 'blob',
    });
  }

  generateReferenceImage(prompt: string): Observable<ReferenceImageResponse> {
    return this.http.post<ReferenceImageResponse>(`${this.baseUrl}/video/generate-reference-image`, { prompt });
  }

  prepareFromReferenceImage(form: FormData): Observable<PrepareResponse> {
    return this.http.post<PrepareResponse>(`${this.baseUrl}/video/prepare-from-reference-image`, form);
  }

  prepareFromContent(request: PrepareFromContentRequest): Observable<PrepareResponse> {
    return this.http.post<PrepareResponse>(`${this.baseUrl}/video/prepare-from-content`, request);
  }
}
