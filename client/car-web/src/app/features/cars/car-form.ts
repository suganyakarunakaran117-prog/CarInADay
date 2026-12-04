import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { CarDetail, SEVERITIES, SOURCES, SOURCE_LABELS, UserOption } from '../../core/api/api-models';
import { CarApi } from '../../core/api/car-api';

export interface CarFormValue {
  title: string;
  description: string;
  source: string;
  severity: string;
  plant: string;
  line: string;
  partNumber: string;
  ownerId: string;
  approverId: string;
  dueDate: string;
}

/** Presentational form for raising a CAR or editing a Draft (reactive form). */
@Component({
  selector: 'car-form',
  imports: [ReactiveFormsModule],
  template: `
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <p class="muted">Fields marked * are required to save. Owner, approver and due date are required to open the CAR.</p>
      <label for="title">Title *</label>
      <input id="title" formControlName="title" maxlength="200" [attr.aria-invalid]="invalid('title')" aria-describedby="title-err" />
      @if (invalid('title')) { <span id="title-err" class="field-error">Title is required (max 200 characters).</span> }

      <label for="description">Description *</label>
      <textarea id="description" formControlName="description" rows="4" maxlength="4000" [attr.aria-invalid]="invalid('description')" aria-describedby="desc-err"></textarea>
      @if (invalid('description')) { <span id="desc-err" class="field-error">Description is required.</span> }

      <div class="grid-2">
        <div>
          <label for="source">Source *</label>
          <select id="source" formControlName="source" [attr.aria-invalid]="invalid('source')">
            <option value="">Select…</option>
            @for (s of sources; track s) { <option [value]="s">{{ sourceLabels[s] }}</option> }
          </select>
        </div>
        <div>
          <label for="severity">Severity *</label>
          <select id="severity" formControlName="severity" [attr.aria-invalid]="invalid('severity')">
            <option value="">Select…</option>
            @for (s of severities; track s) { <option [value]="s">{{ s }}</option> }
          </select>
        </div>
        <div>
          <label for="plant">Plant *</label>
          <input id="plant" formControlName="plant" list="plants" [attr.aria-invalid]="invalid('plant')" />
          <datalist id="plants"><option value="Acme Rockets - Plant 1"></option><option value="Acme Rockets - Plant 2"></option></datalist>
        </div>
        <div>
          <label for="line">Line</label>
          <input id="line" formControlName="line" />
        </div>
        <div>
          <label for="partNumber">Part number</label>
          <input id="partNumber" formControlName="partNumber" />
        </div>
        <div>
          <label for="dueDate">Due date (plant-local)</label>
          <input id="dueDate" type="date" formControlName="dueDate" />
        </div>
        <div>
          <label for="ownerId">Owner</label>
          <select id="ownerId" formControlName="ownerId">
            <option value="">Not assigned</option>
            @for (u of owners(); track u.id) { <option [value]="u.id">{{ u.displayName }} ({{ u.email }})</option> }
          </select>
        </div>
        <div>
          <label for="approverId">Approver</label>
          <select id="approverId" formControlName="approverId">
            <option value="">Not assigned</option>
            @for (u of approvers(); track u.id) { <option [value]="u.id">{{ u.displayName }} ({{ u.email }})</option> }
          </select>
        </div>
      </div>
      <div class="actions">
        <button type="submit" [disabled]="busy()">{{ busy() ? 'Saving…' : submitLabel() }}</button>
        <ng-content />
      </div>
    </form>
  `,
})
export class CarForm {
  private readonly api = inject(CarApi);
  readonly car = input<CarDetail | null>(null);
  readonly busy = input(false);
  readonly submitLabel = input('Save draft');
  readonly saved = output<CarFormValue>();

  protected readonly sources = SOURCES;
  protected readonly sourceLabels = SOURCE_LABELS;
  protected readonly severities = SEVERITIES;
  protected readonly owners = signal<UserOption[]>([]);
  protected readonly approvers = signal<UserOption[]>([]);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    title: ['', [Validators.required, Validators.maxLength(200)]],
    description: ['', [Validators.required, Validators.maxLength(4000)]],
    source: ['', Validators.required],
    severity: ['', Validators.required],
    plant: ['', Validators.required],
    line: [''],
    partNumber: [''],
    ownerId: [''],
    approverId: [''],
    dueDate: [''],
  });

  constructor() {
    this.api.users('Owner').subscribe((u) => this.owners.set(u));
    this.api.users('Approver').subscribe((u) => this.approvers.set(u));
    effect(() => {
      const c = this.car();
      if (!c) return;
      this.form.patchValue({
        title: c.title, description: c.description, source: c.source ?? '', severity: c.severity ?? '',
        plant: c.plant, line: c.line ?? '', partNumber: c.partNumber ?? '', ownerId: c.owner?.id ?? '',
        approverId: c.approver?.id ?? '', dueDate: c.dueDate ?? '',
      });
    });
  }

  protected invalid(name: keyof CarFormValue): boolean {
    const c = this.form.controls[name];
    return c.invalid && (c.touched || c.dirty);
  }

  submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    this.saved.emit(this.form.getRawValue());
  }
}
