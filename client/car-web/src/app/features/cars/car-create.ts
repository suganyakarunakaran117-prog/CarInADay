import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { CarSource, CreateCarRequest, Severity } from '../../core/api/api-models';
import { CarApi } from '../../core/api/car-api';
import { ApiProblem, toProblem } from '../../core/http/api-problem';
import { ProblemAlert } from '../../shared/problem-alert';
import { CarForm, CarFormValue } from './car-form';

@Component({
  selector: 'car-create',
  imports: [CarForm, ProblemAlert, RouterLink],
  template: `
    <h1>Raise a CAR</h1>
    <section class="card">
      <car-problem-alert [problem]="problem()" />
      <car-form [busy]="busy()" submitLabel="Save as Draft" (saved)="create($event)">
        <a class="button secondary" routerLink="/cars">Cancel</a>
      </car-form>
    </section>
  `,
})
export class CarCreatePage {
  private readonly api = inject(CarApi);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);
  /** One key per form visit: a double-click or retry can't create two CARs. */
  private readonly idempotencyKey = crypto.randomUUID();

  create(v: CarFormValue): void {
    const request: CreateCarRequest = {
      title: v.title, description: v.description, source: v.source as CarSource, severity: v.severity as Severity,
      plant: v.plant, line: v.line || null, partNumber: v.partNumber || null,
      ownerId: v.ownerId || null, approverId: v.approverId || null, dueDate: v.dueDate || null,
    };
    this.busy.set(true);
    this.problem.set(null);
    this.api.create(request, this.idempotencyKey).subscribe({
      next: (car) => void this.router.navigate(['/cars', car.id]),
      error: (e) => { this.problem.set(toProblem(e)); this.busy.set(false); },
    });
  }
}
