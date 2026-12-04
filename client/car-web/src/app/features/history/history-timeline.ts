import { DatePipe } from '@angular/common';
import { Component, input } from '@angular/core';
import { FIELD_LABELS, HistoryEntry, STATUS_LABELS } from '../../core/api/api-models';

/** Audit trail, newest first (FR-22). Read-only. */
@Component({
  selector: 'car-history-timeline',
  imports: [DatePipe],
  template: `
    <section class="card" aria-labelledby="hist-title">
      <h2 id="hist-title">History</h2>
      <ol class="timeline">
        @for (h of entries(); track h.id) {
          <li>
            <div class="when">
              <time [attr.datetime]="h.timestamp">{{ h.timestamp | date: 'yyyy-MM-dd HH:mm:ss' : 'UTC' }} UTC</time>
              · {{ h.user?.displayName ?? 'System (seed import)' }}
            </div>
            <div class="what">{{ describe(h) }}</div>
            @if (h.action === 'FieldChanged') {
              <div class="diff"><span class="old">{{ h.oldValue ?? '(empty)' }}</span> → <span class="new">{{ h.newValue ?? '(empty)' }}</span></div>
            }
            @if (h.comment && h.action !== 'FieldChanged') { <div class="comment">{{ h.comment }}</div> }
          </li>
        } @empty {
          <li>No history yet.</li>
        }
      </ol>
    </section>
  `,
})
export class HistoryTimeline {
  readonly entries = input<HistoryEntry[]>([]);

  protected describe(h: HistoryEntry): string {
    const s = (v: unknown) => (v ? STATUS_LABELS[v as keyof typeof STATUS_LABELS] ?? String(v) : '');
    switch (h.action) {
      case 'Created': return `Raised ${h.newValue ?? ''} as Draft`;
      case 'StatusChanged': return `Status: ${s(h.fromStatus)} → ${s(h.toStatus)}`;
      case 'FieldChanged': return `${FIELD_LABELS[h.field ?? ''] ?? h.field} changed`;
      case 'OwnerReassigned': return `Owner reassigned: ${h.oldValue ?? '–'} → ${h.newValue}`;
      case 'AttachmentAdded': return `Attachment added: ${h.newValue}`;
      case 'AttachmentRemoved': return `Attachment removed: ${h.oldValue}`;
      case 'SeedImport': return `Imported from synthetic seed data (status ${s(h.toStatus)})`;
      default: return h.action;
    }
  }
}
