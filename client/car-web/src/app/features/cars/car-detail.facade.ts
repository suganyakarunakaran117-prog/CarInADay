import { Injectable, inject, signal } from '@angular/core';
import { Observable, finalize } from 'rxjs';
import { CarDetail, CarStatus, HistoryEntry, UpdateCarRequest } from '../../core/api/api-models';
import { CarApi } from '../../core/api/car-api';
import { ApiProblem, toProblem } from '../../core/http/api-problem';

/** State for one CAR detail page (signals). Provided per page. */
@Injectable()
export class CarDetailFacade {
  private readonly api = inject(CarApi);

  readonly car = signal<CarDetail | null>(null);
  readonly history = signal<HistoryEntry[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly problem = signal<ApiProblem | null>(null);
  readonly notice = signal<string | null>(null);
  private id = '';

  load(id: string): void {
    this.id = id;
    this.loading.set(true);
    this.problem.set(null);
    this.api.get(id).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: (c) => this.car.set(c),
      error: (e) => this.problem.set(toProblem(e)),
    });
    this.loadHistory();
  }

  reload(): void {
    this.notice.set(null);
    this.load(this.id);
  }

  loadHistory(): void {
    this.api.history(this.id).subscribe({ next: (h) => this.history.set(h), error: () => this.history.set([]) });
  }

  update(fields: Omit<UpdateCarRequest, 'rowVersion'>, message = 'Saved.'): Promise<boolean> {
    const car = this.car();
    if (!car) return Promise.resolve(false);
    return this.run(this.api.update(car.id, { ...fields, rowVersion: car.rowVersion }), message);
  }

  transition(to: CarStatus, comment: string | null, label: string): Promise<boolean> {
    const car = this.car();
    if (!car) return Promise.resolve(false);
    return this.run(this.api.transition(car.id, to, comment, car.rowVersion), `${label}: done.`);
  }

  reassign(newOwnerId: string): Promise<boolean> {
    const car = this.car();
    if (!car) return Promise.resolve(false);
    return this.run(this.api.reassign(car.id, newOwnerId, car.rowVersion), 'Owner reassigned.');
  }

  /** After attachment changes the CAR's row version changes too: refresh it. */
  refreshAfterAttachmentChange(): void {
    this.api.get(this.id).subscribe((c) => this.car.set(c));
    this.loadHistory();
  }

  private run(call: Observable<CarDetail>, message: string): Promise<boolean> {
    this.busy.set(true);
    this.problem.set(null);
    this.notice.set(null);
    return new Promise((resolve) => {
      call.pipe(finalize(() => this.busy.set(false))).subscribe({
        next: (c) => { this.car.set(c); this.notice.set(message); this.loadHistory(); resolve(true); },
        error: (e) => { this.problem.set(toProblem(e)); resolve(false); },
      });
    });
  }
}
