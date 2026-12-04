import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { CAR_STATUSES, CarStatus, PagedCars, SEVERITIES, STATUS_LABELS, Severity } from '../../core/api/api-models';
import { CarApi, CarListFilter } from '../../core/api/car-api';
import { AuthService } from '../../core/auth/auth.service';
import { ApiProblem, toProblem } from '../../core/http/api-problem';
import { ProblemAlert } from '../../shared/problem-alert';
import { OverdueBadge, SeverityBadge, StatusBadge } from '../../shared/status-badge';

@Component({
  selector: 'car-list',
  imports: [FormsModule, RouterLink, DatePipe, StatusBadge, SeverityBadge, OverdueBadge, ProblemAlert],
  template: `
    <div class="page-head">
      <h1>Corrective Action Requests</h1>
      @if (auth.isInitiator()) { <a class="button" routerLink="/cars/new">Raise a CAR</a> }
    </div>

    <form class="filters" (ngSubmit)="apply()" aria-label="Filter CARs">
      <div>
        <label for="f-search">Search</label>
        <input id="f-search" name="search" [(ngModel)]="filter.search" placeholder="Number, title or part" />
      </div>
      <div>
        <label for="f-status">Status</label>
        <select id="f-status" name="status" [(ngModel)]="filter.status">
          <option value="">All</option>
          @for (s of statuses; track s) { <option [value]="s">{{ statusLabels[s] }}</option> }
        </select>
      </div>
      <div>
        <label for="f-severity">Severity</label>
        <select id="f-severity" name="severity" [(ngModel)]="filter.severity">
          <option value="">All</option>
          @for (s of severities; track s) { <option [value]="s">{{ s }}</option> }
        </select>
      </div>
      <div>
        <label for="f-plant">Plant</label>
        <input id="f-plant" name="plant" [(ngModel)]="filter.plant" />
      </div>
      <div class="checkbox">
        <input id="f-overdue" type="checkbox" name="overdue" [(ngModel)]="overdueOnly" />
        <label for="f-overdue">Overdue only</label>
      </div>
      <div>
        <label for="f-sort">Sort by</label>
        <select id="f-sort" name="sort" [(ngModel)]="filter.sort">
          <option value="-createdAt">Newest first</option>
          <option value="createdAt">Oldest first</option>
          <option value="dueDate">Due date (soonest)</option>
          <option value="-dueDate">Due date (latest)</option>
        </select>
      </div>
      <button type="submit">Apply</button>
      <button type="button" class="secondary" (click)="reset()">Clear</button>
    </form>

    <car-problem-alert [problem]="problem()" />
    <p role="status" aria-live="polite" class="muted">
      @if (loading()) { Loading… } @else if (page(); as p) { {{ p.totalCount }} CAR(s) found }
    </p>

    @if (page(); as p) {
      <table class="data">
        <caption class="sr-only">CAR list</caption>
        <thead>
          <tr><th scope="col">Number</th><th scope="col">Title</th><th scope="col">Status</th><th scope="col">Severity</th>
              <th scope="col">Plant / line</th><th scope="col">Owner</th><th scope="col">Due</th><th scope="col">Created</th></tr>
        </thead>
        <tbody>
          @for (c of p.items; track c.id) {
            <tr>
              <td><a [routerLink]="['/cars', c.id]">{{ c.number }}</a></td>
              <td>{{ c.title }}</td>
              <td><car-status-badge [status]="$any(c.status)" /></td>
              <td><car-severity-badge [severity]="c.severity" /></td>
              <td>{{ c.plant }}@if (c.line) { · {{ c.line }} }</td>
              <td>{{ c.ownerName ?? '–' }}</td>
              <td>{{ c.dueDate ?? '–' }} <car-overdue-badge [overdue]="c.isOverdue" /></td>
              <td>{{ c.createdAt | date: 'yyyy-MM-dd' }}</td>
            </tr>
          } @empty {
            <tr><td colspan="8">No CARs match these filters.</td></tr>
          }
        </tbody>
      </table>
      <nav class="pager" aria-label="Pages">
        <button type="button" class="secondary" [disabled]="(filter.page ?? 1) <= 1" (click)="go(-1)">Previous</button>
        <span>Page {{ p.page }} of {{ totalPages() }}</span>
        <button type="button" class="secondary" [disabled]="p.page >= totalPages()" (click)="go(1)">Next</button>
      </nav>
    }
  `,
})
export class CarListPage {
  private readonly api = inject(CarApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);
  protected readonly statuses = CAR_STATUSES;
  protected readonly statusLabels = STATUS_LABELS;
  protected readonly severities = SEVERITIES;

  protected filter: CarListFilter = { sort: '-createdAt', page: 1, pageSize: 20 };
  protected overdueOnly = false;
  protected readonly page = signal<PagedCars | null>(null);
  protected readonly loading = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);

  constructor() {
    this.route.queryParamMap.subscribe((q) => {
      this.filter = {
        sort: q.get('sort') ?? '-createdAt',
        page: Number(q.get('page') ?? 1),
        pageSize: 20,
        status: (q.get('status') as CarStatus) ?? '',
        severity: (q.get('severity') as Severity) ?? '',
        plant: q.get('plant') ?? '',
        search: q.get('search') ?? '',
      };
      this.overdueOnly = q.get('overdue') === 'true';
      this.load();
    });
  }

  protected totalPages(): number {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.totalCount / p.pageSize)) : 1;
  }

  apply(): void {
    this.navigate({ ...this.filter, page: 1 });
  }

  reset(): void {
    void this.router.navigate(['/cars']);
  }

  go(delta: number): void {
    this.navigate({ ...this.filter, page: (this.filter.page ?? 1) + delta });
  }

  private navigate(f: CarListFilter): void {
    const queryParams: Record<string, string | number | boolean> = {};
    for (const [k, v] of Object.entries(f)) if (v !== '' && v != null && k !== 'pageSize') queryParams[k] = v as string;
    if (this.overdueOnly) queryParams['overdue'] = true;
    void this.router.navigate(['/cars'], { queryParams });
  }

  private load(): void {
    this.loading.set(true);
    this.problem.set(null);
    this.api.list({ ...this.filter, overdue: this.overdueOnly ? true : null }).subscribe({
      next: (p) => { this.page.set(p); this.loading.set(false); },
      error: (e) => { this.problem.set(toProblem(e)); this.loading.set(false); },
    });
  }
}
