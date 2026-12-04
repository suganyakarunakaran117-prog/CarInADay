import { HttpClient, HttpEvent, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  Attachment, CarDetail, CarStatus, CreateCarRequest, Dashboard, HistoryEntry, PagedCars, Severity,
  UpdateCarRequest, UserOption,
} from './api-models';

export interface CarListFilter {
  status?: CarStatus | '';
  severity?: Severity | '';
  plant?: string;
  ownerId?: string;
  overdue?: boolean | null;
  search?: string;
  sort?: string;
  page?: number;
  pageSize?: number;
}

/** Typed client for the CAR API (/api/*). Types come from the generated OpenAPI contract. */
@Injectable({ providedIn: 'root' })
export class CarApi {
  private readonly http = inject(HttpClient);

  list(filter: CarListFilter): Observable<PagedCars> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value !== undefined && value !== null && value !== '') params = params.set(key, String(value));
    }
    return this.http.get<PagedCars>('/api/cars', { params });
  }

  get(id: string): Observable<CarDetail> {
    return this.http.get<CarDetail>(`/api/cars/${id}`);
  }

  create(request: CreateCarRequest, idempotencyKey: string): Observable<CarDetail> {
    return this.http.post<CarDetail>('/api/cars', request, { headers: { 'Idempotency-Key': idempotencyKey } });
  }

  update(id: string, request: UpdateCarRequest): Observable<CarDetail> {
    return this.http.put<CarDetail>(`/api/cars/${id}`, request);
  }

  transition(id: string, toStatus: CarStatus, comment: string | null, rowVersion: string): Observable<CarDetail> {
    return this.http.post<CarDetail>(`/api/cars/${id}/transitions`, { toStatus, comment, rowVersion });
  }

  reassign(id: string, newOwnerId: string, rowVersion: string): Observable<CarDetail> {
    return this.http.post<CarDetail>(`/api/cars/${id}/reassign`, { newOwnerId, rowVersion });
  }

  history(id: string): Observable<HistoryEntry[]> {
    return this.http.get<HistoryEntry[]>(`/api/cars/${id}/history`);
  }

  attachments(carId: string): Observable<Attachment[]> {
    return this.http.get<Attachment[]>(`/api/cars/${carId}/attachments`);
  }

  /** Upload with progress events (one file per request). */
  upload(carId: string, file: File): Observable<HttpEvent<Attachment>> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<Attachment>(`/api/cars/${carId}/attachments`, form, { reportProgress: true, observe: 'events' });
  }

  /** Downloads go through the authorised API; there are no public links. */
  downloadUrl(attachmentId: string): string {
    return `/api/attachments/${attachmentId}`;
  }

  removeAttachment(attachmentId: string): Observable<void> {
    return this.http.delete<void>(`/api/attachments/${attachmentId}`);
  }

  dashboard(filter: { plant?: string; severity?: Severity | '' } = {}): Observable<Dashboard> {
    let params = new HttpParams();
    if (filter.plant) params = params.set('plant', filter.plant);
    if (filter.severity) params = params.set('severity', filter.severity);
    return this.http.get<Dashboard>('/api/dashboard', { params });
  }

  users(role?: 'Owner' | 'Approver'): Observable<UserOption[]> {
    return this.http.get<UserOption[]>('/api/users', { params: role ? { role } : {} });
  }
}
