import { Component, computed, effect, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CarDetail, FIELD_LABELS, STEP_FIELD, TransitionOption, UpdateCarRequest } from '../../core/api/api-models';
import { TransitionDialog } from './transition-dialog';

/**
 * Shows the current step's field and only the transitions the server says this user may take
 * (car.permissions comes from the server's state machine; the UI does not re-implement the rules).
 */
@Component({
  selector: 'car-workflow-panel',
  imports: [FormsModule, TransitionDialog],
  template: `
    <section class="card" aria-labelledby="wf-title">
      <h2 id="wf-title">Workflow</h2>
      @if (stepField(); as field) {
        @if (canEditStepField()) {
          <label [for]="'step-' + field">{{ label(field) }} (required to move on)</label>
          <textarea [id]="'step-' + field" rows="5" maxlength="4000" [(ngModel)]="stepValue"></textarea>
          <button type="button" class="secondary" [disabled]="busy()" (click)="emitStep(field)">
            Save {{ label(field).toLowerCase() }}
          </button>
        }
      }
      @if (car().permissions.transitions.length) {
        <div class="actions" role="group" aria-label="Available actions">
          @for (t of car().permissions.transitions; track t.id) {
            <button type="button" [class.danger]="t.toStatus === 'Cancelled'" [disabled]="busy()" (click)="choose(t)">
              {{ t.label }}
            </button>
          }
        </div>
      } @else {
        <p class="muted">No workflow actions are available to you at this step.</p>
      }
    </section>
    <car-transition-dialog [option]="selected()" (confirmed)="transition.emit($event)" />
  `,
})
export class WorkflowPanel {
  readonly car = input.required<CarDetail>();
  readonly busy = input(false);
  readonly saveStep = output<Omit<UpdateCarRequest, 'rowVersion'>>();
  readonly transition = output<{ option: TransitionOption; comment: string | null }>();

  protected readonly selected = signal<TransitionOption | null>(null);
  private readonly dialog = viewChild.required(TransitionDialog);
  protected stepValue = '';

  protected readonly stepField = computed(() => STEP_FIELD[this.car().status as keyof typeof STEP_FIELD] ?? null);
  protected readonly canEditStepField = computed(() => {
    const f = this.stepField();
    return !!f && this.car().permissions.editableFields.includes(f);
  });

  constructor() {
    effect(() => {
      const f = this.stepField();
      this.stepValue = f ? ((this.car()[f as keyof CarDetail] as string | null) ?? '') : '';
    });
  }

  protected label(f: string): string {
    return FIELD_LABELS[f] ?? f;
  }

  protected emitStep(field: string): void {
    this.saveStep.emit({ [field]: this.stepValue } as Omit<UpdateCarRequest, 'rowVersion'>);
  }

  protected choose(t: TransitionOption): void {
    this.selected.set(t);
    queueMicrotask(() => this.dialog().open());
  }
}
