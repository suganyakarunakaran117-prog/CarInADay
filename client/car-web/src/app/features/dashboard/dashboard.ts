import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CarApi } from '../../core/api/car-api';
import { CAR_STATUSES, Dashboard, SEVERITIES, STATUS_LABELS, Severity } from '../../core/api/api-models';
import { ApiProblem, toProblem } from '../../core/http/api-problem';
import { ProblemAlert } from '../../shared/problem-alert';

@Component({
  selector: 'car-dashboard',
  imports: [RouterLink, FormsModule, ProblemAlert],
  template: `
    <h1>Dashboard</h1>
    <form class="filters" (ngSubmit)="load()" aria-label="Dashboard filters">
      <div>
        <label for="d-plant">Plant</label>
        <input id="d-plant" name="plant" [(ngModel)]="plant" placeholder="e.g. Acme Rockets - Plant 1" />
      </div>
      <div>
        <label for="d-sev">Severity</label>
        <select id="d-sev" name="severity" [(ngModel)]="severity">
          <option value="">All</option>
          @for (s of severities; track s) { <option [value]="s">{{ s }}</option> }
        </select>
      </div>
      <button type="submit">Apply</button>
    </form>
    <car-problem-alert [problem]="problem()" />
    @if (loading()) { <p role="status">Loading…</p> }
    @if (data(); as d) {
      <div class="tiles">
        <a class="tile" routerLink="/cars"><span class="tile-value">{{ d.total }}</span><span>Total CARs</span></a>
        <a class="tile" routerLink="/cars"><span class="tile-value">{{ d.open }}</span><span>Open (not closed or cancelled)</span></a>
        <a class="tile" [routerLink]="['/cars']" [queryParams]="{ status: 'Closed' }"><span class="tile-value">{{ d.closed }}</span><span>Closed</span></a>
        <a class="tile warn" [routerLink]="['/cars']" [queryParams]="{ overdue: true }"><span class="tile-value">{{ d.overdue }}</span><span>Overdue</span></a>
      </div>
      <div class="grid-2">
        <section class="card">
          <h2>By status</h2>
          <table class="bars">
            <caption class="sr-only">Number of CARs by status</caption>
            <tbody>
              @for (row of statusRows(); track row.key) {
                <tr>
                  <th scope="row"><a [routerLink]="['/cars']" [queryParams]="{ status: row.key }">{{ row.label }}</a></th>
                  <td class="bar-cell"><span class="bar" [style.width.%]="row.pct"></span></td>
                  <td class="num">{{ row.count }}</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
        <section class="card">
          <h2>Open CARs by severity</h2>
          <table class="bars">
            <caption class="sr-only">Open CARs by severity</caption>
            <tbody>
              @for (row of severityRows(); track row.key) {
                <tr>
                  <th scope="row"><a [routerLink]="['/cars']" [queryParams]="{ severity: row.key }">{{ row.key }}</a></th>
                  <td class="bar-cell"><span class="bar" [attr.data-severity]="row.key" [style.width.%]="row.pct"></span></td>
                  <td class="num">{{ row.count }}</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      </div>
    }
  `,
})
export class DashboardPage {
  private readonly api = inject(CarApi);
  protected readonly severities = SEVERITIES;
  protected plant = '';
  protected severity: Severity | '' = '';
  protected readonly data = signal<Dashboard | null>(null);
  protected readonly loading = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);

  protected readonly statusRows = computed(() => {
    const d = this.data();
    if (!d) return [];
    const count = (s: string) => Number(d.byStatus[s] ?? 0);
    const max = Math.max(1, ...CAR_STATUSES.map(count));
    return CAR_STATUSES.map((s) => ({ key: s, label: STATUS_LABELS[s], count: count(s), pct: (count(s) / max) * 100 }));
  });

  protected readonly severityRows = computed(() => {
    const d = this.data();
    if (!d) return [];
    const count = (s: string) => Number(d.bySeverity[s] ?? 0);
    const max = Math.max(1, ...SEVERITIES.map(count));
    return SEVERITIES.map((s) => ({ key: s, count: count(s), pct: (count(s) / max) * 100 }));
  });

  constructor() {
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.problem.set(null);
    this.api.dashboard({ plant: this.plant, severity: this.severity }).subscribe({
      next: (d) => { this.data.set(d); this.loading.set(false); },
      error: (e) => { this.problem.set(toProblem(e)); this.loading.set(false); },
    });
  }
}
