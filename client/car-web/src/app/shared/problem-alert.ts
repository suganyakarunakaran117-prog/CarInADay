import { Component, computed, input, output } from '@angular/core';
import { FIELD_LABELS } from '../core/api/api-models';
import { ApiProblem } from '../core/http/api-problem';

/** Accessible error summary for API problems (announced by screen readers). */
@Component({
  selector: 'car-problem-alert',
  template: `
    @if (problem(); as p) {
      <div class="alert" role="alert" aria-live="assertive">
        <strong>{{ p.title }}</strong>
        @if (fieldErrors().length) {
          <ul>
            @for (e of fieldErrors(); track e) { <li>{{ e }}</li> }
          </ul>
        }
        @if (p.status === 409) {
          <button type="button" class="secondary" (click)="reload.emit()">Reload CAR</button>
        }
      </div>
    }
  `,
})
export class ProblemAlert {
  readonly problem = input<ApiProblem | null>(null);
  readonly reload = output<void>();
  readonly fieldErrors = computed(() =>
    Object.entries(this.problem()?.errors ?? {}).flatMap(([field, messages]) =>
      messages.map((m) => `${FIELD_LABELS[field] ?? field}: ${m}`),
    ),
  );
}
