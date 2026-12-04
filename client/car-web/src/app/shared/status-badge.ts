import { Component, computed, input } from '@angular/core';
import { CarStatus, STATUS_LABELS } from '../core/api/api-models';

/** Status as text (never colour alone); colour is an extra cue only. */
@Component({
  selector: 'car-status-badge',
  template: `<span class="badge" [attr.data-status]="status()">{{ label() }}</span>`,
})
export class StatusBadge {
  readonly status = input.required<CarStatus>();
  readonly label = computed(() => STATUS_LABELS[this.status()] ?? this.status());
}

@Component({
  selector: 'car-severity-badge',
  template: `<span class="badge severity" [attr.data-severity]="severity()">{{ severity() ?? '–' }}</span>`,
})
export class SeverityBadge {
  readonly severity = input<string | null | undefined>();
}

@Component({
  selector: 'car-overdue-badge',
  template: `@if (overdue()) {<span class="badge overdue">Overdue</span>}`,
})
export class OverdueBadge {
  readonly overdue = input<boolean>(false);
}
