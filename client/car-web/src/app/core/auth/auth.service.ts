import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { CurrentUser } from '../api/api-models';

/** Session state (signals). The session itself is an HttpOnly cookie; no tokens are stored in the browser. */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly _user = signal<CurrentUser | null>(null);
  private loaded = false;

  readonly user = this._user.asReadonly();
  readonly isSignedIn = computed(() => this._user() !== null);
  readonly hasCarRole = computed(() => (this._user()?.effectiveRoles.length ?? 0) > 0);
  readonly isApprover = computed(() => this._user()?.effectiveRoles.includes('Car.Approver') ?? false);
  readonly isInitiator = computed(() => this._user()?.effectiveRoles.includes('Car.Initiator') ?? false);

  /** Loads the current user once (used by guards). */
  async ensureLoaded(): Promise<CurrentUser | null> {
    if (this.loaded) return this._user();
    try {
      this._user.set(await firstValueFrom(this.http.get<CurrentUser>('/auth/me')));
    } catch {
      this._user.set(null);
    }
    this.loaded = true;
    return this._user();
  }

  async login(email: string, password: string): Promise<CurrentUser> {
    await firstValueFrom(this.http.get('/auth/csrf'));
    const user = await firstValueFrom(this.http.post<CurrentUser>('/auth/login', { email, password }));
    this._user.set(user);
    this.loaded = true;
    return user;
  }

  async logout(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/auth/logout', {}));
    } finally {
      this.clear();
    }
  }

  clear(): void {
    this._user.set(null);
    this.loaded = true;
  }
}
