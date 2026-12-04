import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CarSource, CarStatus, SOURCE_LABELS, Severity, TransitionOption, UpdateCarRequest, UserOption } from '../../core/api/api-models';
import { CarApi } from '../../core/api/car-api';
import { AttachmentsPanel } from '../attachments/attachments-panel';
import { HistoryTimeline } from '../history/history-timeline';
import { ProblemAlert } from '../../shared/problem-alert';
import { OverdueBadge, SeverityBadge, StatusBadge } from '../../shared/status-badge';
import { WorkflowPanel } from '../workflow/workflow-panel';
import { CarDetailFacade } from './car-detail.facade';
import { CarForm, CarFormValue } from './car-form';

/** Smart component: owns the facade; child components are presentational. */
@Component({
  selector: 'car-detail',
  providers: [CarDetailFacade],
  imports: [RouterLink, DatePipe, FormsModule, StatusBadge, SeverityBadge, OverdueBadge, ProblemAlert, CarForm, WorkflowPanel, AttachmentsPanel, HistoryTimeline],
  template: `
    <p><a routerLink="/cars">← All CARs</a></p>
    @if (facade.loading() && !facade.car()) { <p role="status">Loading…</p> }
    <car-problem-alert [problem]="facade.problem()" (reload)="facade.reload()" />
    @if (facade.notice(); as n) { <p class="notice" role="status" aria-live="polite">{{ n }}</p> }

    @if (facade.car(); as car) {
      <header class="page-head">
        <div>
          <h1>{{ car.number }}: {{ car.title }}</h1>
          <p>
            <car-status-badge [status]="$any(car.status)" />
            <car-severity-badge [severity]="car.severity" />
            <car-overdue-badge [overdue]="car.isOverdue" />
          </p>
        </div>
        <button type="button" class="secondary" (click)="facade.reload()">Reload</button>
      </header>

      <div class="grid-2">
        <div>
          @if (canEditDraft()) {
            <section class="card" aria-labelledby="edit-title">
              <h2 id="edit-title">Edit draft</h2>
              <car-form [car]="car" [busy]="facade.busy()" submitLabel="Save draft" (saved)="saveDraft($event)" />
            </section>
          } @else {
            <section class="card" aria-labelledby="details-title">
              <h2 id="details-title">Details</h2>
              <dl class="details">
                <dt>Description</dt><dd class="pre">{{ car.description }}</dd>
                <dt>Source</dt><dd>{{ sourceLabel(car.source) }}</dd>
                <dt>Plant / line</dt><dd>{{ car.plant }}@if (car.line) { · {{ car.line }} }</dd>
                <dt>Part number</dt><dd>{{ car.partNumber ?? '–' }}</dd>
                <dt>Initiator</dt><dd>{{ car.initiator?.displayName ?? '–' }}</dd>
                <dt>Owner</dt><dd>{{ car.owner?.displayName ?? '–' }}</dd>
                <dt>Approver</dt><dd>{{ car.approver?.displayName ?? '–' }}</dd>
                <dt>Due date</dt><dd>{{ car.dueDate ?? '–' }}</dd>
                <dt>Created</dt><dd>{{ car.createdAt | date: 'yyyy-MM-dd HH:mm' : 'UTC' }} UTC</dd>
                @if (car.closedAt) { <dt>Closed</dt><dd>{{ car.closedAt | date: 'yyyy-MM-dd HH:mm' : 'UTC' }} UTC</dd> }
                <dt>Containment action</dt><dd class="pre">{{ car.containmentAction ?? '–' }}</dd>
                <dt>Root cause</dt><dd class="pre">{{ car.rootCause ?? '–' }}</dd>
                <dt>Corrective action plan</dt><dd class="pre">{{ car.correctiveActionPlan ?? '–' }}</dd>
                <dt>Verification notes</dt><dd class="pre">{{ car.verificationNotes ?? '–' }}</dd>
              </dl>
            </section>
          }

          @if (car.permissions.canReassignOwner) {
            <section class="card" aria-labelledby="reassign-title">
              <h2 id="reassign-title">Reassign owner</h2>
              <label for="new-owner">New owner</label>
              <select id="new-owner" [(ngModel)]="newOwnerId">
                <option value="">Select…</option>
                @for (u of owners(); track u.id) { @if (u.id !== car.owner?.id) { <option [value]="u.id">{{ u.displayName }} ({{ u.email }})</option> } }
              </select>
              <button type="button" [disabled]="!newOwnerId || facade.busy()" (click)="reassign()">Reassign</button>
            </section>
          }
        </div>
        <div>
          <car-workflow-panel [car]="car" [busy]="facade.busy()" (saveStep)="saveStep($event)" (transition)="doTransition($event)" />
          <car-attachments-panel [car]="car" (changed)="facade.refreshAfterAttachmentChange()" />
        </div>
      </div>
      <car-history-timeline [entries]="facade.history()" />
    }
  `,
})
export class CarDetailPage implements OnInit {
  readonly id = input.required<string>(); // bound from the route
  protected readonly facade = inject(CarDetailFacade);
  private readonly api = inject(CarApi);
  protected readonly owners = signal<UserOption[]>([]);
  protected newOwnerId = '';

  protected readonly canEditDraft = computed(() => {
    const c = this.facade.car();
    return !!c && c.status === 'Draft' && c.permissions.editableFields.includes('title');
  });

  ngOnInit(): void {
    this.facade.load(this.id());
    this.api.users('Owner').subscribe({ next: (u) => this.owners.set(u), error: () => this.owners.set([]) });
  }

  protected sourceLabel(s: string | null | undefined): string {
    return s ? SOURCE_LABELS[s as CarSource] ?? s : '–';
  }

  saveDraft(v: CarFormValue): void {
    const fields: Omit<UpdateCarRequest, 'rowVersion'> = {
      title: v.title, description: v.description, source: v.source as CarSource, severity: v.severity as Severity,
      plant: v.plant, line: v.line, partNumber: v.partNumber,
      ownerId: v.ownerId || null, approverId: v.approverId || null, dueDate: v.dueDate || null,
    };
    void this.facade.update(fields, 'Draft saved.');
  }

  saveStep(fields: Omit<UpdateCarRequest, 'rowVersion'>): void {
    void this.facade.update(fields);
  }

  doTransition(e: { option: TransitionOption; comment: string | null }): void {
    void this.facade.transition(e.option.toStatus as CarStatus, e.comment, e.option.label);
  }

  async reassign(): Promise<void> {
    if (await this.facade.reassign(this.newOwnerId)) this.newOwnerId = '';
  }
}
