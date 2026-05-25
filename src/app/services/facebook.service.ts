import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  FacebookStatus, FacebookUploadRequest, FacebookUploadResponse,
} from '../models/content.model';

@Injectable({ providedIn: 'root' })
export class FacebookService {
  private readonly baseUrl = 'http://localhost:5001/api';

  constructor(private http: HttpClient) {}

  getStatus(): Observable<FacebookStatus> {
    return this.http.get<FacebookStatus>(`${this.baseUrl}/facebook/status`);
  }

  getAuthUrl(): Observable<{ url: string }> {
    return this.http.get<{ url: string }>(`${this.baseUrl}/facebook/auth-url`);
  }

  upload(req: FacebookUploadRequest): Observable<FacebookUploadResponse> {
    return this.http.post<FacebookUploadResponse>(`${this.baseUrl}/facebook/upload`, req);
  }

  disconnect(): Observable<unknown> {
    return this.http.post(`${this.baseUrl}/facebook/disconnect`, {});
  }
}
