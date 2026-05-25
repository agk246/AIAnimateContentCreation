import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  InstagramStatus, InstagramUploadRequest, InstagramUploadResponse,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class InstagramService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  getStatus(): Observable<InstagramStatus> {
    return this.http.get<InstagramStatus>(`${this.baseUrl}/instagram/status`);
  }

  getAuthUrl(): Observable<{ url: string }> {
    return this.http.get<{ url: string }>(`${this.baseUrl}/instagram/auth-url`);
  }

  upload(req: InstagramUploadRequest): Observable<InstagramUploadResponse> {
    return this.http.post<InstagramUploadResponse>(`${this.baseUrl}/instagram/upload`, req);
  }

  disconnect(): Observable<unknown> {
    return this.http.post(`${this.baseUrl}/instagram/disconnect`, {});
  }
}
