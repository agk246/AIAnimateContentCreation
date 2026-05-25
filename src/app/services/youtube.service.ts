import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  YouTubeStatus, YouTubeUploadRequest, YouTubeUploadResponse, YouTubePlaylist,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class YouTubeService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  getStatus(): Observable<YouTubeStatus> {
    return this.http.get<YouTubeStatus>(`${this.baseUrl}/youtube/status`);
  }

  getAuthUrl(): Observable<{ url: string }> {
    return this.http.get<{ url: string }>(`${this.baseUrl}/youtube/auth-url`);
  }

  upload(req: YouTubeUploadRequest): Observable<YouTubeUploadResponse> {
    return this.http.post<YouTubeUploadResponse>(`${this.baseUrl}/youtube/upload`, req);
  }

  getPlaylists(): Observable<{ playlists: YouTubePlaylist[] }> {
    return this.http.get<{ playlists: YouTubePlaylist[] }>(`${this.baseUrl}/youtube/playlists`);
  }

  disconnect(): Observable<unknown> {
    return this.http.post(`${this.baseUrl}/youtube/disconnect`, {});
  }
}
