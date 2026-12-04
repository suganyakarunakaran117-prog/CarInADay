import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpEventType } from '@angular/common/http';
import { Component, inject, input, output, signal } from '@angular/core';
import { CarDetail } from '../../core/api/api-models';
import { CarApi } from '../../core/api/car-api';
import { ApiProblem, toProblem } from '../../core/http/api-problem';
import { ProblemAlert } from '../../shared/problem-alert';

const MAX_BYTES = 25 * 1024 * 1024;
const ACCEPT = '.jpg,.jpeg,.png,.heic,.pdf,.docx,.xlsx,.pptx,.txt,.csv';

/** Evidence files: upload with progress, authorised download, soft delete. The server re-checks everything. */
@Component({
  selector: 'car-attachments-panel',
  imports: [DatePipe, DecimalPipe, ProblemAlert],
  template: `
    <section class="card" aria-labelledby="att-title">
      <h2 id="att-title">Attachments ({{ car().attachments.length }}/20)</h2>
      <car-problem-alert [problem]="problem()" />
      @if (car().permissions.canAddAttachment) {
        <label for="file-input">Add evidence (JPG, PNG, HEIC, PDF, DOCX, XLSX, PPTX, TXT, CSV · max 25 MB each)</label>
        <input id="file-input" type="file" multiple [accept]="accept" (change)="pick($event)" [disabled]="uploading()" />
        @if (uploading()) {
          <div role="status" aria-live="polite">
            Uploading {{ currentName() }}: {{ progress() }}%
            <progress max="100" [value]="progress()" [attr.aria-label]="'Upload progress for ' + currentName()"></progress>
          </div>
        }
      }
      <table class="data">
        <caption class="sr-only">Attachments</caption>
        <thead><tr><th scope="col">File</th><th scope="col">Size</th><th scope="col">Type</th><th scope="col">Uploaded by</th><th scope="col">Uploaded</th><th scope="col"><span class="sr-only">Actions</span></th></tr></thead>
        <tbody>
          @for (a of car().attachments; track a.id) {
            <tr>
              <td><a [href]="api.downloadUrl(a.id)" [attr.download]="a.fileName">{{ a.fileName }}</a></td>
              <td>{{ a.sizeBytes / 1024 | number: '1.0-0' }} KB</td>
              <td>{{ a.contentType }}</td>
              <td>{{ a.uploadedBy?.displayName ?? '–' }}</td>
              <td>{{ a.uploadedAt | date: 'yyyy-MM-dd HH:mm' }}</td>
              <td>
                @if (a.canRemove) {
                  <button type="button" class="link danger" (click)="remove(a.id, a.fileName)" [attr.aria-label]="'Remove ' + a.fileName">Remove</button>
                }
              </td>
            </tr>
          } @empty {
            <tr><td colspan="6">No attachments yet.</td></tr>
          }
        </tbody>
      </table>
    </section>
  `,
})
export class AttachmentsPanel {
  protected readonly api = inject(CarApi);
  readonly car = input.required<CarDetail>();
  readonly changed = output<void>();
  protected readonly accept = ACCEPT;
  protected readonly uploading = signal(false);
  protected readonly progress = signal(0);
  protected readonly currentName = signal('');
  protected readonly problem = signal<ApiProblem | null>(null);

  async pick(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = '';
    this.problem.set(null);
    for (const file of files) {
      if (file.size > MAX_BYTES) {
        this.problem.set({ status: 413, code: 'file.too-large', title: `${file.name} is larger than 25 MB.`, errors: {} });
        continue;
      }
      await this.uploadOne(file);
    }
    this.changed.emit();
  }

  private uploadOne(file: File): Promise<void> {
    this.uploading.set(true);
    this.progress.set(0);
    this.currentName.set(file.name);
    return new Promise((resolve) => {
      this.api.upload(this.car().id, file).subscribe({
        next: (e) => {
          if (e.type === HttpEventType.UploadProgress && e.total) this.progress.set(Math.round((100 * e.loaded) / e.total));
        },
        error: (e) => {
          const p = toProblem(e);
          this.problem.set({ ...p, title: `${file.name}: ${p.title}` });
          this.uploading.set(false);
          resolve();
        },
        complete: () => { this.uploading.set(false); resolve(); },
      });
    });
  }

  remove(id: string, name: string): void {
    if (!confirm(`Remove ${name}? It will be hidden from the CAR but kept for audit.`)) return;
    this.api.removeAttachment(id).subscribe({
      next: () => this.changed.emit(),
      error: (e) => this.problem.set(toProblem(e)),
    });
  }
}
